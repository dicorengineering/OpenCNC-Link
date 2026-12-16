# Connect from multiple workstations

Every workstation can use the same set of machine profiles. Install OpenCNC Link on each PC, create a profile for each converter on one PC, and use **Advanced → Config → Export all settings**. On the next PC choose **Import settings** and select the machines to copy. [Review the import options](user-manual.md#move-settings-between-pcs), enter local passwords and confirm DNC commissioning before drip-feeding.

## Direct access

Use one static IP, DHCP reservation, or resolvable host name per Waveshare. In each profile choose **Waveshare TCP / RS232** and **Direct to converter**. Enter that converter's IP and TCP server port. Converters can use the same port, such as `4196`, when they have different IPs. Every PC needs a network route and firewall access to each converter's TCP port. A Windows PC can connect to any reachable converter without a virtual COM driver. The converter can accept many clients, so direct mode is suitable when the shop can coordinate one operator per CNC. OpenCNC prevents duplicate sessions to the same endpoint within a single app process.

## Shared broker access

Use `OpenCnc.Broker` to enforce one active workstation per converter across the network. Different operators can use different converters at the same time, and anyone can connect to a free converter. The broker opens one converter socket per owner and forwards bytes in both directions. It closes both sockets when a connection ends. Programs are never stored or replayed. Broker output identifies the owning client endpoint.

1. Run a single broker instance on an approved central workstation/server with stable connectivity.
2. Copy `examples/broker.json`. Map one broker listening port to each unique converter host and port. Use `managedAccess: true` on each mapping for the **Shared broker** profile mode. Use a single mapping for each physical converter.
3. Set `listenAddress` to the broker's private LAN IP on each mapping. The supplied loopback address is for local tests. Set firewall rules or network ACLs so shop workstations can reach the broker ports and **only the broker can reach the converter data ports**. Converter web management can use a separate access rule.
4. Start `OpenCnc.Broker.exe path/to/broker.json` under a normal authorized account on the broker host.
5. In each OpenCNC TCP profile choose **Shared broker (exclusive access)**. Enter the broker host and that converter's listening port. Retain the converter's actual serial framing and pacing. Set **Waveshare web host** to the converter IP if the workstation has access to its management interface.

For routine sends, select the shared-broker machine and use **Send program**. OpenCNC requests exclusive access for that send and releases it at the end, including after cancellation. Shared profiles skip startup connections so the first PC to open the app leaves machines free. For receive, use **Connect** to hold the machine and **Disconnect** to release it. A manual connection reserves access until it disconnects, even while idle. Starting COM passthrough also holds access until it stops. The managed broker reports whether access was granted, the converter is in use, or the converter could not be reached. Old broker configurations without `managedAccess` retain raw forwarding for direct profiles.

Use the broker on a private network with access controls. The broker protocol does not provide user authentication or TLS.

If the broker crashes or its network partitions, streams close or eventually time out. The client must still treat delivery as uncertain and require operator action. Device buffers and independent machine behavior remain outside broker control. A broker does not make converter settings safe or produce CNC acknowledgments.
