// SPDX-License-Identifier: GPL-3.0-or-later
#pragma once

#include "ProgramColors.h"

namespace EditorAppearance
{
    inline constexpr int symbolMargin = 1;
    inline constexpr int historyMargin = 2;
    inline constexpr int foldMargin = 3;
    inline constexpr std::array elements{SC_ELEMENT_CARET_LINE_BACK, SC_ELEMENT_CARET};

    inline bool UsesLightInk(COLORREF color)
    {
        return GetRValue(color) * 299 + GetGValue(color) * 587 + GetBValue(color) * 114 < 135000;
    }

    inline COLORREF Tint(COLORREF color, int amount)
    {
        int target = UsesLightInk(color) ? 255 : 0;
        auto blend = [target, amount](int value) { return (value * (100 - amount) + target * amount) / 100; };
        return RGB(blend(GetRValue(color)), blend(GetGValue(color)), blend(GetBValue(color)));
    }

    struct View
    {
        bool applied = false;
        std::array<LRESULT, foldMargin + 1> widths{}, fills{};
        std::array<LRESULT, elements.size()> originalColors{};
        std::array<bool, elements.size()> hadColor{};
        LRESULT gutterForeground, originalGutterBackground, padding, caretLayer;

        void Apply(HWND editor)
        {
            using namespace ProgramColors;
            auto send = [editor](UINT message, WPARAM w = 0, LPARAM l = 0) { return SendMessageW(editor, message, w, l); };
            if (!applied)
            {
                for (int margin = symbolMargin; margin <= foldMargin; ++margin)
                {
                    widths[margin] = send(SCI_GETMARGINWIDTHN, margin);
                    fills[margin] = send(SCI_GETMARGINBACKN, margin);
                }
                for (size_t i = 0; i < elements.size(); ++i)
                {
                    hadColor[i] = send(SCI_GETELEMENTISSET, elements[i]) != 0;
                    originalColors[i] = send(SCI_GETELEMENTCOLOUR, elements[i]);
                }
                gutterForeground = send(SCI_STYLEGETFORE, STYLE_LINENUMBER);
                originalGutterBackground = send(SCI_STYLEGETBACK, STYLE_LINENUMBER);
                padding = send(SCI_GETMARGINLEFT);
                caretLayer = send(SCI_GETCARETLINELAYER);
                applied = true;
            }

            const COLORREF gutter = ProgramColors::gutterBackground != inherit ? ProgramColors::gutterBackground : Tint(background, 5);
            const COLORREF numbers = gutterText != inherit ? gutterText : UsesLightInk(gutter) ? RGB(172, 185, 198) : RGB(82, 100, 119);
            send(SCI_STYLESETFORE, STYLE_LINENUMBER, numbers);
            send(SCI_STYLESETBACK, STYLE_LINENUMBER, gutter);
            for (int margin : {symbolMargin, historyMargin}) send(SCI_SETMARGINBACKN, margin, gutter);

            const int dpi = GetDpiForWindow(editor);
            send(SCI_SETMARGINWIDTHN, symbolMargin, widths[symbolMargin] ? MulDiv(10, dpi, 96) : 0);
            send(SCI_SETMARGINWIDTHN, historyMargin, widths[historyMargin] ? MulDiv(4, dpi, 96) : 0);
            send(SCI_SETMARGINWIDTHN, foldMargin, 0);
            send(SCI_SETMARGINLEFT, 0, MulDiv(3, dpi, 96));

            const COLORREF highlight = activeLine != inherit ? activeLine : Tint(background, 9);
            send(SCI_SETCARETLINELAYER, SC_LAYER_UNDER_TEXT);
            send(SCI_SETELEMENTCOLOUR, SC_ELEMENT_CARET_LINE_BACK, 0xFF000000u | highlight);
            send(SCI_SETELEMENTCOLOUR, SC_ELEMENT_CARET, UsesLightInk(background) ? 0xFFF2F2F2u : 0xFF181818u);
        }

        void Restore(HWND editor)
        {
            if (!applied) return;
            auto send = [editor](UINT message, WPARAM w = 0, LPARAM l = 0) { return SendMessageW(editor, message, w, l); };
            for (int margin = symbolMargin; margin <= foldMargin; ++margin)
            {
                send(SCI_SETMARGINWIDTHN, margin, widths[margin]);
                send(SCI_SETMARGINBACKN, margin, fills[margin]);
            }
            for (size_t i = 0; i < elements.size(); ++i)
                if (hadColor[i]) send(SCI_SETELEMENTCOLOUR, elements[i], originalColors[i]);
                else send(SCI_RESETELEMENTCOLOUR, elements[i]);
            send(SCI_STYLESETFORE, STYLE_LINENUMBER, gutterForeground);
            send(SCI_STYLESETBACK, STYLE_LINENUMBER, originalGutterBackground);
            send(SCI_SETMARGINLEFT, 0, padding);
            send(SCI_SETCARETLINELAYER, caretLayer);
            applied = false;
        }
    };
}
