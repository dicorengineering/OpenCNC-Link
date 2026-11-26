# Waveshare setup

Applicable target: RS232/485/422 TO POE ETH (B), exact firmware unverified. See [manufacturer evidence](protocol-research.md).

1. Obtain the device IP from your network administrator or the manufacturer's supported utility. Discovery is not implemented in OpenCNC.
2. Open the device's web configuration. Set **TCP Server**, transparent/no conversion mode. Disable application payload heartbeats, registration/MAC messages and any protocol conversion that can inject or alter CNC bytes.
3. Set the device IP/port deliberately; `172.16.0.200:4196` is an example, not an asserted factory default. Avoid DHCP changes unless name/address management is reliable.
4. Match physical baud/data/parity/stop settings to the CNC and record them in OpenCNC. Example only: 4800, 7, Even, 1.
5. Inspect the cable, signal ground and control-specific handshaking. Do not assume the DB9 exposes usable RTS/CTS merely because a family manual lists it.
6. Test TCP reachability without sending data. For initial flow validation, disconnect the CNC deliberately and use a suitable serial test instrument/fixture. Measure whether 0x11 and 0x13 reach TCP, whether device settings consume them, and the quantity of bytes still emitted after XOFF.
7. Start with small conservative bursts (8 bytes), an estimated outstanding allowance of 16, and rate fraction 0.8. These are application tuning defaults, not known device capacity. Increase only with recorded hardware measurements and margin.

The exact model specification says no flow control; broader family manuals differ. Native host XON/XOFF works only if the required control bytes are forwarded. If firmware consumes XOFF without forwarding it, the host cannot know the serial transmitter has stopped and timing estimates can become wrong. Do not enable DNC until this behavior is established.

TCP writes do not configure the physical serial interface. No guessed management commands are sent. If a converter reconnects after power loss, OpenCNC reconnects its idle transport; an interrupted program remains stopped and requires acknowledgment. Device serial buffers may survive or drain independently of TCP disconnect.

Every workstation can connect to every converter it can reach. Use a distinct IP or hostname per converter and share the same machine profiles across workstations. The wiki advertises many simultaneous TCP clients, so use shared broker access when you need one operator per CNC enforced across PCs. See [network setup and shared ownership](ownership.md).
