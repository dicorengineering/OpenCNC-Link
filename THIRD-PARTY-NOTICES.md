# Third-party dependency notices

Generated from restored runtime projects. Project code is MIT; dependencies retain their own notices. Test-only and build tools are listed below. No proprietary CNC library or manual is bundled.

| Package | Version | Declared license | Source |
|---|---|---|---|
| CommunityToolkit.Mvvm | 8.4.2 | MIT | [Upstream](https://github.com/CommunityToolkit/dotnet) |
| FluentFTP | 55.1.0 | MIT | [Upstream](https://github.com/robinrodricks/FluentFTP) |
| Microsoft.Data.Sqlite.Core | 10.0.15 | MIT | [Upstream](https://docs.microsoft.com/dotnet/standard/data/sqlite/) |
| Microsoft.Data.Sqlite | 10.0.15 | MIT | [Upstream](https://docs.microsoft.com/dotnet/standard/data/sqlite/) |
| runtime.android-arm.runtime.native.System.IO.Ports | 10.0.15 | MIT | [Upstream](https://dot.net/) |
| runtime.android-arm64.runtime.native.System.IO.Ports | 10.0.15 | MIT | [Upstream](https://dot.net/) |
| runtime.android-x64.runtime.native.System.IO.Ports | 10.0.15 | MIT | [Upstream](https://dot.net/) |
| runtime.android-x86.runtime.native.System.IO.Ports | 10.0.15 | MIT | [Upstream](https://dot.net/) |
| runtime.linux-arm.runtime.native.System.IO.Ports | 10.0.15 | MIT | [Upstream](https://dot.net/) |
| runtime.linux-arm64.runtime.native.System.IO.Ports | 10.0.15 | MIT | [Upstream](https://dot.net/) |
| runtime.linux-bionic-arm64.runtime.native.System.IO.Ports | 10.0.15 | MIT | [Upstream](https://dot.net/) |
| runtime.linux-bionic-x64.runtime.native.System.IO.Ports | 10.0.15 | MIT | [Upstream](https://dot.net/) |
| runtime.linux-musl-arm.runtime.native.System.IO.Ports | 10.0.15 | MIT | [Upstream](https://dot.net/) |
| runtime.linux-musl-arm64.runtime.native.System.IO.Ports | 10.0.15 | MIT | [Upstream](https://dot.net/) |
| runtime.linux-musl-x64.runtime.native.System.IO.Ports | 10.0.15 | MIT | [Upstream](https://dot.net/) |
| runtime.linux-x64.runtime.native.System.IO.Ports | 10.0.15 | MIT | [Upstream](https://dot.net/) |
| runtime.maccatalyst-arm64.runtime.native.System.IO.Ports | 10.0.15 | MIT | [Upstream](https://dot.net/) |
| runtime.maccatalyst-x64.runtime.native.System.IO.Ports | 10.0.15 | MIT | [Upstream](https://dot.net/) |
| runtime.native.System.IO.Ports | 10.0.15 | MIT | [Upstream](https://dot.net/) |
| runtime.osx-arm64.runtime.native.System.IO.Ports | 10.0.15 | MIT | [Upstream](https://dot.net/) |
| runtime.osx-x64.runtime.native.System.IO.Ports | 10.0.15 | MIT | [Upstream](https://dot.net/) |
| Serilog.Sinks.File | 7.0.0 | Apache-2.0 | [Upstream](https://github.com/serilog/serilog-sinks-file) |
| Serilog | 4.4.0 | Apache-2.0 | [Upstream](https://serilog.net/) |
| SQLite | 3.53.4 | LICENSE.txt | [Upstream](https://sqlite.org/) |
| SQLitePCLRaw.bundle_e_sqlite3 | 3.0.5 | Apache-2.0 | [Upstream](https://www.nuget.org/packages/SQLitePCLRaw.bundle_e_sqlite3) |
| SQLitePCLRaw.config.e_sqlite3 | 3.0.5 | Apache-2.0 | [Upstream](https://www.nuget.org/packages/SQLitePCLRaw.config.e_sqlite3) |
| SQLitePCLRaw.core | 3.0.5 | Apache-2.0 | [Upstream](https://www.nuget.org/packages/SQLitePCLRaw.core) |
| SQLitePCLRaw.provider.e_sqlite3 | 3.0.5 | Apache-2.0 | [Upstream](https://www.nuget.org/packages/SQLitePCLRaw.provider.e_sqlite3) |
| System.IO.Ports | 10.0.15 | MIT | [Upstream](https://dot.net/) |
| System.Security.Cryptography.ProtectedData | 10.0.15 | MIT | [Upstream](https://dot.net/) |

## Runtime and build tools

* .NET 10 and WPF: MIT; self-contained distributions retain Microsoft third-party notices and runtime license files.
* FluentFTP, CommunityToolkit.Mvvm, Serilog and Microsoft libraries: see package metadata and the copied upstream notices in `licenses/`.
* SQLitePCLRaw / SourceGear SQLite native binaries: inspect the exact package notices above; SQLite itself is public domain. This release does not use SQLite encryption or proprietary extensions.
* xUnit 2.9.3 and test adapter: Apache-2.0; Microsoft.NET.Test.Sdk: MIT (test-only).
* pyftpdlib 2.1.0: MIT (test-only, not shipped).
* NSIS 3.13 compiler distributed by NSIS-Tool 3.13.0: zlib/libpng, with component licenses in its COPYING file. Installer uses zlib compression. NSIS is a build tool; its installer stub retains the upstream license in `licenses/NSIS`.

Review the inventory when upgrading dependencies. No claim of an independent legal audit is made.

Optional native connections use separately installed components. FANUC FOCAS2 is proprietary vendor software and is not distributed here. HEIDENHAIN LSV2 uses pyLSV2 1.8.0 (MIT) in a separately installed Python environment. See the native CNC setup guide.
