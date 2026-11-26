# Phase status — 0.1.0

The solution is an implemented experimental foundation, not a fully hardware-validated replacement for all legacy CNC workflows.

| Phase | Implemented | Build/test evidence | Outstanding |
|---|---|---|---|
| 1: Windows application | WPF/MVVM, profiles, SQLite, logs, library, TCP session management | Release build; profile/settings/history tests; light/dark GUI, profile save, sample send, history and shutdown inspected | Broader accessibility/DPI/platform validation |
| 2: TCP / serial | Direct TCP, COM adapter, streaming send/capture, keepalive/idle reconnect, pacing/diagnostics | Core+transport build; real loopback TCP tests | Physical COM driver/cable and converter tests |
| 3: DNC / flow | Separate receive path, XON/XOFF/manual gates, bounded bursts, no replay, simulator, persistent UI interruption record | Pacing/flow/interruption regression suite | All hardware DNC commissioning; not validated for cutting |
| 4: FTP | Configurable FTP/explicit FTPS, browse/upload/download/rename/delete, SIZE check, DPAPI | Active/passive local FTP integration passed | Actual Fanuc/Mazak server behavior and FTPS compatibility |
| 5: Multiple machines | Grouped dashboard, concurrent independent sessions, import/export, exclusive broker | Concurrent machine tests and independent-client broker test | Managed service deployment/authentication, broker network ACL verification |
| 6: Release | MIT repo, full disclaimer, documentation, CI, license inventory, portable and per-user installer scripts | Release build and local packaging checks | Signing, fresh-machine/upgrade QA, real GitHub publication |

Not implemented: device discovery/native management SDK, proprietary FANUC/MAZATROL protocols, automatic CNC motion commands, protocol-specific receipt acknowledgment, execution-aware restart, a Windows service installer, full G-code parser, recursive library indexing, or manufacturing certification. The application uses documented browser management as the practical device configuration path.

First core test run found a simulator disposal race and a virtual-time floating-point deadline edge; both were corrected. The flow-pressure fixture was made explicit rather than relying on host timing. UI inspection found and corrected a derived-window styling issue, small-display layout pressure and synchronous shutdown reentrancy. A restore vulnerability warning in the original SQLite transitive dependency was resolved by pinning the updated native bundle.

## Local validation — November 25, 2026

* .NET SDK 10.0.404: Release solution build completed with zero warnings and zero errors.
* xUnit: **33 passed, 0 failed, 0 skipped**, including active/passive FTP and a dropped-upload test proving one STOR with no REST/APPE replay.
* Desktop: opened and persisted the loopback profile, previewed the 102-byte sample, connected and sent it to the simulator, observed the explicitly unconfirmed drain status and matching history record, switched themes, saved a profile, and closed/reopened without a crash file.
* Receive capture, interruption acknowledgment, idle reconnect, concurrent machines, broker exclusivity, DPAPI storage and byte transformations are covered by automated fixtures.
* Windows x64 self-contained packaging is provided. A fresh Windows VM installation/upgrade/uninstall, signing, real COM adapters, exact Waveshare firmware and physical Fanuc/Mazak controls remain unverified. File-picker opening was inspected; full drag-and-drop and accessibility coverage remain manual QA tasks.

The FTP implementation uses one low-level data stream per operation because the library's high-level upload helper can internally resume interrupted data transfers. Only initial connection establishment is retried. A local completion response plus SIZE match establishes FTP server acceptance, not CNC program validity or execution.
