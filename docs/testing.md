# Testing and regression acceptance

Run `scripts/build.ps1` after installing .NET 10 and `pyftpdlib==2.1.0`. Tests use loopback endpoints and temporary files; no test uses a configured production machine. FTP tests start a disposable Python server with test-only credentials. TRX results are under `tests/OpenCnc.Tests/TestResults/` and GitHub Actions artifacts.

## Coverage

| Requirement / historical failure | Regression evidence |
|---|---|
| No virtual COM dependency | Real loopback TCP integration through `TcpTransport` |
| Small and larger-than-buffer programs | Exact byte comparison through separate finite converter/CNC queues |
| Sender falsely reports physical completion | Local completion and estimated drain are distinct; CNC acknowledgment remains null |
| Serial framing/pacing | 4800/7E1 = 480 B/s; virtual-clock duration, burst and queue limits |
| Delayed scheduler catches up unsafely | Injected 10-second clock delay; each subsequent write still waits its deadline |
| XOFF during write | First write injects XOFF; next write is delayed until XON with exact output order |
| Long receiver pause | Explicit execution stall reaches high-water; no overflow after resume |
| Idle XOFF forgotten | New transfer preserves an observed idle XOFF |
| Manual resume ignores CNC pause | Independent gates; manual resume cannot clear XOFF |
| Initial XON / pause timeouts | Explicit timeout tests with virtual clock |
| Idle power loss/reconnect | Simulator drops socket, accepts fresh connection, receives no program payload |
| Active disconnect/replay | Interrupted result and latch; reconnection receives no replayed bytes |
| Disconnect while paused | Waiting-for-XON operation interrupts promptly |
| Cancellation | Sending, XOFF pause, initial-XON wait and reconnect shutdown |
| Multiple profiles | Independent concurrent TCP sessions; local duplicate endpoint rejected |
| Multiple independent clients | Broker rejects second client and forwards only owner's bytes |
| Legacy COM fallback | Simulated COM endpoint and real TCP socket verify bidirectional bytes, XOFF/XON, endpoint exclusivity, no reconnect and handoff to native mode |
| FTP upload/download | Real local server, active and passive, exact bytes, SIZE, rename, delete, overwrite protection |
| FTP interruption/replay | Server drops data and control connections during upload; exactly one STOR and no REST/APPE commands |
| Receive capture | Exact incoming bytes saved; cancellation preserves a partial capture and requires acknowledgment |
| Credential protection | DPAPI encrypted storage round trip under the Windows test user |
| Program transformations | Original exact bytes; explicit CR/LF/CRLF and percent delimiters on separate snapshot |
| Persistence/logs | SQLite profiles/settings/history round trips, RX/TX event observations, secret-free exports |
| Drip-feed commissioning | Noncommissioned hardware profile rejected by session API |

The simulator fragments reads to exercise TCP stream semantics, separately paces physical output, supports network latency and injected disconnects, and detects finite-queue overflow. It intentionally does not emulate every Waveshare firmware behavior. No test asserts TCP packet boundaries are CNC blocks.

## Manual checks

Inspect light/dark UI, profile editing/validation, file picker and drag/drop, preview, simulator send, diagnostics, history, graceful shutdown and reopening persistent profiles. Verify cancellation/interruption acknowledgment and multi-machine operation. For physical validation use [controlled commissioning](dnc-safety.md), not automated cutting tests.

## Interpretation

Passing tests establishes the behavior of these implementations under the fixtures only. It does not establish real-machine compatibility, deterministic timing, industrial certification or physical-delivery confirmation. FTPS handshakes, device management, real serial driver behavior, multi-workstation network failure modes and all CNC-specific integrations require separate evidence.
