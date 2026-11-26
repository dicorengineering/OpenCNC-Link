# User manual

## Machine setup

Add a profile with a descriptive name, exact control model and department/location. Select Waveshare TCP, Serial or FTP. Set the actual endpoint and review every serial field. TCP profile framing describes what the converter is expected to use; it does not change device settings. FTP typically uses port 21, configured explicitly.

Use **Edit**, **Copy**, **Remove**, and profile import/export. Imports create new IDs, exclude credentials and disable hardware DNC commissioning. Search matches names, models, manufacturer and group. Turn grouping off for a flat dashboard. Themes and grouping persist locally.

**Basic** shows the machine list, file preview and routine transfer actions. Select a Waveshare machine to see **COM passthrough**. Switch to **Advanced** for the folder library, diagnostics, activity and history, DNC controls, and profile import/export. The chosen view is saved locally. [COM passthrough setup](legacy-com.md).

Open **Settings** to control launch at Windows sign-in and whether saved machines connect when the app opens. Startup connections check direct TCP, serial and file services in the background. Exclude individual machines using **Connect on startup (direct connections)** in the profile editor. Shared broker profiles request access when sending so opening the app leaves the CNC available to other workstations.

## Select and send

Select a machine, then **Browse** (`Ctrl+O`) or drop a program onto the window. Each machine keeps its own open program and edit buffer while the app is running. The app checks the machine's **Program extensions** when opening and before sending. **Folder** selects a local directory, network drive or SMB path. The library lists up to 5,000 files that match the selected machine's extensions.

Make quick edits in the program editor. **Go to line** (`Ctrl+G` from the editor) uses physical file line numbers starting at 1. Edited text goes into the transfer copy and leaves the source file intact. Files over 2 MiB show the first 32 KiB and send from the complete original. Files with mixed line endings or an encoding the editor cannot round-trip also open read-only. Preflight scans the complete transfer copy and checks raw serial framing and software-flow bytes. It detects an O-number in the first 32 KiB and computes SHA-256.

You can also pass a program path as the first command-line argument to `OpenCnc.Desktop.exe`. It opens the preview only and never automatically connects or sends.

**Send program** (`Ctrl+Enter`) starts memory-upload style streaming or a file upload for native and FTP profiles. For direct TCP and serial, click **Connect** first. Shared broker profiles request and release access automatically for a send started while disconnected. **DNC drip-feed** requires a commissioned profile. If **Wait for initial XON** is enabled, set the control ready after starting the send so it can issue a fresh XON. An already-observed XOFF still controls flow.

Progress counts bytes accepted locally. Completion distinguishes local transmission and estimated serial drain. No raw TCP/serial status proves CNC receipt. Verify at the control after every transfer. FTP success additionally requires matching remote SIZE; it does not validate CNC interpretation.

**Pause** is independent of CNC flow. **Resume** cannot override XOFF. **Cancel** (`Esc`) stops new attempts and closes an active stream. Bytes already queued outside the application cannot be recalled. After an interruption, the machine details show a notice that survives app restart. Check the CNC and converter queues, then click **Acknowledge** beside the notice. Start the next transfer separately.

## Receive

Connect, choose **Receive**, and select a new `.partial` destination. Then initiate PUNCH/output at the CNC. OpenCNC does not send unsolicited ready/test characters. Incoming XON/XOFF are interpreted as flow in that mode and not written as file payload. Cancel to end capture, or a 60-second silence timeout ends it. The file remains partial until the operator verifies the contents and ending. There is no guessed end-of-program detection. Overflow of the bounded file queue interrupts with an error instead of silently dropping program bytes.

## FTP

Configure username/password, port, passive/active mode, encoding, filename restriction, remote directory and optional explicit TLS. **Remote files → Browse** lists the directory. Double-click a directory or use **Open folder**; **Up** navigates to its parent. Upload uses the selected local program; existing remote files require confirmation. Download requires a new local filename and promotes a temporary file only after remote SIZE verification. Rename refuses an existing destination. Delete always requires confirmation. A failed upload may leave a partial remote file; inspect it before retrying. Connection establishment retries are bounded; program uploads are not silently retried.

For FANUC CNC memory or iTNC program files over Ethernet, use a **FANUC FOCAS** or **HEIDENHAIN LSV2** profile and follow the [native Ethernet setup](native-cnc.md).

## Diagnostics and recovery

**Test TCP reachability** opens a short connection without sending program bytes. In shared mode it also verifies that the broker can reserve the converter and reach its data port. Disconnect an existing session before testing that machine. **Device web settings** opens the converter's HTTP management UI. With a shared broker profile, enter the converter's address in **Waveshare web host**.

Idle read errors/EOF and TCP keepalive failures trigger backoff reconnection. Keepalive is not proof of health during an idle period, and no payload heartbeat is sent. Active transfers never reconnect-and-replay. The diagnostics tab shows framing, counts, last controls, retry attempts, timing and ownership notes. Use **Activity** for the live log and throughput graph. Optional payload monitoring shows a sample of the first 64 bytes per event. The UI retains its latest 500 events. Diagnostic export omits payloads and credentials. Rotating JSON logs retain state and flow events for 14 files. Raw FTP conversations are excluded.

Independent machines may transfer concurrently. Each endpoint is locked locally; use the shared broker and network restrictions for multiple workstations. See [ownership](ownership.md).
