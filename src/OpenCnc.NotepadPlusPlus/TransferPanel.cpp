// SPDX-License-Identifier: GPL-3.0-or-later
#include <windows.h>
#include <algorithm>
#include "PluginInterface.h"
#include "EditorAppearance.h"
#include "menuCmdID.h"
#include "resource.h"
#include "WinControls/Preference/preference_rc.h"

namespace
{
    const wchar_t* const pluginName = L"OpenCNC Link";
    constexpr ULONG_PTR editorReady = 0x4F430101;
    constexpr ULONG_PTR draftSaved = 0x4F430102;
    constexpr ULONG_PTR draftAccepted = 0x4F430103;
    constexpr ULONG_PTR colorsRequested = 0x4F430104;
    constexpr ULONG_PTR draftWrongTab = 0x4F430105;
    constexpr ULONG_PTR draftSaveFailed = 0x4F430106;
    constexpr ULONG_PTR transferEdited = 0x4F430107;
    constexpr ULONG_PTR draftState = 0x4F430108;
    constexpr ULONG_PTR saveLinkedDraft = 0x4F430109;
    constexpr ULONG_PTR discardLinkedDraft = 0x4F43010A;
    constexpr UINT refreshHighlighting = WM_APP + 1;
    enum class Command { Accept = 1, Menu, Theme };
    NppData npp{};
    HWND receiver, mailbox;
    HINSTANCE module;
    std::array<EditorAppearance::View, 2> appearance;

    UINT paletteMessage, commandMessage;
    bool paletteDark, accepting;
    wchar_t draft[MAX_PATH * 4], token[33], settings[MAX_PATH * 4];

    void AcceptDraft();
    void OpenColors();
    FuncItem functions[] = {{L"Accept for transfer", AcceptDraft}, {L"Editor colors…", OpenColors}};

    bool IsDraft(UINT_PTR buffer)
    {
        if (!buffer || !receiver) return false;
        const LRESULT length = SendMessageW(npp._nppHandle, NPPM_GETFULLPATHFROMBUFFERID, buffer, 0);
        wchar_t path[_countof(draft)];
        return length > 0 && length < _countof(path)
            && SendMessageW(npp._nppHandle, NPPM_GETFULLPATHFROMBUFFERID, buffer, reinterpret_cast<LPARAM>(path)) > 0
            && CompareStringOrdinal(draft, -1, path, -1, TRUE) == CSTR_EQUAL;
    }

    LRESULT NotifyWorkspace(ULONG_PTR kind)
    {
        struct EditorMessage { HWND commandTarget; wchar_t secret[33]; } payload{};
        payload.commandTarget = mailbox;
        std::copy_n(token, _countof(token), payload.secret);
        COPYDATASTRUCT message{kind, sizeof(payload), &payload};
        DWORD_PTR result = 0;
        SendMessageTimeoutW(receiver, WM_COPYDATA, reinterpret_cast<WPARAM>(npp._nppHandle),
            reinterpret_cast<LPARAM>(&message), SMTO_ABORTIFHUNG | SMTO_BLOCK, 2500, &result);
        return result;
    }

    HWND CurrentEditor()
    {
        int view = -1;
        SendMessageW(npp._nppHandle, NPPM_GETCURRENTSCINTILLA, 0, reinterpret_cast<LPARAM>(&view));
        return view == 0 ? npp._scintillaMainHandle : view == 1 ? npp._scintillaSecondHandle : nullptr;
    }

    void OpenColors()
    {
        if (NotifyWorkspace(colorsRequested)) SetForegroundWindow(receiver);
    }

    bool SaveCurrentDraft(HWND editor)
    {
        if (!SendMessageW(editor, SCI_GETMODIFY, 0, 0)) return true;
        accepting = true;
        const bool saved = SendMessageW(npp._nppHandle, NPPM_SAVECURRENTFILE, 0, 0) != 0;
        accepting = false;
        return saved && !SendMessageW(editor, SCI_GETMODIFY, 0, 0)
            && IsDraft(SendMessageW(npp._nppHandle, NPPM_GETCURRENTBUFFERID, 0, 0));
    }

    void AcceptDraft()
    {
        const auto current = SendMessageW(npp._nppHandle, NPPM_GETCURRENTBUFFERID, 0, 0);
        const HWND editor = CurrentEditor();
        if (!IsDraft(current) || !editor) { NotifyWorkspace(draftWrongTab); return; }
        if (!SaveCurrentDraft(editor)) { NotifyWorkspace(draftSaveFailed); return; }
        const LRESULT result = NotifyWorkspace(draftAccepted);
        if (result != 0) SetForegroundWindow(receiver);
    }

    LRESULT UpdateDraft(const COPYDATASTRUCT& data)
    {
        if (data.dwData != transferEdited || !data.lpData || data.cbData == 0 || data.cbData > 8 * 1024 * 1024 + 1) return 0;
        const auto buffer = SendMessageW(npp._nppHandle, NPPM_GETCURRENTBUFFERID, 0, 0);
        HWND editor = CurrentEditor();
        if (!editor || !IsDraft(buffer) || SendMessageW(editor, SCI_GETMODIFY, 0, 0) || SendMessageW(editor, SCI_GETREADONLY, 0, 0))
            return 0;
        const auto* bytes = static_cast<const char*>(data.lpData);
        if (bytes[data.cbData - 1] != '\0') return 0;
        const auto length = SendMessageW(editor, SCI_GETLENGTH, 0, 0);
        SendMessageW(editor, SCI_BEGINUNDOACTION, 0, 0);
        SendMessageW(editor, SCI_SETTARGETRANGE, 0, length);
        SendMessageW(editor, SCI_REPLACETARGET, data.cbData - 1, reinterpret_cast<LPARAM>(bytes));
        SendMessageW(editor, SCI_ENDUNDOACTION, 0, 0);
        return 1;
    }

    void ShowMenu(int index, POINT position)
    {
        const auto menu = reinterpret_cast<HMENU>(SendMessageW(npp._nppHandle, NPPM_GETMENUHANDLE, NPPMAINMENU, 0));
        const HMENU popup = GetSubMenu(menu, index);
        if (!popup) return;
        SetForegroundWindow(GetAncestor(npp._nppHandle, GA_ROOT));
        if (HWND editor = CurrentEditor()) SetFocus(editor);
        const UINT command = TrackPopupMenuEx(popup, TPM_RETURNCMD | TPM_TOPALIGN, position.x, position.y, npp._nppHandle, nullptr);
        PostMessageW(npp._nppHandle, WM_NULL, 0, 0);
        if (command) PostMessageW(npp._nppHandle, WM_COMMAND, command, 0);
    }

    HWND FindEditorPreferences()
    {
        HWND preferences = nullptr;
        EnumThreadWindows(GetCurrentThreadId(), [](HWND window, LPARAM result) -> BOOL
        {
            if (!GetDlgItem(window, IDC_LIST_DLGTITLE) || !GetDlgItem(window, IDC_BUTTON_CLOSE)) return TRUE;
            *reinterpret_cast<HWND*>(result) = window;
            return FALSE;
        }, reinterpret_cast<LPARAM>(&preferences));
        return preferences;
    }

    void MatchEditorTheme()
    {
        if ((SendMessageW(npp._nppHandle, NPPM_ISDARKMODEENABLED, 0, 0) != 0) == paletteDark) return;
        // Use the bundled editor's normal theme switch so its tabs, toolbar icons and dialogs change together.
        HWND preferences = FindEditorPreferences();
        const bool alreadyOpen = preferences && IsWindowVisible(preferences);
        const HWND foreground = GetForegroundWindow();
        const HWND focus = GetFocus();
        if (!preferences)
        {
            SendMessageW(npp._nppHandle, NPPM_MENUCOMMAND, 0, IDM_SETTING_PREFERENCE);
            preferences = FindEditorPreferences();
        }
        if (!preferences) return;
        if (!alreadyOpen) ShowWindow(preferences, SW_HIDE);

        HWND page = nullptr;
        EnumChildWindows(preferences, [](HWND child, LPARAM result) -> BOOL
        {
            if (!GetDlgItem(child, IDC_RADIO_DARKMODE_DARKMODE) || !GetDlgItem(child, IDC_RADIO_DARKMODE_LIGHTMODE)) return TRUE;
            *reinterpret_cast<HWND*>(result) = child;
            return FALSE;
        }, reinterpret_cast<LPARAM>(&page));
        if (page)
        {
            const int radio = paletteDark ? IDC_RADIO_DARKMODE_DARKMODE : IDC_RADIO_DARKMODE_LIGHTMODE;
            CheckRadioButton(page, IDC_RADIO_DARKMODE_LIGHTMODE, IDC_RADIO_DARKMODE_FOLLOWWINDOWS, radio);
            SendMessageW(page, WM_COMMAND, radio, reinterpret_cast<LPARAM>(GetDlgItem(page, radio)));
            if (GetWindowLongPtrW(npp._nppHandle, GWL_STYLE) & WS_CHILD)
                SendMessageW(npp._nppHandle, NPPM_INTERNAL_REFRESHDARKMODE, TRUE, 0);
        }
        if (!alreadyOpen)
        {
            if (foreground) SetForegroundWindow(foreground);
            if (focus) SetFocus(focus);
        }
    }

    void UpdateHighlighting(bool reload)
    {
        if (!settings[0]) return;
        if (reload)
        {
            using namespace ProgramColors;
            Read(std::wstring(settings) + (paletteDark ? L"\\OpenCncDark.palette" : L"\\OpenCncLight.palette"), paletteDark);
        }
        sptr_t styledDocument = 0;
        for (int view = 0; view < 2; ++view)
        {
            const auto index = SendMessageW(npp._nppHandle, NPPM_GETCURRENTDOCINDEX, 0, view);
            const auto buffer = index < 0 ? 0 : SendMessageW(npp._nppHandle, NPPM_GETBUFFERIDFROMPOS, index, view);
            HWND editor = view == 0 ? npp._scintillaMainHandle : npp._scintillaSecondHandle;
            if (!IsDraft(buffer)) { appearance[view].Restore(editor); continue; }
            using namespace ProgramColors;
            const auto document = SendMessageW(editor, SCI_GETDOCPOINTER, 0, 0);
            const bool install = SendMessageW(editor, SCI_GETLEXER, 0, 0) != lexerId;
            if (install) SendMessageW(editor, SCI_SETILEXER, 0, reinterpret_cast<LPARAM>(static_cast<Scintilla::ILexer5*>(new Lexer)));
            for (int style = 0; style < static_cast<int>(colors.size()); ++style)
            {
                const auto ink = colors[style];
                if (ink.foreground == inherit) continue;
                SendMessageW(editor, SCI_STYLESETFORE, style, ink.foreground);
                SendMessageW(editor, SCI_STYLESETBACK, style, ink.paper == inherit ? background : ink.paper);
                SendMessageW(editor, SCI_STYLESETBOLD, style, ink.bold);
                SendMessageW(editor, SCI_STYLESETITALIC, style, ink.italic);
            }
            SendMessageW(editor, SCI_STYLESETFORE, STYLE_DEFAULT, colors[Text].foreground);
            SendMessageW(editor, SCI_STYLESETBACK, STYLE_DEFAULT, background);
            appearance[view].Apply(editor);
            if (indicator >= 0)
            {
                SendMessageW(editor, SCI_INDICSETSTYLE, indicator, INDIC_TEXTFORE);
                SendMessageW(editor, SCI_INDICSETFLAGS, indicator, SC_INDICFLAG_VALUEFORE);
            }
            if ((reload || install) && document != styledDocument)
            {
                SendMessageW(editor, SCI_COLOURISE, 0, -1);
                styledDocument = document;
            }
        }
    }

    LRESULT CALLBACK ReceiveCommand(HWND window, UINT message, WPARAM wParam, LPARAM lParam)
    {
        if (message == WM_COPYDATA && reinterpret_cast<HWND>(wParam) == receiver && lParam)
        {
            const auto& data = *reinterpret_cast<const COPYDATASTRUCT*>(lParam);
            if (data.dwData == transferEdited) return UpdateDraft(data);
            if (data.cbData != sizeof(token) || !data.lpData || memcmp(data.lpData, token, sizeof(token))) return 0;
            const HWND editor = CurrentEditor();
            if (!editor || !IsDraft(SendMessageW(npp._nppHandle, NPPM_GETCURRENTBUFFERID, 0, 0))) return 0;
            if (data.dwData == draftState) return SendMessageW(editor, SCI_GETMODIFY, 0, 0) ? 2 : 1;
            if (data.dwData == saveLinkedDraft) return SaveCurrentDraft(editor);
            if (data.dwData == discardLinkedDraft)
            {
                // Only the linked tab has already been covered by the application's discard prompt.
                SendMessageW(editor, SCI_SETSAVEPOINT, 0, 0);
                return 1;
            }
            return 0;
        }
        if (paletteMessage && message == paletteMessage) { UpdateHighlighting(true); return 0; }
        if (commandMessage && message == commandMessage)
        {
            switch (static_cast<Command>(LOWORD(wParam)))
            {
                case Command::Accept: AcceptDraft(); break;
                case Command::Menu:
                    ShowMenu(HIWORD(wParam), {static_cast<LONG>(lParam), static_cast<LONG>(lParam >> 32)});
                    break;
                case Command::Theme:
                    paletteDark = lParam != 0;
                    MatchEditorTheme();
                    UpdateHighlighting(true);
                    break;
            }
            return 0;
        }
        if (message == refreshHighlighting) { UpdateHighlighting(false); return 0; }
        return DefWindowProcW(window, message, wParam, lParam);
    }

    void CreateMailbox()
    {
        WNDCLASSW type{};
        type.lpfnWndProc = ReceiveCommand;
        type.hInstance = module;
        type.lpszClassName = L"OpenCncEditorCommands";
        RegisterClassW(&type);
        mailbox = CreateWindowW(type.lpszClassName, nullptr, 0, 0, 0, 0, 0, HWND_MESSAGE, nullptr, module, nullptr);
    }
}

BOOL WINAPI DllMain(HINSTANCE instance, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH) module = instance;
    return TRUE;
}

void setInfo(NppData data)
{
    npp = data;
    wchar_t handle[32];
    if (!GetEnvironmentVariableW(L"OPENCNC_EDITOR_RECEIVER", handle, _countof(handle))
        || GetEnvironmentVariableW(L"OPENCNC_EDITOR_TOKEN", token, _countof(token)) != 32
        || !GetEnvironmentVariableW(L"OPENCNC_EDITOR_DRAFT", draft, _countof(draft))) return;
    receiver = reinterpret_cast<HWND>(_wcstoui64(handle, nullptr, 10));
    paletteMessage = RegisterWindowMessageW(L"OpenCncLink.EditorColors.1");
    commandMessage = RegisterWindowMessageW(L"OpenCncLink.EditorCommand.1");
    wchar_t appTheme[2];
    paletteDark = GetEnvironmentVariableW(L"OPENCNC_EDITOR_DARK", appTheme, _countof(appTheme)) == 1 && appTheme[0] == L'1';
    GetEnvironmentVariableW(L"OPENCNC_EDITOR_SETTINGS", settings, _countof(settings));
}

const wchar_t* getName() { return pluginName; }
FuncItem* getFuncsArray(int* count) { *count = _countof(functions); return functions; }
BOOL isUnicode() { return TRUE; }
LRESULT messageProc(UINT, WPARAM, LPARAM) { return TRUE; }

void beNotified(SCNotification* notification)
{
    if (!receiver) return;
    switch (notification->nmhdr.code)
    {
        case NPPN_READY:
            CreateMailbox();
            SendMessageW(npp._nppHandle, NPPM_ALLOCATEINDICATOR, 1, reinterpret_cast<LPARAM>(&ProgramColors::indicator));
            UpdateHighlighting(true);
            if (mailbox) NotifyWorkspace(editorReady);
            break;
        case NPPN_BUFFERACTIVATED:
        case NPPN_LANGCHANGED:
        case NPPN_WORDSTYLESUPDATED:
        case NPPN_DARKMODECHANGED:
            if (mailbox) PostMessageW(mailbox, refreshHighlighting, 0, 0);
            break;
        case NPPN_FILESAVED:
            if (!accepting && IsDraft(notification->nmhdr.idFrom))
            {
                const auto activeBuffer = SendMessageW(npp._nppHandle, NPPM_GETCURRENTBUFFERID, 0, 0);
                // This notification also fires after a failed write. The active buffer then stays dirty.
                if (notification->nmhdr.idFrom != static_cast<UINT_PTR>(activeBuffer)
                    || !SendMessageW(CurrentEditor(), SCI_GETMODIFY, 0, 0)) NotifyWorkspace(draftSaved);
            }
            break;
    }
}
