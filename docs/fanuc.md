# Fanuc connection guide

Identify the exact control, options, machine-builder wiring and parameter manual. OpenCNC does not supply universal Fanuc parameter values or assume every Fanuc supports FTP.

For RS232, confirm input channel, baud, data bits, parity, stop bits, software/hardware handshaking, EOB/line ending and `%` requirements. 4800 / 7E1 is an example. Preview detects O-numbers but does not validate the full program. Preserve original bytes unless a transformation is explicitly selected in the profile.

## User-reported alarm 085 wiring history

In the installation motivating this project, signal ground was incorrectly wired **DB9 pin 5 → DB25 pin 5**. The corrected signal-ground connection was **DB9 pin 5 → DB25 pin 7**. That installation also had DB25 jumpers **4 → 5** and **6 → 8 → 20**.

This is a report of that cable, not a complete pinout or universal wiring instruction. Connector gender, DTE/DCE direction, pin numbering viewed from the mating versus solder side, shield/ground practice, and machine-specific handshaking must be checked against the actual machine documentation. Do not infer that every alarm 085 is caused by the same wiring fault.

First test communication in a controlled mode without machining. Confirm no garbling, correct line endings, exact byte/program comparison, repeatable flow and interruption behavior. Do not enable DNC solely because a small memory upload succeeds.

For Ethernet, distinguish supported FTP-server operation from CNC-as-FTP-client workflows and proprietary FANUC software/FOCAS. OpenCNC implements generic FTP client functions only; a supported server and correct program directory must be independently verified.
