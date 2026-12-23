## Honor PC Helper 1.18.0

New:

- **Fn+R switches the refresh rate.** Each press moves the display to the next rate the panel supports and shows a notification. If the menu is set to Always … Hz, the setting follows the keys. With separate rates for battery and AC, the rate picked with the keys stays until the charger is plugged in or unplugged. It works while a single display is connected. While the on-screen display of HONOR PC Manager is running, the keys are left to it.
- **Weak charger warning.** A notification when the charger you plug in provides less than 60 W, when the firmware reports a weak charger or a USB-C power error, or when the battery keeps draining for a minute while plugged in. There is at most one weak charger warning per connection. It is on by default and can be turned off in Battery → Warn about a weak charger. So far it has only been checked with simulated power events, so if it shows up for no reason or stays silent with a weak charger, please open an issue and attach `%LOCALAPPDATA%\HonorPCHelper\HonorPCHelper.log`.
- **Battery wear.** The menu shows how much the battery holds now compared to when it was new, and the number of charge cycles. The lines appear only when the battery reports them.

Changed:

- The Charge limit submenu is now called Battery. The charge limit is still there, together with the new items.
- Firmware events the app does not handle are written to the log once per start. If a function key does nothing on your model, open an issue with the `Unhandled HONOR WMI event` line and the laptop model.
