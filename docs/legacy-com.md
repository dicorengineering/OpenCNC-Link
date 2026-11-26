# Legacy software over a virtual COM port

Use **COM passthrough** when older transfer software requires a local Windows COM port. This tab appears when a Waveshare profile is selected in either view. OpenCNC Link opens one end of an existing virtual null-modem pair and forwards the data in both directions through the selected Waveshare TCP profile. The other end is the port you select in the older software.

## Set up the pair

1. On each PC that runs the legacy software, use an approved virtual serial driver that creates a **paired** set of Windows COM ports. Both ports should appear in Windows Device Manager without errors. Driver installation is separate from OpenCNC Link and may require administrator access.
2. Assign unused names, for example `COM12` for OpenCNC Link and `COM13` for the legacy software. If the old program supports only low COM numbers, give its end an unused supported number. Do not select an actual machine or USB adapter port for the OpenCNC end of the bridge.
3. Test first with the OpenCNC simulator and a small non-motion communication sample. A legacy app is responsible for the program it sends, its receive procedure and support for XON/XOFF. Use software flow control in the old program when required by the CNC. Match its serial settings to the profile and control.

The [com0com project](https://com0com.sourceforge.net/) describes one virtual pair driver. Check driver approval and Windows compatibility before installing. OpenCNC Link leaves driver signing and Windows security settings unchanged. Waveshare also documents a separate [Vircom workflow for the converter](https://www.waveshare.com/wiki/RS232/485/422_TO_POE_ETH_%28B%29), which predates this OpenCNC bridge.

## Transfer a file

1. Close the legacy software's port and select the Waveshare profile in OpenCNC Link. The profile can use **Direct** or **Shared broker** access.
2. Open **COM passthrough**, refresh the COM list, select the OpenCNC side (`COM12` in this example), and click **Start passthrough**. Wait for **Bridge active**. OpenCNC closes an idle native connection to that machine before opening the bridge. It refuses the switch while a transfer is running.
3. Select the other end (`COM13`) in the legacy software. Initiate its normal file-transfer procedure. OpenCNC's native program send and receive commands are unavailable on that machine while bridging.
4. Confirm the result at the CNC. Close the legacy port, choose **Stop passthrough**, then acknowledge the stopped session after inspecting the control and queues. This releases the connection for other workstations. Starting a new bridge is a deliberate operator action.

The bridge forwards program bytes unchanged in bounded bursts using the profile's pacing, and forwards incoming control bytes to the legacy application. For an XON/XOFF profile it also honors XOFF locally. A Windows driver or converter can still buffer bytes outside the bridge. Raw TCP cannot relay physical RTS/CTS or DTR/DSR pins, change the converter's serial framing, or confirm receipt at the CNC. A disconnect closes both sides without retry or replay. Inspect the legacy program's pending data before reopening its port. The bridge is intended for fallback file transfer. Physical DNC and actual legacy application and driver compatibility require separate commissioning.

For multiple workstations, use the [shared broker setup](ownership.md) to prevent overlapping ownership. The paired ports exist locally on each PC. Each PC can bridge to any free converter that its profiles can reach.
