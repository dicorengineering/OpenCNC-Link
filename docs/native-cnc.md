# Native Ethernet program transfer

OpenCNC Link 0.1.4 exposes **FANUC FOCAS2 (experimental)** and **HEIDENHAIN LSV2 (experimental)** in **Add → Machine → Connection**. Both choices are visible before their runtimes are installed. Use the control's own Ethernet address. Both profiles offer **Connect** to verify the native service, **Send program** for upload, and **Receive** for download. The app opens a separate session for each operation. Startup checks only open the service. Transfers start manually.

## FANUC FOCAS2

1. Confirm your exact FANUC control and configuration support FOCAS2 Ethernet and the numeric program-memory functions `cnc_dwnstart3` / `cnc_download3` and `cnc_upstart3` / `cnc_upload3`. Confirm the FOCAS port with the machine builder or control configuration. The FANUC Ethernet port used for FTP can be different.
2. Obtain the Windows x64 FOCAS2 runtime from FANUC or your authorized supplier and install its dependencies according to the vendor instructions. Set the Windows user environment variable `OPENCNC_FOCAS_DLL` to the full path of the vendor's `Fwlib64.dll`, then reopen OpenCNC Link from a Windows session with that variable. The vendor runtime is distributed separately. [FANUC FOCAS2 Library](https://www.fanucamerica.com/products/software/cnc/focas2-library).
3. Add a machine with connection type **FANUC FOCAS2** and its real Ethernet address and port. **Connect** checks the SDK connection. To upload, choose a single plain ASCII O-number program with `%` delimiters on separate lines and verify the number is unused on the control. To download, enter its O-number and choose a new local destination. OpenCNC checks the returned O-number before promoting the saved file.

For a Puma 2100Y, confirm which control is fitted on the CNC's **SYSTEM** screen and record its series, model and software version. Doosan's family brochure lists both Doosan-FANUC i and FANUC 31i variants. The lathe model alone leaves the exact FOCAS options and Ethernet configuration uncertain. [Doosan PUMA 2100/2600/3100 brochure](https://kautenburger.com/downloads/puma-2100-2600-3100-english.pdf).

This covers program memory by O-number. Use FANUC's tool for CF card and Data Server browsing, named program folders, offsets, macro tables and backups until those workflows have been independently validated. A successful FOCAS response confirms that the service accepted the request. Verify the stored program on the CNC. Once a transfer has started, loss of the connection requires operator inspection before a new attempt.

## HEIDENHAIN iTNC 530 / LSV2

1. Confirm the iTNC's Ethernet address, its configured LSV2 port (19000 by default in the client), external access and a writable program directory on `TNC:\`. Keep the control's access policy intact. The adapter uses normal file transfer access and expects a directory the control already makes available to it.
2. Create a Python virtual environment in a trusted, permanent location, install the pinned MIT-licensed package `pyLSV2==1.8.0` into that environment, and set the Windows user environment variable `OPENCNC_LSV2_PYTHON` to that environment's `Scripts\python.exe`. Reopen OpenCNC Link from a Windows session with that variable. [pyLSV2 project and package](https://pypi.org/project/pyLSV2/1.8.0/).
3. Add a **HEIDENHAIN LSV2** profile. Enter the iTNC Ethernet address and port and set **Native CNC → iTNC program directory**. Use **Connect** to verify access. Send a `.H` or `.I` program that has a new filename or use **Receive** with the exact filename. The adapter checks transfer size and preserves existing files. A failed receive may leave a local `.partial-*` file for inspection.

LSV2 mode provides direct program file exchange, not the full TNCremo feature set. The adapter uses pyLSV2's restricted mode for file operations. It does not cover backup, screen tools, protected directories requiring alternate login, or the RemoTools COM interface. Keep TNCremo available during validation. [HEIDENHAIN iTNC 530 user manual and external access](https://content.heidenhain.de/doku/tnc_guide/pdf_files/iTNC530/340490-01/en/533_190-20.pdf).

## Verification boundary

The FANUC transfer logic has automated tests using a simulated SDK session. The pinned LSV2 library is installed and its API is checked during development. Neither the actual FANUC SDK nor an iTNC 530 has completed a physical program transfer in this workspace. Validate with one unused sample program, confirm the control's stored file, and keep the vendor tools available until the exact control and software version are verified.
