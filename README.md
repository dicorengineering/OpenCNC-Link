# OpenCNC Link

An open-source Windows desktop application for native TCP-to-RS232, physical serial, program transfer, experimental DNC, and FTP/FTPS. No virtual COM driver, Vircom, or SerialLoom is needed for the direct TCP workflow.

**Version 0.1.44 — experimental. Tested with simulators. Physical CNC controls and converter firmware still require validation.**

> **AI-GENERATED SOFTWARE — NOT INDEPENDENTLY AUDITED**
>
> This application was developed with substantial assistance from artificial intelligence. Its source code has not been independently audited or certified for industrial use. CNC communication errors, interrupted program transfers, unexpected machine behaviour, and software defects could result in damaged equipment, ruined workpieces, or personal injury.
>
> This software is provided AS IS, without warranty. Users are responsible for independently validating communication settings, verifying transferred programs, and testing all functions in a safe environment before use on production machinery. This project is not affiliated with or endorsed by Fanuc, Mazak, Waveshare, or other equipment manufacturers.

## Windows downloads

* [Standalone Windows x64 (.exe)](https://github.com/dicorengineering/OpenCNC-Link/releases/download/v0.1.44/OpenCncLink-0.1.44-Portable.exe)
* [Windows installer (.exe)](https://github.com/dicorengineering/OpenCNC-Link/releases/download/v0.1.44/OpenCncLink-0.1.44-Setup.exe)
* [Portable Windows x64 (.zip)](https://github.com/dicorengineering/OpenCNC-Link/releases/download/v0.1.44/OpenCncLink-0.1.44-win-x64.zip)
* [Release notes and SHA-256 checksums](https://github.com/dicorengineering/OpenCNC-Link/releases/tag/v0.1.44)

Open the standalone EXE directly. It caches its bundled files on first launch. For a portable folder, extract the entire ZIP and run `OpenCnc.Desktop.exe`. The ZIP also includes `OpenCnc.Broker.exe` and `OpenCnc.Simulator.exe` with their shared runtime files.

## What works

* Native asynchronous TCP client with socket keepalive and idle reconnection; no arbitrary data-channel heartbeats.
* Shared TCP/COM streaming engine with a bounded burst, serial-framing pacing, XON/XOFF, initial-XON waiting, manual pause, cancellation and explicit interruption acknowledgment.
* Physical COM adapter with host XON/XOFF, RTS/CTS, and experimental software-observed DSR gating.
* Searchable machine profiles, light and dark themes, a highlighted quick editor, and bundled Notepad++ in embedded and pop-out layouts. Includes local and SMB program browsing, diagnostics and transfer history.
* FTP/explicit FTPS listing, upload, download, rename and confirmed delete; active/passive modes, connection retries and remote SIZE verification. No failed upload replay.
* [Export all settings and selectively import them](docs/user-manual.md#move-settings-between-pcs) with **Advanced → Config**. Includes machine profiles, folder defaults, workspace preferences and both editor palettes. Windows DPAPI passwords stay local.
* Bounded diagnostic monitoring, rotating structured logs and local crash records.
* Finite-buffer CNC/converter simulator and optional TCP broker that grants one workstation at a time access to each converter.
* Self-contained Windows x64 portable package and per-user NSIS installer. Normal use does not require administrator privileges.
* Optional Windows sign-in launch and a [legacy COM bridge](docs/legacy-com.md) for software that requires a local serial port. The bridge uses an existing Windows virtual COM pair. Native TCP stays available without a driver.
* Basic and Advanced views, saved per workstation. Machines connect in the background when the app opens by default, with global and per-machine options to skip startup connections.
* Mazatrol Matrix Nexus [HD I/O folder transfers](docs/mazak-matrix.md) through a configured Windows folder or network share.
* Experimental native Ethernet program copies using [FANUC FOCAS2 and HEIDENHAIN LSV2](docs/native-cnc.md). Setup includes the HEIDENHAIN runtime and can automatically install the signed FANUC runtime.

## Start without a CNC

1. Extract the portable ZIP or install the per-user setup package.
2. Run `OpenCnc.Simulator.exe` beside `OpenCnc.Desktop.exe`. It listens only on `127.0.0.1:4196` by default.
3. Open `OpenCnc.Desktop.exe`, choose **Add simulator profile**, then **Connect**.
4. Browse to `examples/O1001.nc` and choose **Send program**. This file is a communication sample, not a machining program; review all files before use on a control.
5. Observe **local transmission complete**, then **estimated serial drain complete**. Neither is CNC-confirmed receipt.

The simulator supports `P` for an execution pause, `D` for a client disconnect and `Q` to quit. Its capture is bounded to 1 MiB; counters continue for larger streams. Automated tests compare bytes exactly for bounded fixtures.

Each shop PC can connect to any reachable converter using the same exported machine profiles. Direct profiles use each Waveshare's own IP and TCP server port. Shared broker profiles use one broker address and a different listening port per converter, with a clear occupied status if another workstation is connected. [Set up multiple workstations](docs/ownership.md).

## Build and test

Use Windows, the .NET 10 SDK, and Visual Studio with .NET 10/WPF support, or the CLI. Open `OpenCncLink.sln`.

```powershell
python -m pip install pyftpdlib==2.1.0
./scripts/build.ps1
./scripts/package.ps1 -NsisCompiler 'C:/Program Files (x86)/NSIS/makensis.exe'
```

The repository pins NuGet packages with lock files. The build script uses a workspace-local SDK if one exists under `.tools/dotnet`; otherwise it uses `dotnet` on PATH. SDKs and downloaded build tools are not part of the repository. [Build/release guide](docs/releasing.md).

## Important limits

Pacing is conservative scheduling, not deterministic timing and not physical-delivery acknowledgment. Network stalls can accumulate data outside application queues. Unknown converter buffering, firmware packetization and XON/XOFF forwarding must be measured on hardware. **DNC stays disabled for hardware profiles until commissioning is recorded.**

The exact Waveshare model's specification lists no flow control while broader family documentation lists flow-control choices. Do not infer confirmed XON/XOFF behavior from a configuration dropdown. The converter is also documented to support multiple TCP clients; use the broker plus network access controls for shared ownership. [Research and evidence](docs/protocol-research.md).

**Device web settings** opens the Waveshare management UI. Device discovery and native converter configuration are outside this release. FTP compatibility depends on whether the FANUC or Matrix/Nexus exposes a compatible CNC-side server. Native FOCAS and LSV2 support covers a limited set of program file operations and requires separate hardware validation. Mazatrol/CMT conversion and CNC execution control remain outside scope.

## Documentation

* [Installation](docs/installation.md) · [User manual](docs/user-manual.md) · [Legacy COM bridge](docs/legacy-com.md)
* [Waveshare setup](docs/waveshare.md) · [Fanuc wiring and framing](docs/fanuc.md) · [Mazak FTP](docs/mazak-ftp.md)
* [Controlled DNC commissioning](docs/dnc-safety.md) · [Hardware verification matrix](docs/hardware-validation.md)
* [Architecture](docs/architecture.md) · [Testing and acceptance criteria](docs/testing.md) · [Phase status](docs/development-status.md)
* [Shared ownership](docs/ownership.md) · [Release engineering](docs/releasing.md)
* [Contributing](CONTRIBUTING.md) · [Changelog](CHANGELOG.md) · [Dependency licenses](THIRD-PARTY-NOTICES.md)

Project code is [MIT licensed](LICENSE). Dependency notices accompany redistributable artifacts. No proprietary firmware or manufacturer manuals are included.
