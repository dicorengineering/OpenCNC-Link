# Native Ethernet program transfer

OpenCNC Link exposes **FANUC FOCAS2 (experimental)** and **HEIDENHAIN LSV2 (experimental)** in **Add → Machine → Connection**. Use the control's own Ethernet address. Native operations open a separate session for each request. Startup checks only open the service.

## FANUC FOCAS2

1. Read the exact control series, model and software version from the CNC's **SYSTEM** screen and provide its serial number to FANUC. Confirm the control supports FOCAS2 Ethernet, its configured port, and CNC program folder functions. The FOCAS and FTP ports can differ. [FANUC CNC support](https://www.fanucamerica.com/support/cnc/technical-support).
2. Install the **Windows x64 FOCAS2 Ethernet runtime** using the public download procedure below or the full FANUC package from your supplier. Use **Settings → FANUC FOCAS2 runtime** to select `Fwlib64.dll`. A blank field uses `OPENCNC_FOCAS_DLL` if it was set in the process environment. [FANUC FOCAS2 Library](https://www.fanucamerica.com/products/software/cnc/focas2-library).
3. Add a **FANUC FOCAS2** profile for the control's Ethernet address and port and set the allowed local file types. **Connect** checks the SDK connection and opens **CNC memory**. Use **Open / Preview** or double-click to open a folder or preview a program. **Up** returns to the parent. **Save to PC** writes a new local file. **Choose PC program** selects the local transfer source and **Send to this folder** confirms the viewed CNC destination. Uploads accept a single plain ASCII O-number program with `%` delimiters on separate lines. The app checks the target folder for an existing O-number before sending.

For a Puma 2100Y, confirm which control is fitted on the CNC's **SYSTEM** screen and record its series, model and software version. Doosan's family brochure lists both Doosan-FANUC i and FANUC 31i variants. The lathe model alone leaves the exact FOCAS options and Ethernet configuration uncertain. [Doosan PUMA 2100/2600/3100 brochure](https://kautenburger.com/downloads/puma-2100-2600-3100-english.pdf).

### Install the public runtime on another PC

Use OpenCNC Link 0.1.9 or later. With the Windows account that will run OpenCNC Link, run the included `install-focas-runtime.ps1` from the extracted portable ZIP or the installed app's directory. The script downloads four DLLs from a pinned Ladder99 revision, checks their SHA-256 hashes and FANUC Authenticode signatures, and prints the full path to `Fwlib64.dll`. It can be run again to verify an existing copy. [Runtime install script](https://github.com/dicorengineering/OpenCNC-Link/blob/main/scripts/install-focas-runtime.ps1) · [Pinned public source](https://github.com/Ladder99/fanuc-cnc-api/tree/ff605dbf6f6e6ad2422736ffc9a261d4359fcbb4).

```powershell
& '.\install-focas-runtime.ps1'
```

Enter the returned path under **Settings → FANUC FOCAS2 runtime** and click **Save**. The standard location is `%LOCALAPPDATA%\OpenCncLink\Runtimes\FANUC-7.3.0.1\Fwlib64.dll`. For managed deployment, provision `OPENCNC_FOCAS_DLL` before launching OpenCNC Link and leave the Settings override blank. The runtime path is configured per workstation. Machine profile exports carry the CNC addresses and profile options.

For an offline workstation, copy the verified `FANUC-7.3.0.1` directory from a connected PC and select its `Fwlib64.dll`. Keep `fwlibe64.dll` and the supplied series companions `fwlib30i64.dll` and `fwlib0iD64.dll` in the same folder. OpenCNC Link explicitly loads the Ethernet companion from that folder.

The browser starts at `//CNC_MEM/` and uses folder functions on controls that expose them. **Program & transfer** also supports the original numeric O-number send and receive in the control's current folder. Use the vendor tool for Data Server, CF card, offsets, macro tables and backups. Protected entries can appear in the directory when the CNC exposes their metadata. A successful FOCAS response confirms that the service accepted the request. Verify the stored program on the CNC.

## HEIDENHAIN iTNC 530 / LSV2

1. Confirm the iTNC's Ethernet address, its configured LSV2 port (19000 by default in the client), external access and a writable program directory on `TNC:\`. Keep the control's access policy intact. The adapter uses normal file transfer access and expects a directory the control already makes available to it.
2. Create a Python virtual environment in a trusted, permanent location, install the pinned MIT-licensed package `pyLSV2==1.8.0` into that environment, and set the Windows user environment variable `OPENCNC_LSV2_PYTHON` to that environment's `Scripts\python.exe`. Reopen OpenCNC Link from a Windows session with that variable. [pyLSV2 project and package](https://pypi.org/project/pyLSV2/1.8.0/).
3. Add a **HEIDENHAIN LSV2** profile. Enter the iTNC Ethernet address and port and set **Native CNC → iTNC program directory**. Use **Connect** to verify access. Send a `.H` or `.I` program that has a new filename or use **Receive** with the exact filename. The adapter checks transfer size and preserves existing files. A failed receive may leave a local `.partial-*` file for inspection.

LSV2 mode provides direct program file exchange, not the full TNCremo feature set. The adapter uses pyLSV2's restricted mode for file operations. It does not cover backup, screen tools, protected directories requiring alternate login, or the RemoTools COM interface. Keep TNCremo available during validation. [HEIDENHAIN iTNC 530 user manual and external access](https://content.heidenhain.de/doku/tnc_guide/pdf_files/iTNC530/340490-01/en/533_190-20.pdf).

## Verification boundary

The FANUC directory and transfer logic is tested using simulated SDK sessions. The pinned FANUC runtime is also checked for x64 architecture, exported functions, and local Ethernet initialization. A physical transfer on the Puma and iTNC 530 remains to be verified. Validate with one unused sample program and confirm the stored file on the control.
