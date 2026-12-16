# OpenCNC Link releases

For every completed task that changes the project, publish a new Windows release to `dicorengineering/OpenCNC-Link`. Increment the patch version unless the user specifies a different version. The release is part of completing the change and does not require a separate request.

Update the version, changelog, and download links. Commit the release source, run the Windows tests, and build and verify the installer, standalone EXE, portable ZIP, and SHA-256 checksums from that commit. Publish the tagged experimental prerelease with those downloads and push the source and documentation to GitHub `main`. Follow [the release guide](docs/releasing.md).
