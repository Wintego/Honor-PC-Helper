## Honor PC Helper 1.15.0

New:

- **Turn the discrete NVIDIA card off while it is idle (experimental).** Models with an NVIDIA card get a Graphics submenu: Both (the default, the card is left alone), Integrated only, and By power source - integrated only on battery, both cards on AC power. The card is turned off after 30 seconds of idle time and never while a display runs on it, such as an external monitor wired to the NVIDIA port, or in HUNTER mode. It is turned back on when the app exits, and on the next start if the app was closed unexpectedly. The submenu appears only when the firmware reports that the card can be switched on the fly. This has not been tested on real hardware with a discrete GPU yet: if you try it, please attach `%LOCALAPPDATA%\HonorPCHelper\HonorPCHelper.log` to an issue, whether it worked or not.

Changed:

- Performance mode and Drivers moved to the end of the tray menu, just above Start with Windows and Exit.
