# Architecture and invariants

OpenCNC Link 0.1.0 is an experimental Windows .NET 10 / WPF application. The engine has no WPF dependency.

* **Core**: profiles, transport contracts, monotonic pacing, flow state, connection supervisor, streaming transfer and receive, byte-preserving program preparation.
* **Infrastructure**: TCP, physical serial, FluentFTP, SQLite and Windows DPAPI. Secrets never enter profile JSON.
* **Desktop**: MVVM dashboard, profile editor, program library, diagnostics, history, FTP browser, operator interruption acknowledgment.
* **Simulator**: bounded converter and CNC buffers, serial drain, XON/XOFF, latency and disconnect injection. No machine connection is required.
* **Broker**: optional exclusive TCP forwarding service. Restrict converter access to the broker IP through network ACLs. Local locks alone cannot enforce workstation-wide ownership.
* **Tests**: engine regression tests and local TCP/FTP integration tests.

One connection has one reader and one active send/receive operation. XOFF changes state independently of writes. An in-flight write cannot be recalled; its size is bounded. No program write is retried. An interrupted or cancelled operation latches operator intervention; connection recovery cannot replay the stream.

The pacer permits one bounded burst, then waits until its estimated serial duration has elapsed. Late timers move the next deadline forward; they never accumulate credit. XOFF freezes the drain estimate. Software estimates cannot bound an undocumented device queue under every network condition; they are not physical acknowledgments.

Completion states distinguish local acceptance from estimated drain. No raw transport can emit CNC-confirmed completion. Restart safety is always **unknown: inspect CNC and buffered data** following interruption or cancellation.

UI diagnostics are bounded, sampled, and opt-in for payload data. Receive-to-file queues have a hard limit; overflow interrupts rather than silently dropping data. TCP keepalive uses socket options, never data-channel heartbeat characters.
