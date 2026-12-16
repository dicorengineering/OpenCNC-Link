# Hardware verification matrix

Dicor reported shop testing on all its machines except the DMU 50 on 2026-12-16. This is operator feedback across earlier builds. The exact software versions, control firmware and results by operation have not yet been recorded. The table below tracks documented verification for each feature.

For a 1.0 candidate, record the installed build, machine, control and firmware, connection type, date, operation and result. Start with the existing shop results and the remaining DMU 50 check. For each supported workflow, verify the transferred file against the intended program, including any expected line-ending or header changes. Record multi-PC access, interruption recovery and drip-feed results separately. Keep unverified workflows marked experimental.

| Area | Required physical evidence | Current result |
|---|---|---|
| Exact Waveshare model/firmware | Transparent data, framing, packetization, real buffer behavior | Unverified |
| XON/XOFF forwarding | Observe 0x11/0x13 on TCP and RS232 under each device flow mode | Unverified; manufacturer pages conflict |
| XOFF tail/headroom | Measure residual serial bytes under worst expected delay/stall | Unknown; defaults are not capacity claims |
| DNC | Repeated no-cut tests larger than control memory, extended pauses | Unverified, experimental |
| Converter recovery | Power loss, Ethernet loss, TCP keepalive timing, retained buffers | Simulator tested; hardware unverified |
| Physical COM | USB/native driver cancellation, RTS/CTS and DTR/DSR behavior | Adapter implemented; hardware unverified |
| Fanuc RS232/DNC | Exact control/options, cable, parameters, delimiters | Unverified; no universal pinout |
| Fanuc Ethernet FTP | Confirm CNC-side compatible FTP server and directory | Unverified; not every control supports this |
| FANUC FOCAS2 | Confirm CNC file browsing, upload and download on the exact control and firmware | Simulated SDK transfers. Windows setup download, signatures and runtime discovery verified locally. |
| Matrix/Matrix Nexus FTP | Firmware/option, server role, SIZE/listing/names/file formats | Generic local FTP tested only |
| Matrix Nexus HD I/O | Control can import and export through the configured folder, supported extensions and share access | Local-folder browse, publish and receive tested. Physical control and shop share pending. |
| FTPS | Control-specific TLS versions, certificate chain, data mode | Implemented, no control/server TLS validation yet |
| Shared ownership | Broker-only network route and competing workstation test | Local independent-client broker test; network deployment unverified |
| Installer/platform | Fresh-machine install/uninstall, upgrade, DPI, accessibility | Local build/smoke checks only; no signed release certification |

Device discovery, firmware management, proprietary protocols, proven physical-byte acknowledgments and CNC execution control are not implemented. A transparent converter cannot provide those merely because TCP is connected.
