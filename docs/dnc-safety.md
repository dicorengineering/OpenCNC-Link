# Controlled DNC commissioning — required before hardware enablement

**AI-generated, unaudited software. No physical machine has been validated by this project. Simulation is not evidence of safe industrial operation.**

A qualified operator and machine specialist must establish the control's own response to loss of incoming data. The application's Cancel, TCP disconnect and pause controls are not emergency stops or interlocks, and cannot be relied on to stop machine motion.

## Commissioning sequence

1. Record exact CNC model, firmware, options, converter model/firmware, network path, cable pinout, serial framing, handshaking, application version and all pacing limits. Establish exclusive workstation ownership.
2. Review the machine builder's instructions and choose an approved no-cut/dry-run setup. No workpiece cutting or hazardous unattended motion is appropriate during these tests. Use the machine's independent safety systems under qualified supervision.
3. With the CNC deliberately disconnected, use a suitable RS232 test instrument/loopback fixture. Verify transmitted byte order and framing, and explicitly inject XON/XOFF. Loopback test strings must never be sent automatically to a connected CNC.
4. Establish whether XON/XOFF is forwarded, consumed, or modified by the converter under each configured flow mode. Measure bytes still emitted after XOFF, with network delay and receiver stalls. Confirm device buffering behavior after disconnect and power cycling. If behavior cannot be established, do not enable DNC.
5. Transfer a small reviewed program to control memory. Compare the complete received program with the source, including delimiters and line endings. Local socket acceptance and elapsed-time estimates do not substitute for comparison.
6. Use a reviewed no-cut DNC test larger than the control's memory. Confirm XOFF pause and XON resume repeatedly, including an extended pause, initial-XON waiting, delayed network delivery and maximum configured serial speed. Record observed residual bytes and maintain headroom below the actual receiver limits.
7. Under the qualified test procedure, interrupt converter power, Ethernet and workstation connectivity while idle, while sending, and while paused. Confirm the app stops new attempts, reports interruption, reconnects idle only, never replays, and requires explicit acknowledgment. Independently document what the CNC does; do not infer motion stops.
8. Cancel while sending and paused; verify that any residual output is understood. Close/reopen the app after an incomplete session and confirm the interruption record survives. Inspect CNC/device buffers before acknowledging. Restarting from the beginning is **not known safe** until the operator establishes it for that exact state.
9. Test competing clients through the broker. Apply network controls so clients cannot bypass it. A local application lock cannot protect other workstations or other software.
10. Record results, evidence, date and responsible reviewer in the profile commissioning record. Enable DNC only for the exact tested configuration. Repeat relevant tests after any firmware, cable, network, driver, timing or profile change.

## Stop criteria

Any unexplained byte difference, overflow, lost flow-control event, misleading completion, unbounded queue, stale connection, unexpected retry or unexpected motion invalidates the commissioning result. Keep DNC disabled, preserve redacted evidence, and investigate. Do not silently restart from a line estimate; line numbers in the UI count transmitted line boundaries, not executed machine blocks.

## Residual limitations

The monotonic scheduler limits application bursts and does not accumulate catch-up credit. Windows timing is not deterministic. TCP retransmission and converter packetization can batch data after stalls. The estimated backlog is not a measurement of device queues. Raw TCP and COM lack a genuine CNC receipt acknowledgment in this release. A network disconnect may leave buffered data transmitting or a machine executing previously received blocks.

## Selected-line starts

Commission **Start from line** separately for the exact control and connection. Verify with an approved no-cut test that the control accepts a stream beginning at the chosen block, including any model-specific framing requirements. Record the validated entry points and control setup in the commissioning record before enabling the option. The operator chooses the line from the prepared transfer copy and reviews the first line before sending. The new stream omits earlier bytes, so restoring the tool, position, offsets, and other required control state follows the machine builder's restart procedure. The PC's progress counter measures local transmission and should never be used to infer the last executed block. [FANUC Program Restart overview](https://www.fanucamerica.com/docs/default-source/cnc-files/cnc-catalog-plus-series.pdf)
