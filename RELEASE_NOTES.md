## Honor PC Helper 1.19.0

New:

- **Performance mode is remembered.** If you turned it on in the menu or with Fn+P, the app turns it on again after a reboot, after sleep and when the charger is plugged back in, until you switch it off yourself. It still needs AC power and at least 20% charge. After updating, switch the mode on once so the app remembers it. Restoring after the charger is reconnected has been confirmed on a real laptop; a reboot, and sleep with the charger connected, have only been checked with simulated events so far. If the mode does not come back, please open an issue and attach `%LOCALAPPDATA%\HonorPCHelper\HonorPCHelper.log`.
- **App updates go through the Windows system proxy** when one is configured, and directly when it does not respond. HONOR driver catalogs are still read directly.

Fixed:

- F8 no longer reports the camera as off on models whose camera driver has no such switch. The app now says that the switch is not supported and changes nothing.
- The tray icon no longer shows the wrong mode after some firmware events: the app reads the actual mode instead of guessing it.
- F7, F8, F12, Fn+R and Fn+P no longer stay dead until a restart if Windows was not ready to deliver firmware events when the app started. The app keeps retrying for about 10 minutes.
- Turning the charge limit off is retried if the firmware rejects the last step, so the battery is not left with a 0/0 limit.
- A keyboard backlight level chosen by hand while the schedule is on now survives sleep and lasts until the next scheduled change.
