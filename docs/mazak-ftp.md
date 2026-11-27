# Mazak / Matrix / Nexus FTP guide

For a Matrix Nexus using a Windows network folder with **DATA I/O**, see the [HD I/O setup guide for OpenCNC Link 0.1.15](mazak-matrix.md).

The generic FTP adapter is implemented and tested against a local FTP server. **No Mazak control/firmware has been hardware-validated.** Ethernet/network readiness does not establish FTP-server availability or Mazatrol file-format compatibility.

Obtain the exact machine/control manual and confirm the machine exposes an FTP server the PC may connect to. If the CNC is only an FTP client, this workflow is not sufficient. Determine whether options/licensing or approved server software are required from the machine supplier; OpenCNC does not install software on the control.

Create an FTP profile, set host and port (often 21), credentials and the actual remote program directory. Choose active/passive mode for that network. Use explicit FTPS only if supported; certificate validation remains enabled. Plain FTP sends credentials and data without encryption, so use the shop's appropriate isolated network.

Configure remote filename encoding and allowed filename expression for the control. Test listing first. Then upload a reviewed test program under a new name, verify file size and compare a download byte-for-byte. Confirm the program appears correctly in the control's own program manager before treating file copying as successful CNC integration.

Different Matrix/Nexus revisions may use different folders, file types and protocols. OpenCNC does not convert proprietary Mazatrol formats, implement CMT, or treat FTP upload as drip-feeding. SIZE-unsupported servers report upload acceptance with verification unavailable; the app does not silently label that verified.
