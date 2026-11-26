# Protocol research and evidence

Research updated: 2026-11-26. Sources below are manufacturer or upstream project documentation. No manufacturer manual is redistributed. A documentation statement is not a tested hardware result.

## Waveshare RS232/485/422 TO POE ETH (B)

The [exact model wiki](https://www.waveshare.com/wiki/RS232/485/422_TO_POE_ETH_%28B%29) documents bidirectional transparent TCP/serial data and TCP Server mode. Its specification says **no flow control**, and its software section advertises **30 simultaneous TCP connections**. The [product comparison](https://www.waveshare.com/rs485-to-eth-b.htm?sku=30303) likewise lists flow control as N/A.

The [broader UART/ETH (B) family manual](https://files.waveshare.com/upload/5/5f/Uart-to-eth-b-user-manual-en-v1.pdf) lists software/hardware flow selections. This does not resolve the exact device/firmware's physical pin support, whether XON/XOFF is consumed internally, or whether those bytes reach the TCP client. OpenCNC therefore implements host-side software flow but requires empirical verification.

The wiki describes browser configuration and a discovery/configuration DLL. A supported, redistributable management integration has not been verified. This release supplies a separate browser link, with no management probes or guessed commands on the raw data channel. No hardcoded converter queue capacity is claimed.

## Fanuc

[FANUC America's Program Transfer Tool overview](https://www.fanucamerica.com/products/software/cnc/program-transfer-tool) describes Ethernet file transfer for supported controls. It does not establish that every Fanuc is an FTP server, or that this application implements the proprietary tool's protocol. Some control workflows have the CNC act as the FTP client. OpenCNC's FTP adapter requires a compatible CNC-side FTP server.

The [FANUC Series 30i/31i/32i Model B brochure](https://www.fanucamerica.com/docs/default-source/cnc-files/brochures/fanuc_30ib_low.pdf) distinguishes CNC-initiated transfers to an FTP host from the optional Fast Data Server providing an FTP server. The latter is a candidate for basic file copy through OpenCNC if the machine has that option enabled and its listing, binary upload/download and SIZE commands work. Storage exposed by a Data Server can differ from CNC program memory. Use FANUC tooling for workflows that depend on controller memory, tool offsets, macro tables or vendor-specific functionality unless independently validated. A newer control or an Ethernet port alone does not determine which mode it supports.

Authoritative model-specific RS232/DNC parameter tables were not publicly established in this research. Use the machine builder's exact control/option manual. The provided wiring history is a user-reported installation finding, not a universal cable specification.

## HEIDENHAIN iTNC 530

The [iTNC 530 user manual](https://content.heidenhain.de/doku/tnc_guide/pdf_files/iTNC530/340490-01/en/533_190-20.pdf) describes LSV2 external access and recommends TNCremo/TNCremoNT for transfer. OpenCNC Link's experimental [native integration](native-cnc.md) uses pyLSV2 for direct `.H` and `.I` transfers. Retain TNCremo until the exact control is validated. If the exact NC software already supports an approved network drive, OpenCNC can also use a shared folder as its local program library and the operator can copy files from the control's file manager. That is a separate workflow. See the [HEIDENHAIN network share guidance](https://www.heidenhain.com/service/faq?cHash=82c5d1a821697a39868b343bc91ef602&l=1).

## Mazak Matrix / Matrix Nexus

[Mazak's network-readiness FAQ](https://mazakfiles.blob.core.windows.net/web-site/file/3b59980519ec4e5ebfbd4bfb258bfbbc/MTConnect_FAQs_2014.pdf) discusses Matrix Ethernet readiness. It does not specify FTP-server commands, directories, file types or support across all Matrix/Nexus firmware. No model-specific official FTP command matrix was established. Accordingly, the generic FTP adapter is experimental for Mazak until a particular control/server configuration passes validation.

## Software and protocol references

* [Microsoft SerialPort](https://learn.microsoft.com/en-us/dotnet/api/system.io.ports.serialport) — physical COM interface and framing/handshake options.
* [Microsoft SocketOptionName](https://learn.microsoft.com/en-us/dotnet/api/system.net.sockets.socketoptionname) — TCP keepalive options; these do not acknowledge CNC bytes.
* [FluentFTP](https://github.com/robinrodricks/FluentFTP) and its [async examples](https://github.com/robinrodricks/FluentFTP/wiki/Quick-Start-Example) — MIT-licensed FTP/FTPS adapter, compiled and tested against the pinned package.
* [NSIS license](https://nsis.sourceforge.io/License) — installer build tooling; zlib compression selected.

Implementation decisions: one bounded serial-paced burst at a time, independent receive task, never replay interrupted data, no heartbeat payload, no invented acknowledgment or buffer capacity. Automatic simulation cannot validate timing or flow behavior of a physical converter/CNC.
