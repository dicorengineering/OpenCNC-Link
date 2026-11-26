# User manual

## Machine setup

Add a profile with a descriptive name, exact control model and department/location. Select Waveshare TCP, Serial or FTP. Set the actual endpoint and review every serial field. TCP profile framing describes what the converter is expected to use; it does not change device settings. FTP typically uses port 21, configured explicitly.

Use **Edit**, **Copy**, **Remove**, and profile import/export. Imports create new IDs, exclude credentials and disable hardware DNC commissioning. Search matches names, models, manufacturer and group. Turn grouping off for a flat dashboard. Themes and grouping persist locally.

**Basic** shows the machine list, file preview and routine transfer actions. Select a Waveshare machine to see **COM passthrough**. Switch to **Advanced** for the folder library, diagnostics, activity and history, DNC controls, and profile import/export. The chosen view is saved locally. [COM passthrough setup](legacy-com.md).

Open **Settings** to control launch at Windows sign-in and whether saved machines connect when the app opens. With startup connection enabled, the app opens TCP/serial connections and checks the configured FTP directories in the background. A failed connection does not stop attempts for the other machines. Cancel an in-progress attempt or disconnect an idle connection from the selected machine. Shared broker connections reserve their CNC. Exclude individual machines using **Connect when OpenCNC Link opens** in the profile editor.

## Select and send

Select a machine, **Connect**, then **Browse** (`Ctrl+O`) or drop a program file onto the window. Dropping selects and previews; it does not immediately transmit. **Folder** selects a local directory, network drive or SMB path. The library lists up to 5,000 files in that directory and filters configured extensions; navigate to a more specific directory for larger libraries. Search filters filenames.

Preview is read-only and bounded to 32 KiB. Preflight scans the complete transfer snapshot, detects an O-number in the preview, computes SHA-256 and rejects bytes incompatible with configured serial data bits or host software flow. It does not validate machining safety or full G-code semantics. The source is copied to a temporary snapshot using bounded memory; disk space approximately equal to the program size is required. The snapshot prevents source edits during transmission.

You can also pass a program path as the first command-line argument to `OpenCnc.Desktop.exe`. It opens the preview only and never automatically connects or sends.

**Send program** (`Ctrl+Enter`) starts memory-upload style streaming, or FTP upload on an FTP profile. **DNC drip-feed** uses the same paced engine but requires a commissioned profile. Wait-for-initial-XON expects a fresh XON after the operation begins; set the control ready after starting the send. An already-observed XOFF is never discarded by starting a new transfer.

Progress counts bytes accepted locally. Completion distinguishes local transmission and estimated serial drain. No raw TCP/serial status proves CNC receipt. Verify at the control after every transfer. FTP success additionally requires matching remote SIZE; it does not validate CNC interpretation.

**Pause** is independent of CNC flow; **Resume** cannot override XOFF. **Cancel** (`Esc`) stops new attempts and closes an active stream. Bytes already queued outside the application cannot be recalled. A failed/cancelled operation records an interruption latch that survives app restart. Inspect the CNC and converter, then use **Acknowledge interruption**. Acknowledging never resumes or restarts a program.

## Receive

Connect, choose **Receive**, and select a new `.partial` destination. Then initiate PUNCH/output at the CNC. OpenCNC does not send unsolicited ready/test characters. Incoming XON/XOFF are interpreted as flow in that mode and not written as file payload. Cancel to end capture, or a 60-second silence timeout ends it. The file remains partial until the operator verifies the contents and ending. There is no guessed end-of-program detection. Overflow of the bounded file queue interrupts with an error instead of silently dropping program bytes.

## FTP

Configure username/password, port, passive/active mode, encoding, filename restriction, remote directory and optional explicit TLS. **Remote files → Browse** lists the directory. Double-click a directory or use **Open folder**; **Up** navigates to its parent. Upload uses the selected local program; existing remote files require confirmation. Download requires a new local filename and promotes a temporary file only after remote SIZE verification. Rename refuses an existing destination. Delete always requires confirmation. A failed upload may leave a partial remote file; inspect it before retrying. Connection establishment retries are bounded; program uploads are not silently retried.

For FANUC CNC memory or iTNC program files over Ethernet, use a **FANUC FOCAS** or **HEIDENHAIN LSV2** profile and follow the [native Ethernet setup](native-cnc.md).

## Diagnostics and recovery

**Test TCP reachability** opens a short connection without sending program bytes. In shared mode it also verifies that the broker can reserve the converter and reach its data port. Disconnect an existing session before testing that machine. **Device web settings** opens the converter's HTTP management UI. With a shared broker profile, enter the converter's address in **Waveshare web host**.

Idle read errors/EOF and TCP keepalive failures trigger backoff reconnection. Keepalive is not proof of health during an idle period, and no payload heartbeat is sent. Active transfers never reconnect-and-replay. The diagnostics tab shows framing, counts, last controls, retry attempts, timing and ownership notes. Use **Activity** for the live log and throughput graph. Optional payload monitoring shows a sample of the first 64 bytes per event. The UI retains its latest 500 events. Diagnostic export omits payloads and credentials. Rotating JSON logs retain state and flow events for 14 files. Raw FTP conversations are excluded.

Independent machines may transfer concurrently. Each endpoint is locked locally; use the shared broker and network restrictions for multiple workstations. See [ownership](ownership.md).
