# Native Ethernet program transfer

OpenCNC Link exposes **FANUC FOCAS2 (experimental)** and **HEIDENHAIN LSV2 (experimental)** in **Add → Machine → Connection**. Use the control's own Ethernet address. Native operations open a separate session for each request. Startup checks only open the service.

## FANUC FOCAS2

1. Read the exact control series, model and software version from the CNC's **SYSTEM** screen and provide its serial number to FANUC. Confirm the control supports FOCAS2 Ethernet, its configured port, and CNC program folder functions. The FOCAS and FTP ports can differ. [FANUC CNC support](https://www.fanucamerica.com/support/cnc/technical-support).
2. Leave **FANUC FOCAS2 support** selected in OpenCNC Link Setup. Setup downloads and verifies the Windows x64 FOCAS2 files when needed. OpenCNC Link automatically finds the installed runtime. [FANUC FOCAS2 Library](https://www.fanucamerica.com/products/software/cnc/focas2-library).
3. Add a **FANUC FOCAS2** profile for the control's Ethernet address and port and set the allowed local file types. **Connect** checks the SDK connection and opens **Program & transfer**. The **CNC files** pane shows program memory. Use **Open / Preview** or double-click to open a folder or preview a program. **Up** returns to the parent. **Save to PC** writes a new local file. To remember a destination, browse into it and choose **Make default**. Choose a local program, click **Send program**, then confirm the CNC destination. Uploads accept a single plain ASCII program with an O-number or a `<program name>` header and a final `%`. Choose an explicit CNC destination for a named program. OpenCNC Link frames the FOCAS request and checks the folder for the same program identity before sending. **History** shows the stage and FANUC status when a transfer fails.

For a Puma 2100Y, confirm which control is fitted on the CNC's **SYSTEM** screen and record its series, model and software version. Doosan's family brochure lists both Doosan-FANUC i and FANUC 31i variants. The lathe model alone leaves the exact FOCAS options and Ethernet configuration uncertain. [Doosan PUMA 2100/2600/3100 brochure](https://kautenburger.com/downloads/puma-2100-2600-3100-english.pdf).

### Install the public runtime on another PC

Setup uses a pinned Ladder99 revision and verifies each of the four DLLs against its SHA-256 hash and FANUC Authenticode signature. For the portable ZIP, run the included script once under the Windows account that runs OpenCNC Link. [Runtime install script](https://github.com/dicorengineering/OpenCNC-Link/blob/main/scripts/install-focas-runtime.ps1) · [Pinned public source](https://github.com/Ladder99/fanuc-cnc-api/tree/ff605dbf6f6e6ad2422736ffc9a261d4359fcbb4).

```powershell
& '.\install-focas-runtime.ps1'
```

The installer and script use `%LOCALAPPDATA%\OpenCncLink\Runtimes\FANUC-7.3.0.1\Fwlib64.dll`. The app also checks an installed `Runtimes\FANUC` folder beside the executable. Use **Settings → Custom FANUC runtime** or the `OPENCNC_FOCAS_DLL` environment variable to select a different vendor package. Machine profile exports carry CNC addresses and connection options.

For an offline workstation, use a licensed offline installer or copy the verified `FANUC-7.3.0.1` directory to the same location under that account’s `%LOCALAPPDATA%`. Keep `fwlibe64.dll` and the supplied series companions `fwlib30i64.dll` and `fwlib0iD64.dll` in the same folder.

The browser starts at `//CNC_MEM/` and uses folder functions on controls that expose them. **Save to PC** supports named program files with no O-number and keeps the bytes returned by the control. Downloads from O-number entries also check the returned number. A failed download may leave a local `.partial-*` file for inspection. **Program & transfer** also supports the original numeric O-number send and receive in the control's current folder. Use the vendor tool for Data Server, CF card, offsets, macro tables and backups. Protected entries can appear in the directory when the CNC exposes their metadata. A successful FOCAS response confirms that the service accepted the request. Verify the stored program on the CNC.

Open a user program path such as `//CNC_MEM/USER/PATH1/` and choose **New folder…** in **CNC files** or in the send dialog. Select a program or an empty user folder in **CNC files**, choose **Delete…**, check the machine and full path, and type `DELETE`. The app checks the selected entry again before requesting deletion. The CNC enforces its permissions. [FOCAS folder creation](https://www.inventcom.net/fanuc-focas-library/program/cnc_pdf_add) · [FOCAS deletion](https://www.inventcom.net/fanuc-focas-library/program/cnc_pdf_del)

### One installer for a licensed internal deployment

The public installer provisions FANUC from the verified download at install time. To embed the proprietary DLLs for an offline install, use a FANUC package whose terms permit your deployment. Put `Fwlib64.dll`, `fwlibe64.dll`, the required control-series companion DLLs, and any required vendor notices in one folder. Build from the OpenCNC Link source:

```powershell
./scripts/package.ps1 -FocasRuntimeDirectory 'C:/Path/To/PreparedFanucRuntime'
```

The build copies those files into the installer and writes its artifacts under `artifacts/private-focas/`. Workstations find the bundled copy automatically.

## HEIDENHAIN iTNC 530 / LSV2

1. Confirm the iTNC's Ethernet address, its configured LSV2 port (19000 by default in the client), external access and a writable program directory on `TNC:\`. Keep the control's access policy intact. The adapter uses normal file transfer access and expects a directory the control already makes available to it.
2. Install OpenCNC Link 0.1.10 or later, or extract the complete portable ZIP. Both include a private copy of Python and pyLSV2. Builds run directly from source can use `OPENCNC_LSV2_PYTHON` pointing to a Python environment with `pyLSV2==1.8.0`. [pyLSV2 project and package](https://pypi.org/project/pyLSV2/1.8.0/).
3. Add a **HEIDENHAIN LSV2** profile. Enter the iTNC Ethernet address and port and set **Native CNC → iTNC program directory** as the starting location. Keep `TNC:\` to start at the root. **Connect** opens **Program & transfer** with the folders and files exposed by the control. Double-click a folder to open it and use **Up** to return to its parent. Select a `.H` or `.I` file to preview or save it to your PC.
4. **Save to PC** and **Open / Preview** request the control's readable text export. The exported file can differ in size from the control's stored binary. A failed receive may leave a local `.partial-*` file for inspection.
5. To send from your PC, include the required `.H` or `.I` extensions in the machine profile. Click **Send program**, choose the destination folder, and confirm **Send to this folder**. The adapter checks transfer size and preserves existing files.

The iTNC browser includes **New folder…**, **Make default**, and **Delete…**. Use **New folder…** in the send dialog to create and open a destination before sending. Type `DELETE` to remove a selected program or empty folder. The adapter uses the control's regular file-transfer login for these operations. If you delete a saved destination, OpenCNC Link points the setting to its parent. For editing an existing CNC program, save the readable `.H` or `.I` copy to the PC and choose **Edit program** to open it in Notepad++. [pyLSV2 file operations](https://github.com/drunsinn/pyLSV2/blob/master/pyLSV2/client.py)

LSV2 mode provides direct program file exchange, not the full TNCremo feature set. The adapter uses pyLSV2's restricted mode for file operations. It does not cover backup, screen tools, protected directories requiring alternate login, or the RemoTools COM interface. Keep TNCremo available during validation. [HEIDENHAIN iTNC 530 user manual and external access](https://content.heidenhain.de/doku/tnc_guide/pdf_files/iTNC530/340490-01/en/533_190-20.pdf).

## Verification boundary

The FANUC directory and transfer logic is tested using simulated SDK sessions. The pinned FANUC runtime is also checked for x64 architecture, exported functions, and local Ethernet initialization. A physical transfer on the Puma and iTNC 530 remains to be verified. Validate with one unused sample program and confirm the stored file on the control.
