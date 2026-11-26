# Contributing

Build with .NET 10, install the Python FTP test dependency, and run `scripts/build.ps1`. Use the simulator before any hardware experiment. Do not connect development tests to production machinery.

Keep transport, connection, pacing and flow logic independent from WPF. Every communication change needs a meaningful regression for its failure mode. Preserve byte order/content, bounded memory, cancellation, no active-transfer replay and honest completion semantics. Never add arbitrary raw-channel heartbeat bytes. Document any new assumptions about hardware.

Report exact control/converter model, firmware, wiring, profile, reproduction and redacted logs. Do not upload proprietary programs, credentials, firmware or copyrighted manuals. Link official documentation instead.

Changes should include relevant test evidence and update the hardware-validation matrix when warranted. Real-machine validation must record a controlled no-cut procedure and results; passing simulation is not a substitute. Security-sensitive reports should omit exploitable production endpoints and secrets. Contributors retain copyright and license contributions under MIT.
