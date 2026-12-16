# Installation

Use 64-bit Windows supported by .NET 10. The self-contained build includes the runtime; the SDK is required only for development.

**Installer:** run `OpenCncLink-0.1.44-Setup.exe`. It installs per user, creates Start Menu entries and an uninstall entry under the current user's registry. Close the app, its Notepad++ windows, simulator, and any running broker before upgrading. Verify the SHA-256 digest before running the unsigned installer. The installed shortcut registers the OpenCNC Link app identity and icon assets for Start and Search. Extracting the portable ZIP alone does not create a Start menu entry.

The installer and portable ZIP include Notepad++ and the HEIDENHAIN LSV2 runtime. Leave **FANUC FOCAS2 support** selected in Setup for FANUC machines. Setup verifies an existing runtime or downloads the signed FANUC DLLs, and OpenCNC Link finds them automatically. The first download needs internet access. See the [native CNC guide](native-cnc.md) for portable and offline installation.

The installer selects **Launch OpenCNC Link when I sign in** by default on the first installation with this option. Change it in **Settings → Windows startup** from either the installed or portable app. Each Windows account manages its own startup setting. Windows **Startup apps** can also disable it. If you move a portable copy, save the setting again from its new location.

By default the app connects to saved machines when it opens, including after sign-in. **Settings** controls this for the whole PC profile library and **Connect when OpenCNC Link opens** controls it for each machine. Startup checks reachability for shared broker profiles. **Send program** requests a broker lease when needed and releases a lease acquired just for that transfer. Startup sends no programs and leaves the legacy COM bridge stopped.

**Standalone EXE:** run `OpenCncLink-0.1.44-Portable.exe` directly. It unpacks its bundled files automatically into a versioned folder under `%LOCALAPPDATA%\OpenCncLink\Portable` on first launch and reuses them on subsequent launches. It uses the same profiles and settings as the installed app. FANUC profiles use the runtime already available to the current Windows account. [Windows downloads](https://github.com/dicorengineering/OpenCNC-Link/releases/tag/v0.1.44).

**Portable ZIP:** extract the ZIP into a user-writable directory and run `OpenCnc.Desktop.exe`. Keep the bundled DLLs and directories together. Both portable options store settings in `%LOCALAPPDATA%\OpenCncLink` by default. Set `OPENCNC_DATA_DIR` to a separate writable directory for an isolated installation or test environment.

The simulator and broker now sit alongside `OpenCnc.Desktop.exe` and share its bundled runtime. Update scripts that point to the previous `Simulator` or `Broker` subdirectories. When updating a portable copy, extract into a fresh folder to reclaim the space used by the older bundles.

Data includes `opencnc.db`, protected `credentials/`, rotating `logs/`, and transient `snapshots/`. Back up the database with the app closed. To set up another PC, [export all settings and choose what to import](user-manual.md#move-settings-between-pcs). Reenter passwords on the new PC. Windows DPAPI protects them under the original user account.

Set `OPENCNC_LOG_LEVEL` before starting the app to `Debug`, `Information` (default), `Warning`, or `Error`. Debug adds per-machine TX/RX byte-count events to the rotating log; raw program payloads and FTP credentials are excluded. The optional on-screen payload monitor is separate.

Uninstall preserves the profile database and user programs. Remove those yourself only if desired. Serial adapters may require their manufacturer's driver; normal OpenCNC operation does not require administrative privileges.
