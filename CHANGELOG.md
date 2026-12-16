# Changelog

## 0.1.44 — 2026-12-16 — Experimental

- Replace the Advanced profile menu with **Config → Export all settings** and **Import settings**. The same import is available on a new PC and accepts older machine profile files.
- Choose individual machines and settings before importing. Set up connections, program rules, folder defaults, COM passthrough, workspace layout, startup and both editor palettes independently. Existing machines are marked **Update** and unchecked by default.
- Keep the separate editor color preset tools. Remember the machine panel's collapsed state and selected COM passthrough port.
- Keep saved passwords, history and interruption state local. Imported connections require local DNC confirmation.

## 0.1.43 — 2026-12-16 — Experimental

- Extend the selected machine’s accent stripe to both ends of the card. Its outside corners follow the card’s rounded outline and its inside edge stays straight. Selecting a machine keeps the text in place.

## 0.1.42 — 2026-12-16 — Experimental

- Confirm before closing OpenCNC Link with the editor open or changes pending. Choose **Save changes**, **Discard and close**, or **Cancel**. A failed save or conflicting edits keep the app open for review.
- Keep unsaved quick edits for each program and machine while switching files. Use **Save file** in either editor or `Ctrl+S` in the quick editor to update the PC file. **Revert** restores the quick editor's last opened or saved copy.
- Preserve the original encoding, line endings and G-ZERO setup report when saving. Check for changes on disk before replacing a file.
- Align the quick editor's line numbers across short and long programs and widen the **Go to line** field.
- Rename the **Program & transfer** toolbar button to **Pop out editor**.
- Make **Drip-feed…** larger and yellow in the transfer bar in both themes. It opens the setup tab without starting a transfer.

## 0.1.41 — 2026-12-16 — Experimental

- Start a new installation with **Add machine** or **Import profiles**. The transfer workspace opens when a machine is selected.
- Give the quick editor more room. Connection status sits next to the selected machine, and the program tools fit on one row in wide windows or two in smaller ones.
- Highlight the open PC file in the compact file list. Hover over a file to see its full path and size. **Edited copy** appears when the transfer copy differs from the source.
- Identify read-only CNC previews separately from PC programs. During a preview the transfer bar names the PC file and its destination. Active transfers show local progress as a percentage.
- Use the layers button beside machine search to group machines. The sun and moon buttons switch themes.

## 0.1.40 — 2026-12-15 — Experimental

- Move the Machines toggle to the top toolbar. The sidebar and its divider slide out together, giving the transfer workspace the full width when the list is collapsed.

## 0.1.39 — 2026-12-15 — Experimental

- Open and close the machine list using the three-line button beside **Machines**. The sidebar slides in and out when Windows animations are enabled. Reopening restores its width and the selected machine.
- Keep PC files and CNC directory browsing available while the machine list is collapsed.

## 0.1.38 — 2026-12-15 — Experimental

- Keep **Send program** in view in Basic and Advanced mode. The transfer bar shows the target machine and program, with progress and **Cancel** during a transfer.
- Keep the machine list, top toolbar, and notices in place when scrolling the transfer workspace. Compact tabs leave more editor space at narrow window widths.
- Group **Open program**, **Edit program**, and **Pop out** above the quick editor. Use **Focus editor** for more room and **View** for file panes and editor colors.
- Fit more entries in the CNC directory and provide a **Back to PC program** button from the read-only CNC preview. Show the **Remote files** tab for FTP profiles.

## 0.1.37 — 2026-12-14 — Experimental

- **Send program** connects on demand and reports connection failures with the machine and endpoint. Resolved connection notices clear, and repeating the same blocked action briefly moves the error banner.
- Setup provisions the signed FANUC FOCAS2 runtime and the app discovers it automatically.
- Customize the active-line highlight and share it through editor color presets.
- Use the horizontal Notepad++ menu bar in either layout. Open the editor in a focused pop-out directly from the transfer screen.
- Match Notepad++ controls to the workspace theme and restore quick editing in the transfer preview.
- Highlight connection status and show the action that matches it. Wrap error messages and display them on a yellow background.

## 0.1.36 — 2026-12-14 — Experimental

- Theme the color picker and add a screen eyedropper.
- Match the active-line highlight to the code background, tighten the Notepad++ gutter, and carry custom gutter colors across app themes.
- Keep editor navigation and acceptance in a shared toolbar in both embedded and pop-out editing. Back and the window close button return to the transfer workspace while retaining the draft.

## 0.1.35 — 2026-12-14 — Experimental

- Add visual text and background color pickers, typography options, and rules for address letters, words, ranges, and line prefixes in both program views.
- Import and export color preferences for the active theme. Include a George’s Notepad++ preset with the dark editor, light gutter, and CNC colors from the reference screenshot.

## 0.1.34 — 2026-12-14 — Experimental

- Return from **Accept for transfer** to the preview without exposing a standalone editor, and keep the draft and its undo history available on reopen.
- Use saved OpenCNC Link syntax colors for linked Notepad++ drafts, including exact G and M overrides. Set an independent Notepad++ editor background from **Colors…**.
- Keep the transfer bar compact and avoid updating the preview from a failed save of the active editor tab.

## 0.1.33 — 2026-12-14 — Experimental

- Embed the bundled Notepad++ editor in a full-width workspace and pop out the same open window.
- Accept edits from the editor in one click. Saving the working copy, including on close, refreshes the matching transfer preview.
- Expand the code preview by hiding the machine and file panels temporarily.

## 0.1.32 — 2026-12-14 — Experimental

- Open the upstream Notepad++ editor from **Edit program**. Save edits to a separate draft and load them into the transfer preview with **Use saved edits**.
- Bundle Notepad++ 8.9.9.1, G-code highlighting, and the corresponding upstream source. The Notepad++ window and OpenCNC Link can stay open independently.

## 0.1.31 — 2026-12-03 — Experimental

- Create and remove CNC folders on FANUC FOCAS and HEIDENHAIN LSV2. Folder removal requires an empty folder and typed confirmation.
- Add `DELETE` confirmation for program deletion on HEIDENHAIN. Create a destination folder directly from either control's send dialog.

## 0.1.30 — 2026-12-03 — Experimental

- Keep the program editor open in its own window with multiple tabs and separate undo histories. Switch between it and the transfer workspace while retaining drafts.
- Add regular-expression and whole-word search, previous/next matches, results, bookmarks, line operations, case conversion, wrapping and whitespace controls.
- Save a per-machine default from the send dialog independently of sending, and show the saved destination in the dialog.

## 0.1.29 — 2026-12-03 — Experimental

- Delete one selected FANUC program from its CNC folder after typing `DELETE`.
- Show green and red connection indicators on machine cards in both themes.
- Edit in a separate program window with Find and Replace, Save copy, and Use for transfer. Keep the workspace preview read-only.

## 0.1.28 — 2026-12-03 — Experimental

- Recognize FANUC named programs and common variations in `%` framing. Report local validation errors separately from CNC write errors.
- Show connection-specific diagnostics, including CNC folders and status for FANUC FOCAS and HEIDENHAIN LSV2.
- Open the program picker in the machine's default PC program folder, with Recents as a fallback.

## 0.1.27 — 2026-12-02 — Experimental

- Show the program blocks in G-ZERO `.T` files with a setup report and a closing `%` line only.
- Frame FANUC uploads for the FOCAS API and accept single ASCII O-number programs with an optional opening `%` line.
- Save a default destination from the CNC or FTP folder browser for each machine.

## 0.1.26 — 2026-11-30 — Experimental

- Share the bundled .NET runtime between the desktop app, simulator, and broker to reduce the download and installed size.
- Reduce temporary allocations for G-code highlighting and reuse file metadata from directory enumeration when scanning PC or network program folders.

## 0.1.25 — 2026-11-30 — Experimental

- Highlight G-code in the editor and CNC preview. Customize groups and individual G or M codes in **Colors…**, with presets saved separately for light and dark themes.

## 0.1.24 — 2026-11-27 — Experimental

- Show G-ZERO Lathe source lines read-only and guide operators to the posted program. Transfer posted G-ZERO code from its opening % line after the setup report.

## 0.1.23 — 2026-11-27 — Experimental

- Open allowed binary files such as `.L` read-only. Explain serial framing and flow-control conflicts before sending, and preserve the original bytes for compatible transfers.

## 0.1.22 — 2026-11-27 — Experimental

- Save complete named FANUC programs as `.nc` even when the control's program text has no O-number.
- Widen the CNC directory and hide the PC folder list while the CNC directory is open.
- Show the selected transfer's details in History and record the error message when a native CNC download fails.

## 0.1.21 — 2026-11-27 — Experimental

- Remove Activity and use its compact event row and text sizes in Serial monitor.

## 0.1.20 — 2026-11-27 — Experimental

- Show the current transfer line during drip-feed and retain the last line sent after a stop or completion. Selected-line starts show the absolute line in the transfer copy.
- Move Serial monitor to Advanced mode and display hex and ASCII on captured event rows, including XON and XOFF.

## 0.1.19 — 2026-11-27 — Experimental

- Show the latest TX and RX bytes as live hex and ASCII in Serial monitor by default.
- Make **Resume stream** explicit and add **Start from line** for profiles commissioned for selected-line starts.
- Place **Cancel** next to **Send program** in the Basic transfer bar.

## 0.1.18 — 2026-11-27 — Experimental

- Keep fields, editor panes, tabs, and toolbars aligned as the workspace resizes. Apply themed scrollbars throughout the workspace.
- Add a resizable CNC directory pane, remembered divider sizes, file-pane visibility controls, and program text zoom.

## 0.1.17 — 2026-11-27 — Experimental

- Choose a program directly in the **Drip-feed** pane and stay there after opening the file.
- Fade in themed dialogs when Windows animation effects are enabled.
- Show recent and folder files in Basic and Advanced modes with a resizable divider beside the editor.
- Highlight stopped transfers in the machine list and show a prominent **Acknowledge stop** button on the selected machine.
- Add a serial monitor with machine-specific TX/RX activity, XON/XOFF indicators, and optional byte samples.

## 0.1.16 — 2026-11-26 — Experimental

- Add **Connect all** and check shared-broker availability without holding idle leases.
- Add a **Drip-feed** pane in Basic and Advanced modes with live status, the last XON/XOFF signal, pause, resume, stop, and local transmission progress.
- Fix a crash when the editor scrolls past the last valid line during layout and retain the last local line count after an interrupted stream.

## 0.1.15 — 2026-11-26 — Experimental

- Reflow transfer panes in narrower windows, with a smaller machine sidebar and a pinned Basic Send bar.
- Add line numbers to the editor and CNC preview, remove the dashboard footer text, and show COM passthrough in Advanced mode only.
- Add Mazatrol Matrix Nexus HD I/O folder browsing, preview, and verified file copying through an existing folder.

## 0.1.14 — 2026-11-26 — Experimental

- Keep a large **Send program** button and the selected machine and filename visible in Basic mode.
- Combine the PC editor and CNC file browser in **Program & transfer** for FANUC and HEIDENHAIN.
- Focus the editor after opening an editable PC program and add an **Edit program** shortcut in Basic mode.
- Apply the app theme to errors and confirmations. Show **Physical COM port** only for serial connections.

## 0.1.13 — 2026-11-26 — Experimental

- Save and preview HEIDENHAIN programs using the iTNC's readable text export. Check for a complete, nonempty text export before saving.

## 0.1.12 — 2026-11-26 — Experimental

- Scroll the CNC directory and destination picker about one row per wheel notch. The app shares the same wheel speed across scrollable views.
- Choose the remote destination before sending to HEIDENHAIN or FANUC from either transfer tab.

## 0.1.11 — 2026-11-26 — Experimental

- Browse HEIDENHAIN iTNC 530 folders and preview or save `.H` and `.I` programs in **CNC files**.
- Send a program to the folder open in the HEIDENHAIN browser while preserving existing programs.

## 0.1.10 — 2026-11-26 — Experimental

- Match the title bars on the dashboard, Machine Profile, Settings, and app prompts in both themes.
- Include Python and pyLSV2 in the Windows installer and portable ZIP for HEIDENHAIN LSV2.
- Support a private installer built from a FANUC runtime folder licensed for internal deployment.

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
