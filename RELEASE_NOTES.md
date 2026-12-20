## Honor PC Helper 1.16.0

New:

- **Display submenu.** Refresh rate and the new touchscreen switch moved under one Display item. The refresh rate is now a single list instead of a checkbox and two submenus: Leave as is, 60 Hz on battery and 120 Hz on AC, Always 120 Hz, Always 60 Hz. The rates are the ones the panel reports, and existing settings carry over.
- **Touchscreen on/off.** Turns the touch controller off and on. Shown only on models with a touchscreen.
- **Power on when lid opens.** A BIOS setting: a laptop that is shut down turns on when the lid is opened. Shown only when the firmware supports it.
- **Touchpad gestures.** A two-finger swipe in from the right edge opens Quick settings (Win+A). A press in the top-left corner of the touchpad minimizes the active window, in the top-right corner closes it like the × button. Both are off by default and live in Touchpad → Gestures.
- The tray tooltip shows the power agreed with the charger, for example 100 W, when the line fits.

Fixed:

- A hardware command could be lost when it arrived while the background task was still finishing the previous one. The task now queues runs and may take up to 5 minutes; an already installed task is updated on its own, without a UAC prompt.
- A first-time command that failed no longer shows a second UAC prompt, and a command the task picked up but did not report on is no longer repeated through UAC.
- After wake the settings were restored twice in parallel, once for the resume event and once for the display turning on. Now it happens once.
- Fn+P switched from a stale state after the mode had been changed from the menu.
- If Windows dropped the firmware event subscription, F7, F8, F12 and Fn+P stopped working until restart. The subscription now reconnects.
- BIOS WMI calls time out after 20 seconds instead of hanging.
- Touchpad settings were not reapplied when an I2C touchpad reconnected.
- The driver download check treated any host ending in `honor.com`, such as `notahonor.com`, as an official HONOR host.
- App updates are accepted only from the exact release asset of this repository and only with a published size and SHA-256. When the exe lives in a protected folder such as `Program Files`, the hash is checked again after the file is copied there with administrator rights, and the previous build is put back on a mismatch.
- Unhandled errors are now written to the log.

The project is now released under the MIT license.

## Honor PC Helper 1.15.0

New:

- **Turn the discrete NVIDIA card off while it is idle (experimental).** Models with an NVIDIA card get a Graphics submenu: Both (the default, the card is left alone), Integrated only, and By power source - integrated only on battery, both cards on AC power. The card is turned off after 30 seconds of idle time and never while a display runs on it, such as an external monitor wired to the NVIDIA port, or in HUNTER mode. It is turned back on when the app exits, and on the next start if the app was closed unexpectedly. The submenu appears only when the firmware reports that the card can be switched on the fly. This has not been tested on real hardware with a discrete GPU yet: if you try it, please attach `%LOCALAPPDATA%\HonorPCHelper\HonorPCHelper.log` to an issue, whether it worked or not.

Changed:

- Performance mode and Drivers moved to the end of the tray menu, just above Start with Windows and Exit.
