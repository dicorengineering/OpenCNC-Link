// SPDX-License-Identifier: GPL-3.0-or-later
#pragma once

#include <algorithm>
#include <array>
#include <charconv>
#include <sstream>
#include <string_view>
#include <unordered_map>
#include <vector>
#include "ILexer.h"

namespace ProgramColors
{
    enum Style { Text, G, M, Stop, Program, Feed, Axis, Parameter, Tool, Comment, Delimiter, Skip, Sequence, Heidenhain, StyleCount };
    enum Match { Address, Word, Range, LinePrefix };
    enum Part { Whole, Letter, Value };
    constexpr int lexerId = 0x4F43;
    constexpr std::array names{"Text", "G", "M", "Stop", "Program", "Feed", "Axis", "Parameter", "Tool", "Comment", "Delimiter", "Skip", "Sequence", "Heidenhain"};
    constexpr std::array light{0x000000, 0x0000FF, 0x0080FF, 0xD74100, 0x0080FF, 0x800000, 0x000000, 0x000000, 0xD74100, 0x8080C0, 0xFF0000, 0xD74100, 0x000000, 0x0080FF};
    constexpr std::array dark{0xEDF3F8, 0x86A8FF, 0x64C5FF, 0xFFAD77, 0x64C5FF, 0xFF999F, 0xEDF3F8, 0xEDF3F8, 0xFFAD77, 0xB6ACED, 0xFF8282, 0xFFAD77, 0xEDF3F8, 0x64C5FF};
    constexpr COLORREF inherit = 0xFFFFFFFF;

    struct Ink { COLORREF foreground = inherit, paper = inherit; bool bold = false, italic = false; };
    struct Rule { int style, kind, part; std::string match; };

    inline std::array<Ink, 256> colors;
    inline std::vector<Rule> rules;
    inline std::unordered_map<std::string, COLORREF> overrides;
    inline COLORREF background, gutterText, gutterBackground, activeLine;
    inline int indicator = -1;

    inline COLORREF ColorRef(unsigned rgb) { return RGB(rgb >> 16, rgb >> 8, rgb); }

    inline COLORREF ParseColor(const std::string& text)
    {
        unsigned rgb = 0;
        auto end = text.data() + text.size();
        auto parsed = std::from_chars(text.data(), end, rgb, 16);
        return text.size() == 6 && parsed.ec == std::errc{} && parsed.ptr == end ? ColorRef(rgb) : inherit;
    }

    inline void Read(const std::wstring& path, bool isDark)
    {
        const auto& defaults = isDark ? dark : light;
        colors.fill({});
        for (size_t i = 0; i < defaults.size(); ++i) colors[i] = {ColorRef(defaults[i]), inherit, false, i == Comment};
        background = ColorRef(isDark ? 0x10151D : 0xFFFFFF);
        gutterText = gutterBackground = activeLine = inherit;
        overrides.clear();
        rules.clear();
        HANDLE file = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_DELETE,
            nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
        if (file == INVALID_HANDLE_VALUE) return;
        LARGE_INTEGER length{};
        std::string text;
        DWORD bytes = 0;
        if (GetFileSizeEx(file, &length) && length.QuadPart > 0 && length.QuadPart <= 256 * 1024)
        {
            text.resize(static_cast<size_t>(length.QuadPart));
            if (!ReadFile(file, text.data(), static_cast<DWORD>(text.size()), &bytes, nullptr)) bytes = 0;
        }
        CloseHandle(file);
        text.resize(bytes);
        std::istringstream input(text);
        std::string line;
        while (std::getline(input, line))
        {
            std::istringstream entry(line);
            std::string type, foreground, paper;
            entry >> type;
            if (type == "canvas")
            {
                std::string canvas;
                if (entry >> canvas >> foreground >> paper)
                {
                    auto requested = ParseColor(canvas);
                    if (requested != inherit) background = requested;
                    gutterText = ParseColor(foreground);
                    gutterBackground = ParseColor(paper);
                    std::string highlight;
                    if (entry >> highlight) activeLine = ParseColor(highlight);
                }
            }
            else if (type == "style")
            {
                int index = 0, flags = 0;
                if (entry >> index >> foreground >> paper >> flags && index >= 0 && index < static_cast<int>(colors.size()))
                    colors[index] = {ParseColor(foreground), ParseColor(paper), (flags & 1) != 0, (flags & 2) != 0};
            }
            else if (type == "rule")
            {
                Rule rule{};
                if (entry >> rule.style >> rule.kind >> rule.part && rule.style >= 64 && rule.style < static_cast<int>(colors.size()))
                {
                    std::getline(entry >> std::ws, rule.match);
                    if (!rule.match.empty()) rules.push_back(std::move(rule));
                }
            }
            else if (type == "legacy")
            {
                std::string word;
                if (entry >> word >> foreground && ParseColor(foreground) != inherit) overrides.emplace(word, ParseColor(foreground));
            }
        }
    }

    inline bool IsLetter(char ch) { return (ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z'); }
    inline bool IsDigit(char ch) { return ch >= '0' && ch <= '9'; }

    inline Style WordStyle(char letter, const std::string& code)
    {
        switch (letter)
        {
            case 'G': return G;
            case 'M': return code == "M0" || code == "M1" || code == "M2" ? Stop : M;
            case 'O': case 'L': return Program;
            case 'F': case 'S': return Feed;
            case 'A': case 'B': case 'C': case 'X': case 'Y': case 'Z': case 'I': case 'J': case 'K': case 'U': case 'V': case 'W': return Axis;
            case 'D': case 'E': case 'H': case 'P': case 'Q': case 'R': case '#': return Parameter;
            case 'T': return Tool;
            case 'N': return Sequence;
            default: return Text;
        }
    }

    inline std::string NormalizedCode(char letter, std::string_view number)
    {
        if (number.empty() || number.size() > 25) return {};
        const bool negative = number.front() == '-';
        if (negative || number.front() == '+') number.remove_prefix(1);
        while (number.size() > 1 && number.front() == '0' && number[1] != '.') number.remove_prefix(1);
        if (number.find('.') != std::string_view::npos)
        {
            while (number.back() == '0') number.remove_suffix(1);
            if (number.back() == '.') number.remove_suffix(1);
        }
        if (number.empty()) return std::string(1, letter) + '0';
        std::string result(1, letter);
        if (negative && number != "0") result += '-';
        if (number.front() == '.') result += '0';
        result += number;
        return result;
    }

    inline bool IsWordIn(std::string_view options, std::string_view word)
    {
        if (word.empty()) return false;
        for (size_t start = 0; start <= options.size();)
        {
            size_t comma = options.find(',', start);
            if (options.substr(start, comma == options.npos ? options.npos : comma - start) == word) return true;
            if (comma == options.npos) return false;
            start = comma + 1;
        }
        return false;
    }

    inline int CompareNumber(std::string_view a, std::string_view b)
    {
        bool negative = a.front() == '-';
        if (negative != (b.front() == '-')) return negative ? -1 : 1;
        if (negative) { a.remove_prefix(1); b.remove_prefix(1); }
        auto wholeA = a.substr(0, a.find('.'));
        auto wholeB = b.substr(0, b.find('.'));
        int difference = wholeA.size() == wholeB.size() ? a.compare(b) : wholeA.size() < wholeB.size() ? -1 : 1;
        return negative ? -difference : difference;
    }

    inline bool Matches(const Rule& rule, std::string_view word, char address, bool addressWord)
    {
        if (rule.kind == Address) return addressWord && IsWordIn(rule.match, {&address, 1});
        if (rule.kind == Word) return (addressWord || rule.part == Whole) && IsWordIn(rule.match, word);
        if (rule.kind != Range || !addressWord || word.size() < 2 || rule.match.front() != address) return false;
        size_t separator = rule.match.find("..");
        if (separator == std::string::npos || separator < 2 || separator + 3 >= rule.match.size()) return false;
        auto value = word.substr(1);
        auto lower = std::string_view(rule.match).substr(1, separator - 1);
        auto upper = std::string_view(rule.match).substr(separator + 3);
        return CompareNumber(value, lower) >= 0 && CompareNumber(value, upper) <= 0;
    }

    inline char Upper(char ch) { return ch >= 'a' && ch <= 'z' ? static_cast<char>(ch - 'a' + 'A') : ch; }

    inline bool StartsWithPrefix(std::string_view line, const std::string& prefix)
    {
        auto content = line.find_first_not_of(" \t");
        return content != line.npos && prefix.size() <= line.size() - content
            && std::equal(prefix.begin(), prefix.end(), line.begin() + content, [](char a, char b) { return a == Upper(b); });
    }

    inline void ColorWord(Scintilla::IDocument* document, Sci_Position offset, char* styles, size_t start, size_t end,
        Style fallback, const std::string& word, char address, bool addressWord)
    {
        int letter = -1, value = -1;
        for (const auto& rule : rules)
        {
            if (!Matches(rule, word, address, addressWord)) continue;
            if (letter < 0 && rule.part != Value) letter = rule.style;
            if (value < 0 && rule.part != Letter) value = rule.style;
            if (letter >= 0 && value >= 0) break;
        }
        auto legacy = overrides.find(word);
        size_t split = addressWord ? start + 1 : end;
        std::fill(styles + start, styles + split, static_cast<char>(letter < 0 ? fallback : letter));
        std::fill(styles + split, styles + end, static_cast<char>(value < 0 ? fallback : value));
        if (indicator >= 0 && legacy != overrides.end())
        {
            if (letter < 0) document->DecorationFillRange(offset + start, SC_INDICVALUEBIT | legacy->second, split - start);
            if (value < 0 && end > split) document->DecorationFillRange(offset + split, SC_INDICVALUEBIT | legacy->second, end - split);
        }
    }

    inline void StyleLine(Scintilla::IDocument* document, Sci_Position offset, std::string_view line, char* styles)
    {
        std::fill_n(styles, line.size(), static_cast<char>(Text));
        if (indicator >= 0)
        {
            document->DecorationSetCurrentIndicator(indicator);
            document->DecorationFillRange(offset, 0, line.size());
        }
        for (const auto& rule : rules)
            if (rule.kind == LinePrefix && StartsWithPrefix(line, rule.match))
            {
                std::fill_n(styles, line.size(), static_cast<char>(rule.style));
                return;
            }
        for (size_t start = 0; start < line.size();)
        {
            size_t end = start + 1;
            Style style = Text;
            char ch = line[start];
            if (ch == '(')
            {
                size_t close = line.find(')', end);
                end = close == std::string_view::npos ? line.size() : close + 1;
                style = Comment;
            }
            else if (ch == ';' || (ch == '/' && end < line.size() && line[end] == '/'))
            {
                end = line.size();
                style = Comment;
            }
            else if (ch == '%') style = Delimiter;
            else if (ch == '/') style = Skip;
            else if ((IsLetter(ch) || ch == '#') && (start == 0 || (!IsLetter(line[start - 1]) && line[start - 1] != '_')))
            {
                size_t number = end;
                while (number < line.size() && (line[number] == ' ' || line[number] == '\t')) ++number;
                size_t digits = number;
                if (digits < line.size() && (line[digits] == '+' || line[digits] == '-')) ++digits;
                size_t next = digits;
                while (next < line.size() && IsDigit(line[next])) ++next;
                bool hasDigits = next > digits;
                if (next < line.size() && line[next] == '.')
                {
                    size_t fractional = ++next;
                    while (next < line.size() && IsDigit(line[next])) ++next;
                    hasDigits |= next > fractional;
                }
                if (hasDigits)
                {
                    end = next;
                    char letter = Upper(ch);
                    std::string code = NormalizedCode(letter, line.substr(number, end - number));
                    ColorWord(document, offset, styles, start, end, WordStyle(letter, code), code, letter, !code.empty());
                    start = end;
                    continue;
                }
                if (IsLetter(ch))
                {
                    while (end < line.size() && (IsLetter(line[end]) || line[end] == '_')) ++end;
                    if (end - start <= 24)
                    {
                        std::string word(line.substr(start, end - start));
                        std::transform(word.begin(), word.end(), word.begin(), Upper);
                        const bool heidenhain = IsWordIn("BEGIN,END,PGM,TOOL,CALL,CYCL,DEF,BLK,FORM", word);
                        ColorWord(document, offset, styles, start, end, heidenhain ? Heidenhain : Text, word, ch, false);
                    }
                    start = end;
                    continue;
                }
            }
            std::fill(styles + start, styles + end, static_cast<char>(style));
            start = end;
        }
    }

    class Lexer final : public Scintilla::ILexer5
    {
        void SCI_METHOD Lex(Sci_PositionU start, Sci_Position length, int, Scintilla::IDocument* document) override
        {
            if (length <= 0) return;
            auto line = document->LineFromPosition(static_cast<Sci_Position>(start));
            auto offset = document->LineStart(line);
            const auto end = std::min(document->Length(), static_cast<Sci_Position>(start) + length);
            document->StartStyling(offset);
            std::array<char, 8192> text, styles;
            while (offset < end)
            {
                auto next = std::min(document->Length(), document->LineStart(line + 1));
                if (next <= offset) break;
                auto count = std::min(document->LineEnd(line) - offset, static_cast<Sci_Position>(text.size()));
                document->GetCharRange(text.data(), offset, count);
                StyleLine(document, offset, {text.data(), static_cast<size_t>(count)}, styles.data());
                document->SetStyles(count, styles.data());
                document->SetStyleFor(next - offset - count, Text);
                ++line;
                offset = next;
            }
        }

        // Scintilla owns the lexer and releases it when the document switches language or closes.
        int SCI_METHOD Version() const override { return Scintilla::lvRelease5; }
        void SCI_METHOD Release() override { delete this; }
        const char* SCI_METHOD GetName() override { return "OpenCNC G-code"; }
        int SCI_METHOD GetIdentifier() override { return lexerId; }
        const char* SCI_METHOD PropertyGet(const char*) override { return ""; }
        const char* SCI_METHOD PropertyNames() override { return ""; }
        int SCI_METHOD PropertyType(const char*) override { return SC_TYPE_BOOLEAN; }
        const char* SCI_METHOD DescribeProperty(const char*) override { return ""; }
        Sci_Position SCI_METHOD PropertySet(const char*, const char*) override { return -1; }
        const char* SCI_METHOD DescribeWordListSets() override { return ""; }
        Sci_Position SCI_METHOD WordListSet(int, const char*) override { return -1; }
        void SCI_METHOD Fold(Sci_PositionU, Sci_Position, int, Scintilla::IDocument*) override {}
        void* SCI_METHOD PrivateCall(int, void*) override { return nullptr; }
        int SCI_METHOD LineEndTypesSupported() override { return 0; }
        int SCI_METHOD AllocateSubStyles(int, int) override { return -1; }
        int SCI_METHOD SubStylesStart(int) override { return -1; }
        int SCI_METHOD SubStylesLength(int) override { return 0; }
        int SCI_METHOD StyleFromSubStyle(int style) override { return style; }
        int SCI_METHOD PrimaryStyleFromStyle(int style) override { return style; }
        void SCI_METHOD FreeSubStyles() override {}
        void SCI_METHOD SetIdentifiers(int, const char*) override {}
        int SCI_METHOD DistanceToSecondaryStyles() override { return 0; }
        const char* SCI_METHOD GetSubStyleBases() override { return ""; }
        int SCI_METHOD NamedStyles() override { return StyleCount; }
        const char* SCI_METHOD NameOfStyle(int style) override { return style >= 0 && style < StyleCount ? names[style] : ""; }
        const char* SCI_METHOD TagsOfStyle(int) override { return ""; }
        const char* SCI_METHOD DescriptionOfStyle(int style) override { return NameOfStyle(style); }
    };
}
