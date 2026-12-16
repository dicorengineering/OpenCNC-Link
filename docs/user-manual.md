# User manual

## Machine setup

On a new PC, choose **Add machine** to create a profile or **Import settings…** to use a settings file or earlier machine profile export. To try the app without a physical connection, switch to **Advanced** and select **Add simulator profile**.

Add a profile with a descriptive name, exact control model and department/location. Choose the connection type and enter its endpoint. **Physical COM port** is for a serial cable or USB-to-serial adapter plugged into the PC. TCP profile framing describes what the converter is expected to use; it does not change device settings. FTP typically uses port 21, configured explicitly.

Use **Edit**, **Copy** and **Remove** to manage profiles. Search matches names, models, manufacturer and group. Use the layers button beside **Search machines** to group the list by department or location. The sun or moon beside **Settings** switches between light and dark mode. The app remembers both choices on this PC.

**Basic** shows the machine list, file browser, editor, and routine transfer actions. **Advanced** adds diagnostics, transfer history, **Config**, **Serial monitor** for Waveshare or physical serial machines, and **COM passthrough** for Waveshare machines. Drip-feed appears in both modes on compatible profiles. The chosen view is saved locally. [COM passthrough setup](legacy-com.md).

Open **Settings** to control launch at Windows sign-in and whether saved machines connect when the app opens. Startup connections check direct TCP, serial and file services in the background. Exclude individual machines using **Connect on startup (direct connections)** in the profile editor. Use **Connect all** at the top to connect or check every saved machine manually, including machines excluded from startup. The button skips busy machines and those awaiting interruption acknowledgment. Broker checks release their lease immediately so other workstations can still send.

Machine cards show green for an open serial connection or a file service that responded, and red for a disconnected machine. For FANUC, HEIDENHAIN, FTP, and Mazak the indicator reflects the latest connection check or successful file operation. Shared brokers open their serial connection on demand.

## Move settings between PCs

1. In **Advanced**, open **Config → Export all settings…** and save the `.opencnc.json` file. It contains addresses, usernames, paths and notes in plain text. Share it only with trusted operators.
2. On the other PC, select **Import settings…** on the welcome screen or under **Advanced → Config**. Open the file. Older profile-only JSON files show only the machine options.
3. Check the selection, then choose **Import selected**. Use **Clear all** to start with just the items you need. **Add** creates a new local machine. **Update** matches a local ID or a unique machine name and is unchecked initially. Unselected machines remain in place.

To copy only folders, clear everything, check **Default folders**, then select the matching machines. This moves the PC program folder, CNC destination and FTP folder. The native browser root and Mazak HD I/O share are part of the connection. **COM passthrough** copies the port choice. Verify the port and folder access on each PC.

Updating **Connections and program rules** disconnects the selected machines. Finish active operations and save pending edits first. Check addresses, enter FTP passwords on the new PC and confirm local DNC commissioning again. Importing settings does not start a transfer. The connect-on-launch choice applies the next time you open the app.

You can also select theme, mode, grouping, pane sizes and visibility, zoom, either editor palette, startup preferences and the custom FANUC runtime location. Windows sign-in and the runtime path require explicit selection. Verify the local runtime before accepting its path. Use **View → Editor colors…** for standalone color presets.

The file covers OpenCNC Link settings. Saved passwords, programs, working drafts, recent files, transfer history, live status, Notepad++'s own private files and runtime binaries stay local.

## Select and send

Select a machine, then choose **Open program…** (`Ctrl+O`) or drop a program onto the window. In Basic and Advanced mode, the machine list and transfer bar stay in place while you scroll the transfer workspace. The transfer bar shows the target machine and program and keeps **Send program** within reach. The **Remote files** tab appears for FTP profiles. Each machine keeps its own open program and edit buffer while the app is running. The app checks the machine's **Program extensions** when opening and before sending.

**Send program** opens the connection if needed. If it cannot connect, the yellow banner names the machine and endpoint and shows the cause. The banner clears when the connection succeeds. Repeating a blocked action briefly moves the banner when Windows animations are enabled.

An allowed extension such as `.L` can contain text or binary data. Binary programs open read-only and retain their original bytes on compatible file-transfer connections. If the file contains bytes the selected serial framing or XON/XOFF flow control cannot carry intact, OpenCNC Link shows the reason and disables sending. Export a plain-text NC program for that serial connection.

G-ZERO Lathe source files open as a read-only source preview when `.L` is on the machine's list. Use **F12 → Post Process** in the full G-ZERO Lathe application with the post for the target machine. Include `.T` in the machine's extensions and open the generated file in OpenCNC Link. If a post includes a setup report, the editor and transfer copy start with the program after that report. Both posts with an opening `%` line and posts that start directly with program blocks are supported. [G-ZERO Lathe reference](https://www.g-zero.com/DownL/Manuals/l-basics.pdf)

**Edit machine → Program** provides literal prefix and suffix text, line-ending conversion and an option to ensure `%` delimiters on the transfer copy. These framing settings are for connections that accept a configurable file or serial stream. FANUC FOCAS uses its protocol's framing automatically.

Choose **Folder…** above **Recent files** or set **Default PC program folder (local / SMB)** in **Edit machine** to choose where the program picker opens. With no configured folder, the picker uses the latest program's folder for that machine when available.

In **CNC files**, browse into a folder and click **Make default**. You can also select a folder in the send dialog and click **Make default** there. The dialog displays the saved path, and you can close it after saving. The machine and send dialog open in that folder after restarting. Select **Clear default** in that folder to restore the machine's original starting folder. In the FTP **Remote files** tab, **Make default** updates the **Remote program directory**.

The file pane remembers the last 20 programs opened for each machine on that PC. **Folder** adds files from a local directory, network drive or SMB path. The folder list shows up to 5,000 matching files. The open file is highlighted in teal. Hover over a filename to see the full path and file size.

**Edited copy** marks unsaved changes. Switch programs or machines without losing quick edits during the session. Other edited programs for the selected machine appear under **Unsaved edits**. To discard changes to the current transfer copy, choose **Revert**. The quick editor reserves space for five digits beside each line and expands for longer programs. Enter a line number such as `10000` and select **Go to line**.

Choose **Save file** in the quick editor or the full editor to write changes to the original PC file. In the quick editor you can also press `Ctrl+S`. Saving keeps the existing encoding, line endings and any hidden G-ZERO setup report. If another person or program has changed the file on disk, OpenCNC Link stops the save so you can review the changes.

When you open a read-only **CNC preview**, the transfer bar still shows the PC file that **Send program** will use. Choose **Back to PC program** to return to your edits. The percentage during a transfer shows local progress and cannot confirm delivery at the control.

Drag the dividers for the machine list, CNC directory, and the PC files and editor. Double-click a divider to reset it, or focus it and use the arrow keys. In narrow windows some panes stack and their dividers move vertically. Use **View** to show or hide the file panes. **Open program…** remains available while browsing CNC files. The percentage menu changes editor and preview text size. OpenCNC Link remembers these settings on that PC.

In **Program & transfer**, select **View → Editor colors…**. The full editor has a **Colors…** button. Select a style, then click its text or background swatch to open the picker. Choose **Eyedropper**, click a color anywhere on the screen, then select **Select color**. Press Esc to cancel sampling. You can enter `#RRGGBB` directly or set bold and italic. **Active line highlight** has its own swatch and is included in exported presets. Leave it blank to follow the code background automatically. The Notepad++ background, preview background, and gutter colors have separate settings.

Choose **Add rule** to color address letters such as `F,S`, exact words such as `G0,M8,BEGIN`, an inclusive address range such as `G54..G59`, or lines starting with a prefix such as `[`. For numeric words, a rule can color the entire word, just the address letter, or just the value. Higher rules take priority for the part they match. Rules inherit unset properties from the plain-text style. Leading zeros and trailing decimal zeros match the same numeric word.

Use **Import colors…** and **Export colors…** to move a preset between computers. Import loads a draft into the window. **Save colors** applies it to the current light or dark theme. To try the reference colors, import the bundled [George’s Notepad++ preset](../examples/George-NotepadPlusPlus.opencnc-colors.json).

Make quick edits to local text programs directly in **Program & transfer**. Select the three-line button beside **OpenCNC Link** in the top toolbar to collapse or reopen the machine list. Collapsing the list gives its full width to the transfer workspace. Choose **Edit program** for the full editor or **Pop out editor** to open it in its own window. Both layouts show the Notepad++ menu bar above the editor icons. Use **Pop out** and **Embed editor** to move the same draft between windows. For a program in a CNC directory, use **Save to PC** before editing.

Click **Accept for transfer** in the editor toolbar to return to the preview with the current draft. **Back to transfer** or the pop-out window’s close button returns to the preview and keeps the draft open for further editing. **Edit program** reopens the draft and its undo history. Use **Send program** after review. In Notepad++, `Ctrl+S` saves the working draft and updates the matching preview. Neither action overwrites the original PC file. When the preview cannot be updated immediately, reopen the matching machine and program and choose **Load saved draft**. If you save under a new filename with **Save As**, open that file separately in OpenCNC Link. [Notepad++ manual](https://npp-user-manual.org/)

Closing the main OpenCNC Link window with the full editor open or unsaved changes prompts you to confirm. **Cancel** keeps the app open. **Save changes** saves the listed PC files one at a time and closes the app. If a save fails or two editors have conflicting changes, the app stays open for review. Files already saved stay saved. **Discard and close** exits without writing the pending changes to the original files.

The bundled editor keeps its settings and saved drafts under `%LOCALAPPDATA%/OpenCncLink/NotepadPlusPlus` by default. It uses its own settings directory and opens a window per OpenCNC draft. An unpackaged developer build uses the built-in editor when the Notepad++ runtime is absent.

Files over 2 MiB show the first 32 KiB and send from the complete original. Files with mixed line endings or an encoding the editor cannot round-trip also open read-only. Preflight scans the complete transfer copy and checks raw serial framing and software-flow bytes. It detects a program header in the first 32 KiB and computes SHA-256.

You can also pass a program path as the first command-line argument to `OpenCnc.Desktop.exe`. It opens the preview only and never automatically connects or sends.

**Send program** (`Ctrl+Enter`) starts memory-upload style streaming or a file upload for native and FTP profiles. For direct TCP and serial, click **Connect** first. Shared broker profiles request and release access automatically for a send started while disconnected. **DNC drip-feed** requires a commissioned profile. If **Wait for initial XON** is enabled, set the control ready after starting the send so it can issue a fresh XON. An already-observed XOFF still controls flow.

Progress counts bytes accepted locally. Completion distinguishes local transmission and estimated serial drain. No raw TCP/serial status proves CNC receipt. Verify at the control after every transfer. FTP success additionally requires matching remote SIZE; it does not validate CNC interpretation.

**Pause** is independent of CNC flow. **Resume** cannot override XOFF. **Cancel** (`Esc`) stops new attempts and closes an active stream. In Basic mode, **Cancel** is beside **Send program**. Bytes already queued outside the application cannot be recalled. After an interruption, the machine details show a notice that survives app restart. Check the CNC and converter queues, then click **Acknowledge stop** beside the notice. Start the next transfer separately.

## Drip-feed

Select a commissioned Waveshare or physical serial profile and click the yellow **Drip-feed…** button beside **Send program**. This opens setup without starting the stream. Click **Choose program…** in the pane or press `Ctrl+O`. The filename appears beside the button. With **Wait for initial XON** enabled, click **Start drip-feed** and then put the control in DNC receive mode while the app is waiting. Each send waits for a fresh XON. The pane shows the stream state, last XON or XOFF observed, and bytes and line endings accepted by the local transport. **Pause** holds the active stream. **Resume stream** continues from the same point when the control allows it. A CNC XOFF still requires XON. **Stop** ends the stream and calls for the normal interruption acknowledgment once the control and converter have been checked. Use **Review program** to open the editor and **Go to line**.

**Current transfer line** shows the line containing the most recent byte accepted by the local transport. After a stop or completion, that position stays visible as **Last sent line**. Both numbers refer to the prepared transfer copy and include the starting offset when you use **Start from line…**.

After a disconnect or stop, follow the CNC's established restart procedure. The local count describes transmission, and the control may have executed fewer blocks. For setups validated to accept a stream that begins at an approved restart point, enable **Allow drip-feed from a validated start line** in **Machine profile → DNC validation**. After acknowledging the stop and reconnecting, click **Start from line…** and enter the one-based physical line in the transfer copy. The count includes any prefix or delimiter your profile added. Review the first line shown in the confirmation. The app sends from that line through the end of the copy. Set up the control for your approved restart point before confirming. [DNC commissioning](dnc-safety.md)

When a transfer stops and needs acknowledgment, the machine list marks it. Select that machine and check the CNC and converter queues, then click **Acknowledge stop** in the machine header to unlock transfer controls.

## Serial monitor

Switch to **Advanced**, select a Waveshare or physical serial profile, and open **Serial monitor**. It shows TX and RX counts and the last observed XON or XOFF. Captured event rows show **HEX** and **ASCII** directly. Select a row to expand its sample. **Latest TX bytes** and **Latest RX bytes** show a rolling sample of up to 64 bytes per direction. The selected machine is sampled even while you use another tab or Basic mode. Clear **Capture live bytes** to stop that capture. The payload option in **Diagnostics** can still collect samples for all machines. Some converters consume flow-control characters before they reach Windows.

## Receive

Connect, choose **Receive**, and select a new `.partial` destination. Then initiate PUNCH/output at the CNC. OpenCNC does not send unsolicited ready/test characters. Incoming XON/XOFF are interpreted as flow in that mode and not written as file payload. Cancel to end capture, or a 60-second silence timeout ends it. The file remains partial until the operator verifies the contents and ending. There is no guessed end-of-program detection. Overflow of the bounded file queue interrupts with an error instead of silently dropping program bytes.

## FTP

Configure username/password, port, passive/active mode, encoding, filename restriction, remote directory and optional explicit TLS. **Remote files → Browse** lists the directory. Double-click a directory or use **Open folder**; **Up** navigates to its parent. Upload uses the selected local program; existing remote files require confirmation. Download requires a new local filename and promotes a temporary file only after remote SIZE verification. Rename refuses an existing destination. Delete always requires confirmation. A failed upload may leave a partial remote file; inspect it before retrying. Connection establishment retries are bounded; program uploads are not silently retried.

For FANUC CNC memory or iTNC program files over Ethernet, use a **FANUC FOCAS** or **HEIDENHAIN LSV2** profile and follow the [native Ethernet setup](native-cnc.md).

## Diagnostics and recovery

**Test TCP reachability** opens a short connection without sending program bytes. In shared mode it also verifies that the broker can reserve the converter and reach its data port. Disconnect an existing session before testing that machine. **Device web settings** opens the converter's HTTP management UI. With a shared broker profile, enter the converter's address in **Waveshare web host**.

Idle read errors/EOF and TCP keepalive failures trigger backoff reconnection. Keepalive is not proof of health during an idle period, and no payload heartbeat is sent. Active transfers never reconnect-and-replay. The diagnostics tab shows framing, counts, last controls, retry attempts, timing and ownership notes. **Serial monitor** shows the live event log for the selected serial or Waveshare machine. Optional payload monitoring shows a sample of the first 64 bytes per event. The UI retains its latest 500 events. Diagnostic export omits payloads and credentials. Rotating JSON logs retain state and flow events for 14 files. Raw FTP conversations are excluded.

Independent machines may transfer concurrently. Each endpoint is locked locally; use the shared broker and network restrictions for multiple workstations. See [ownership](ownership.md).
