# Honor PC Helper — HONOR MagicBook hardware control for Windows

[Русский](README.ru.md) | [中文](README.zh.md)

[![Latest release](https://img.shields.io/github/v/release/Wintego/Honor-PC-Helper?label=download)](https://github.com/Wintego/Honor-PC-Helper/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/Wintego/Honor-PC-Helper/total)](https://github.com/Wintego/Honor-PC-Helper/releases)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20x64-blue)](#requirements)

**Honor PC Helper** controls HONOR laptop hardware from the Windows tray: battery charge limit and wear, weak charger warnings, keyboard backlight, performance mode, display refresh rate and touchscreen, power-on when the lid opens, turning the discrete NVIDIA card off (experimental), touchpad haptics and gestures, the microphone and camera function keys, and driver updates from HONOR's catalogs. It drives the HONOR BIOS WMI interface directly, so HONOR PC Manager does not have to be installed or running.

One portable `.exe` (~49 MB, self-contained): no installer, no service, no telemetry. The only background network request is the app's own update check against GitHub Releases — 2 minutes after start, then every 6 hours. HONOR's driver catalogs are queried only while **Drivers** is open.

![Honor PC Helper tray menu on a HONOR MagicBook: charge limit, keyboard backlight, performance mode and touchpad settings](Assets/Screenshot-en.png)

## Tray menu

| Menu item | Options | Effect |
| --- | --- | --- |
| **Battery → Charge limit** | Disabled (0–100%), Home 40–70%, Office 70–90%, Travel 95–100%, Charge to 100% once | Writes both thresholds into the EC. They survive reboot and stay in effect while the app is not running. **Charge to 100% once** lifts the Home or Office limit until the charger is unplugged, then the app brings the limit back. It can be turned on before the charger is plugged in; click it again to cancel. The app has to be running to restore the limit: if it was closed, it checks on the next start |
| **Battery → Warn about a weak charger** | On/off checkbox, on by default | A notification when the charger you plug in provides less than 60 W, when the firmware reports a weak charger or a USB-C power error, or when the battery keeps draining for a minute while plugged in. At most one weak charger warning per connection. The wattage of a charger that was already connected when the app started is not checked |
| **Battery → Capacity, Charge cycles** | Read only | How much the battery holds now compared to when it was new, and the number of charge cycles, as reported by the battery itself. Shown only when the battery reports them |
| **Keyboard → Backlight** | Off, Weak, Strong | Sets the backlight level. Changes made from the keyboard are reflected in the menu |
| **Keyboard → Timeout** | Never, 15 s, 30 s, 1 min (default), 5 min | Idle timeout after which the firmware turns the backlight off |
| **Keyboard → Schedule** | On/off, turn-on hour, turn-off hour, level | Turns the backlight on and off at whole hours. Changing the level by hand suspends the schedule until the next boundary, including across sleep |
| **Touchpad → Vibration strength** | Low, Medium, High | Haptic feedback of the force pad. Shown only on models that have one |
| **Touchpad → Gestures** | Brightness (left edge), Volume (right edge), Quick settings (two fingers, right), Minimize and close (top corners) | Brightness and volume are the vertical one-finger edge swipes. A two-finger swipe in from the right edge opens the Win+A panel. A press in the top-left corner minimizes the active window, in the top-right corner closes it like the × button. The last two are off by default |
| **Display → Touchscreen** | On/off checkbox | Turns the touch controller off and on. Shown only on models with a touchscreen |
| **Display → Refresh rate** | Leave as is (default), 60 Hz on battery and 120 Hz on AC, Always 120 Hz, Always 60 Hz, Skip in full screen | The rates are the ones the panel reports. The app restores the chosen rate when the charger is plugged or unplugged and after wake, and only while a single display is connected: with an external monitor or a wireless display the rate is left as it is. Full-screen games and video keep their rate. **Fn+R** switches the rate too |
| **Power on when lid opens** | On/off checkbox | BIOS setting: a laptop that is shut down turns on when the lid is opened. Shown only when the firmware supports it |
| **Graphics (experimental)** | Both (default), Integrated only, By power source | Turns the discrete NVIDIA card off after 30 seconds of idle time. By power source means integrated only on battery and both cards on AC power. The card stays on while any display runs on it (an external monitor wired to NVIDIA) and in HUNTER mode, and it is turned back on when the app exits. Shown only on models whose firmware supports switching the card on the fly. Not yet tested on real hardware with a discrete GPU |
| **Update to …** | — | Appears while a newer release exists. Downloads and installs it; the app restarts |
| **Performance mode** | On/off checkbox | Same switch as **Fn+P**. Requires AC power and at least 20% charge; turned off on sleep and when the charger is unplugged. Your choice is remembered: after a reboot, after sleep and once the charger is back, the app turns the mode on again until you switch it off yourself. The tray icon is filled while it is on. On models with HUNTER mode (MagicBook Pro 16 HUNTER) the item is greyed out while HUNTER is on: that mode is switched only in PC Manager |
| **Drivers** | — | Opens the driver and BIOS window, see [Drivers](#drivers) |
| **Start with Windows** | On/off checkbox | Adds or removes an `HKCU\…\Run` entry |

Hovering the tray icon shows the live state: mode, backlight level, charge range, charge/discharge power in watts, CPU and battery temperature, both fan speeds (with the target speed, where the firmware reports one), and the power agreed with the charger when it fits. The mode is read back from the firmware too, so a change made in PC Manager shows up. Sensors are polled at most once every 5 seconds and only while the pointer is on the icon; apart from that, the app reads them a few times at startup, after wake and when a charger is plugged in.

## Function keys

**F7** mutes and unmutes the default recording device — the same mute Windows sound settings show — and sets the LED in the key to match. The LED follows a mute made anywhere else, such as from the volume mixer, and is restored at startup and after wake.

**F8** turns the camera off and on and raises a system notification with the new state. The device stays connected and the switch works mid-call: apps receive a black frame. The state survives a reboot. The first press may ask for administrator rights once. If the camera driver has no such switch, the app says so and changes nothing.

**F12** opens the screen snip overlay, the same as Win+Shift+S. Windows itself cannot assign anything to this key: it sends a firmware event and a scan code with no virtual key behind it.

**Fn+R** switches the display to the next refresh rate the panel supports and shows a notification. It works while a single display is connected. If the menu is set to **Always … Hz**, the setting follows the keys. With separate rates for battery and AC, the rate picked with the keys stays until the charger is plugged in or unplugged. While the HONOR PC Manager on-screen display (`OSD_Daemon.exe`) is running, the keys are left to it.

**Fn+P** switches performance mode — the same switch as the tray menu item.

Backlight level, haptics and touchpad gestures are reapplied after resume (including modern standby) and after the touchpad reconnects. The charge limit is checked after resume as well, and the chosen range is written back when the EC has dropped it. The refresh rate is checked after resume too: the driver brings back the firmware default. So is the discrete graphics card, in case the firmware turned it on during sleep.

Interface language follows the Windows display language: English, Russian, Simplified Chinese.

## Requirements

- Windows 10 or 11, x64
- A HONOR laptop that exposes the HONOR BIOS WMI interface (`OemWMIMethod` in `root\WMI`) — the MagicBook family ships with it
- No .NET runtime: the release build is self-contained
- HONOR PC Manager does **not** have to be installed or running

Developed and verified on a HONOR MagicBook Pro 14 2026 (`ZQC-P`, BIOS 1.10, Windows 11 26200). The available features depend on the machine and the BIOS: touchpad haptics and gestures exist only on force-pad models, some machines expose fewer sensors. Anything the firmware does not answer is hidden from the menu.

## Install and run

1. Download `HonorPCHelper.exe` from the [latest release](https://github.com/Wintego/Honor-PC-Helper/releases/latest).
2. Run it — no installation, no dependencies. The icon appears in the system tray.
3. Left-click or right-click the icon to open the menu.

### Administrator rights

Hardware commands go through a Task Scheduler task named **Honor PC Helper Privileged Hardware**, which runs this same exe as the current user with the highest privileges and applies one pending command. The task is created the first time you change a hardware setting — that is the one and only UAC prompt. From then on every change, including sensor reads, goes through the task without elevation.

The left-edge brightness gesture additionally needs a one-time permission on the ACPI-WMI data block `abbc0f5b-8ea1-11d1-a000-c90629100000` (`HKLM\SYSTEM\CurrentControlSet\Control\WMI\Security`). The privileged task grants it to your account on first use; until then brightness falls back to `WmiSetBrightness`, which changes brightness in 3% steps without the Windows OSD.

## Drivers

**Drivers** in the tray menu opens a window with the BIOS version and the driver and software list. The device inventory is built in the background a minute after startup, out of the way of other startup apps, so the list is usually already populated when you open it.

- The machine is matched against HONOR's catalogs by BIOS `DeviceTypeEx`/`CVersion`, board and product identifiers, CPU model and memory size.
- Packages come from HONOR's update platform (`update.platform.hihonorcloud.com`) and, as a fallback, from the official support catalogs (`selfservice-ap/eu/cn.honor.com`). Links that answer 404/410 are dropped.
- Green means the installed version matches the offered one, red means an update, grey means the local version could not be determined. A version counts as an update only when both numbers are comparable.
- Clicking a version downloads the package, verifies it and asks where to save it: SHA-256 when the server publishes one, Authenticode signature on every `.exe`, and an Honor/Huawei publisher when the file did not come from an official HONOR host. Archives are unpacked with path-traversal protection.
- **The installer is never started for you.** You get a verified file and decide whether to run it.
- **Driver export and import.** The buttons in the list header save every third-party driver in the system to a single zip (`pnputil /export-driver`) and put them back from such an archive or from a single `.inf` (`pnputil /add-driver … /subdirs /install`). Both run in a child process elevated once per operation through UAC; after an import the list is rebuilt, and a required restart is reported separately.

The same window shows the Honor PC Helper version and offers the update when a newer release exists.

## Updating the app

The app checks GitHub Releases in the background — 2 minutes after start, then every 6 hours — and whenever the Drivers window is open. While a newer version is available, a red dot sits in the top-right corner of the tray icon and an **Update to …** item appears in the menu; it opens the Drivers window and starts the install.

GitHub is reached through the Windows system proxy when one is configured, and directly when there is none or it does not respond. The driver catalogs are always read directly.

The update is downloaded, then checked against the release asset size, the `sha256` digest published by GitHub, the PE header and the version resource. The running exe is renamed aside, the new build takes its place and starts as the ordinary user process — no administrator prompt, unless the exe lives in a write-protected folder such as `Program Files`. If anything fails, the previous build is put back. Leftovers are removed at the next start.

## Where it keeps things

| What | Where |
| --- | --- |
| Settings and cached state | `HKCU\Software\HonorPCHelper` |
| Autostart entry | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` → `HonorPCHelper` |
| Camera state | `HKLM\SOFTWARE\HONOR\ASvidDMFT\Settings\CameraStatus` |
| Log (1 MB, rotated to `.1`) | `%LocalAppData%\HonorPCHelper\HonorPCHelper.log` |
| Downloads (removed at next start) | `%LocalAppData%\HonorPCHelper\DriverUpdates`, `…\AppUpdates` |
| Flag "the app turned the NVIDIA card off" | `%LocalAppData%\HonorPCHelper\dgpu-restore.flag` |
| Privileged task | Task Scheduler → `Honor PC Helper Privileged Hardware` |
| Touch controller used by the touchscreen switch | `HKLM\SOFTWARE\HonorPCHelper\TouchscreenController` |

Charge thresholds, the backlight timeout and power-on when the lid opens are stored by the firmware itself, not by this app.

## Command line

Without arguments the app runs as a tray icon.

| Argument | Purpose |
| --- | --- |
| `--set-battery-mode <Disabled\|Home\|Office\|Travel>` | Applies the setting with elevation and registers the privileged task |
| `--set-keyboard-backlight <Off\|Low\|High>` | Same, for the backlight level |
| `--set-keyboard-backlight-timeout <seconds>` | Same, for the idle timeout (0 = never) |
| `--set-power-unlock <true\|false>` | Same, for performance mode |
| `--set-camera-off <true\|false>` | Same, for the camera switch |
| `--set-touchscreen <true\|false>` | Same, for the touchscreen |
| `--set-lid-power-on <true\|false>` | Same, for power-on when the lid opens |
| `--apply-…` | The same settings, applied silently by the privileged task |
| `--install-privileged-tasks` | Creates the privileged task without changing anything |
| `--uninstall-privileged-tasks` | Removes it (run from an elevated prompt) |
| `--export-drivers <archive.zip>` | Exports the driver store into an archive (requires administrator rights) |
| `--import-drivers <archive.zip\|folder\|file.inf>` | Adds the drivers to the store and installs them on the devices |
| `--restart-after <pid>` | Used by the updater: waits for the old process, then starts the tray |

Exit codes: `0` success, `1` failure, `2` the argument value was not understood.

## Troubleshooting

**Some menu items are missing.** Those features are not exposed by your BIOS or your touchpad.

**A setting does not apply.** Look at `%LocalAppData%\HonorPCHelper\HonorPCHelper.log`; every rejected BIOS command is logged with its error code. If the privileged task was deleted or the exe was moved, the next change re-registers it with one UAC prompt.

**The discrete graphics card is not turned off, or Graphics is missing from the menu.** The submenu appears only when the firmware reports hot switching support, checked once at every start. The card stays on while an app uses it, while any display runs on the NVIDIA adapter (including wireless displays and DisplayLink docks), in HUNTER mode, and for no longer than 10 minutes of waiting per power change or wake-up. Every check and command is in the log; if the card misbehaves, open an issue with the log attached.

**Fn+P is not reflected in the menu.** The app listens to `OemWMIEvent`; if the WMI event subscription could not start, the reason is in the log. The app keeps retrying for about 10 minutes after launch, then gives up until it is restarted.

**F7, F8, F12 or Fn+R does nothing.** They ride on the same `OemWMIEvent` subscription as Fn+P, so check the log for that first. The event codes are `0x287` (microphone), `0x288` (camera), `0x28E` (screenshot) and `0x2A7` (Fn+R) on a MagicBook Pro 14. If yours sends something else, the log has a line `Unhandled HONOR WMI event 0x…`, written once per code after each start of the app. Open an issue with that line and the laptop model.

**F8 says the camera driver does not support switching it off.** The switch works only when the camera's Device MFT reads `CameraStatus`, and the app found no such library among the ones registered for the camera; the log lists what it checked. If F8 does turn the camera off in PC Manager on your laptop, or the app reports the camera as off while it keeps filming, open an issue with the laptop model, that log line and the camera's device ID from Device Manager.

**The brightness edge swipe changes brightness but shows no OSD.** The ACPI-WMI permission has not been granted yet — change any hardware setting once so the privileged task exists, then swipe again.

**The driver check reports nothing.** Driver checks ignore the system proxy, but a firewall can still block `hihonorcloud.com` and `honor.com`.

## Uninstall

1. Untick **Start with Windows**, then **Exit**.
2. From an elevated prompt: `HonorPCHelper.exe --uninstall-privileged-tasks`.
3. Delete `HKCU\Software\HonorPCHelper`, `%LocalAppData%\HonorPCHelper` and the exe.

Set **Battery → Charge limit** to **Disabled** before removing the app if you want the battery to charge to 100% again — the thresholds live in the EC and stay there. If you turned the touchscreen off, turn it back on first as well.

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0):

```powershell
.\build.ps1
```

The result is a single self-contained, compressed `dist\HonorPCHelper.exe`.

## License

[MIT](LICENSE).

## Donate

Honor PC Helper is free, open source, and carries no ads or telemetry. If it saved you from installing HONOR PC Manager, you can support further development — any amount helps, and there is no obligation.

[![Support me on Ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/wintego)

---

Not affiliated with, endorsed by or supported by HONOR. HONOR and MagicBook are trademarks of their respective owners.
