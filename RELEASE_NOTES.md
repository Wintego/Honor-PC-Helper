## Honor PC Helper 1.14.0

New:

- **Refresh rate follows the power source.** The tray menu has a new Refresh rate submenu: pick one rate for battery and one for AC power, and the screen switches when the charger is plugged in or out, after startup and after sleep. Off by default. Full-screen games and video are left alone, and with more than one display connected the rate is not touched. Thanks to [@rd-zzzz](https://github.com/rd-zzzz). ([#21](https://github.com/Wintego/Honor-PC-Helper/pull/21))

Fixed:

- The tooltip no longer shows a CPU temperature of 0°C on models where the firmware often reports zero, such as the MagicBook 14 Pro 2025. It shows "?" instead. ([#19](https://github.com/Wintego/Honor-PC-Helper/issues/19))
- The driver check no longer says the HONOR server did not respond when only one of the regional servers timed out and the others had answered. On Chinese systems the check now asks the Chinese HONOR site first. ([#17](https://github.com/Wintego/Honor-PC-Helper/issues/17))
