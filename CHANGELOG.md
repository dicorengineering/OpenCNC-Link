# Changelog

## 0.1.9 — 2026-11-26 — Experimental

- Load the FANUC Ethernet companion directly from the selected runtime folder.
- Add a repeatable runtime installer for the FANUC-signed Windows x64 DLLs from a pinned public source, with per-file hash and signature verification.

## 0.1.8 — 2026-11-26 — Experimental

- Browse FANUC CNC memory folders and preview or save selected programs by their full CNC path.
- Send new O-number programs to the viewed folder. Check for an existing O-number before sending.
- Choose the Windows x64 FANUC runtime DLL in Settings.

## 0.1.7 — 2026-11-26 — Experimental

- Keep an independent program and edit buffer for each machine. Apply the configured file types when opening and sending.
- Add a plain-text program editor, slower wheel scrolling, and **Go to line**. Edits apply to the transfer copy.
- Keep the maximized Windows title bar and dashboard within the monitor work area.
- Show the selected machine's required acknowledgement beside Send and avoid interruption notices for local send-preflight failures.
- Claim and release shared-broker access for sends started while disconnected. Shared profiles leave CNCs available when the app opens.

## 0.1.6 — 2026-11-26 — Experimental

- Hide transfer progress and program details when the operation ends. COM passthrough shows its connection status and byte counts in its own tab.
- Show interruptions beside the affected machine with a single acknowledgement. The app keeps the interruption on restart and requires acknowledgement before a new send.

## 0.1.5 — 2026-11-26 — Experimental

- Registered a stable Windows app identity with visual assets for Start and Search.
- Matched the main title bar and frame to the selected theme, including on Windows 10.
- Made **Remove** available in Basic mode. Idle profiles can be removed after an interrupted test through a confirmation that displays the interruption warning.
- Made **COM passthrough** available in both views for Waveshare profiles. Starting it can replace the same machine's idle native connection.

## 0.1.4 — 2026-11-26 — Experimental

- Packaged the experimental FANUC FOCAS2 and HEIDENHAIN LSV2 native program transfer profiles. Optional runtimes are installed separately.
- Gave the Start menu shortcut a dedicated Windows icon and notified the shell when the installer updates the shortcut.

## 0.1.3 — 2026-11-26 — Experimental

- Aligned the machine list and its controls to the same edges, tightened idle cards and gave the machine list a separate themed scrollbar with slower pixel scrolling.
- Added a default Basic view for routine transfers and an Advanced view for machine management, diagnostics, DNC and legacy COM.
- Connect to saved machines in the background when the app opens. Startup connections have global and individual opt-outs. Program sends and legacy bridges remain manual.

## 0.1.2 — 2026-11-25 — Experimental

- Added a multi-size application icon for Explorer, Start, the taskbar and the installer.
- Added a per-user sign-in launch option, enabled by default in the installer and adjustable from Settings. The app opens disconnected.
- Added a manual legacy COM bridge for existing virtual serial pairs with native pacing and bidirectional XON/XOFF. It works with direct or shared broker profiles and releases ownership after a stop or disconnect.

## 0.1.1 — 2026-11-25 — Experimental

- Theme-aware dropdown fields and menus, aligned profile inputs that resize with the window, and a separate Activity tab for communication logs and transfer graphs.
- Direct and shared broker routes in Waveshare profiles, with an optional separate web management host. Managed brokers report granted access, occupied converters and unreachable converters. Existing direct profiles remain compatible.
- Local tests cover broker access to independent converters, contention, disconnect and handoff. Physical converter and CNC validation remains outstanding.

## 0.1.0 — 2026-11-25 — Experimental

Initial implementation: .NET 10 WPF/MVVM desktop; direct TCP and physical serial adapters; bounded serial-paced streaming; native host XON/XOFF; DNC commissioning gate; idle reconnection without active-stream replay; persistent interruption acknowledgment; generic FTP/FTPS; SQLite profiles/history; DPAPI credentials; program preview/library; finite-buffer simulator; optional exclusive broker; regression tests; self-contained packaging and documentation.

No physical CNC model/firmware has been validated. FTPS and physical serial handshaking require hardware/environment checks. Device discovery/native management, proprietary CNC protocols and genuine CNC acknowledgments are not implemented. See the hardware matrix and commissioning procedure.

> **AI-GENERATED SOFTWARE — NOT INDEPENDENTLY AUDITED**
>
> This application was developed with substantial assistance from artificial intelligence. Its source code has not been independently audited or certified for industrial use. CNC communication errors, interrupted program transfers, unexpected machine behaviour, and software defects could result in damaged equipment, ruined workpieces, or personal injury.
>
> This software is provided AS IS, without warranty. Users are responsible for independently validating communication settings, verifying transferred programs, and testing all functions in a safe environment before use on production machinery. This project is not affiliated with or endorsed by Fanuc, Mazak, Waveshare, or other equipment manufacturers.
