# Release engineering

Versions follow semantic versioning. 0.1.x is experimental and may evolve interfaces. Do not describe simulation-tested builds as certified, audited or production-safe.

1. Build/test with `scripts/build.ps1` on Windows and .NET 10. Install `pyftpdlib==2.1.0` for mandatory local FTP tests.
2. Review dependency lock files, run `dotnet list OpenCncLink.sln package --vulnerable --include-transitive`, regenerate `THIRD-PARTY-NOTICES.md` with `python scripts/license_inventory.py`, and retain upstream license/notice files. The generator assumes the script-managed `.tools/nuget` package cache.
3. Install NSIS 3.11 or later from upstream, or use the pinned NSIS-Tool 3.13.0 NuGet compiler package (an independent packaging of upstream binaries). Its license is copied into `licenses/NSIS/COPYING`. The project uses zlib compression, not LZMA.
4. Run `scripts/package.ps1 -NsisCompiler <path/to/makensis.exe>`. It builds/tests, publishes self-contained x64 app/simulator/broker, includes docs and licenses, creates a portable ZIP and per-user installer, and writes SHA256SUMS. `-SkipTests` is intended only after the same source has already passed tests.
5. Verify the ZIP on a fresh Windows VM with no .NET installation. Test normal-user installer, launch, upgrade with old app closed, uninstall, and preservation of user programs/profiles. Installer uninstall uses an exact generated payload file list and nonrecursive directory removals; unrelated files are retained.
6. Sign binaries/installer if a signing identity is available, then recompute digests. No signing certificate is included in this repository. Release builds here are unsigned.
7. Attach ZIP, Setup.exe and SHA256SUMS to a reviewed GitHub release. Include the full AI disclaimer from README/CHANGELOG, test results, hardware verification matrix, known limitations and exact validated control/firmware combinations (currently none).

The GitHub Actions workflow builds/tests/packages and uploads artifacts; it does not automatically publish or claim a production-ready release. Public repository creation/publication must be performed separately. Normal app/install operation is per-user and requires no administrator rights. Broker service installation/firewall changes are deliberately not automatic.
