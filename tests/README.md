# Verification

[Проверка на MagicBook по-русски](README.ru.md)

Run `.\build.ps1` in PowerShell with the .NET 10 SDK. Each build runs the logic tests. Windows builds also run the WinForms checks in Russian, English and Simplified Chinese before packaging. The packaged executable is passed through the app’s own update validator. You can run the suites independently.

```powershell
dotnet test tests/Logic/Logic.csproj -c Release
dotnet run --project tests/WindowsSmoke -c Release -- --no-capture ru-RU
dotnet run --project tests/WindowsSmoke -c Release -- --verify-package dist/HonorPCHelper.exe
```

**Logic** links the production source files into a cross-platform test project. The test doubles replace the Windows registry, task scheduler, WMI and display driver. Tests exercise recovery after sleep, power changes, charging, profile selection, settings validation, graph history and the release channel.

**WindowsSmoke** opens real WinForms controls with simulated readings and a local driver catalog. It exercises two window sizes, the light and dark themes at 96 DPI, the dark theme at 144 DPI, keyboard actions, charge input, profile selection, sensor access, driver refresh and cancellation. The driver window also runs with a missing stable release, a failed or delayed GitHub request and an app-only update. Each case checks the HONOR results independently. It never installs a driver, changes firmware settings or contacts the update servers.

For screenshots on an interactive desktop, replace `--no-capture` with an empty output directory. Keep other windows away from the test windows. The captures contain simulated data.

```powershell
dotnet run --project tests/WindowsSmoke -c Release -- .verify/screens ru-RU
```

## MagicBook hardware checklist

These checks require a compatible laptop and a person at the keyboard. Record the model, Windows build and BIOS version. Save the original charge range, backlight timeout, refresh rate and performance settings so you can restore them.

1. Launch `HonorPCHelper.exe --panel` twice. Confirm one tray icon, one panel and no elevation prompt from opening the panel. Close the panel and open it again using the left mouse button.
2. Select **Enable sensors**. Confirm the expected executable in the Windows prompt. Check CPU and battery temperature and fan readings against the model’s available sensors. Verify that unsupported readings show a dash.
3. Compare design capacity, full charge capacity and cycle count with the Windows battery report. Observe the sign of battery power before and after unplugging.
4. If the firmware supports it, try a custom range such as 60–80%. Reopen the panel to check the firmware reading. With power connected, start a one-time charge, restart the app, unplug and confirm that the previous limits return. Restore your original range.
5. In Smart mode, sleep and resume. Change keyboard lighting and the charge range during wake. Recheck after ten seconds. Confirm that the newer choices remain in effect.
6. Verify Work, Battery and Night with an appropriate display mode. Only test Gaming on AC above 20% charge. Verify that unplugging returns to Smart mode. Check night hours across midnight with automatic selection enabled.
7. Use a harmless mapping such as opening the control center to test function keys. Restore the previous mappings afterwards. For F8 verify the camera preview independently. A notification cannot establish camera privacy.
8. Test temporary warmth on one compatible display, reset it and verify that the original calibration returns. Confirm that unsupported cooling controls stay hidden.
9. Export settings, change a mapping, import the file and verify the result. Verify that the screenshot application path and startup preference stay local.
10. Open Drivers and BIOS, refresh and close the window during a check. Confirm the serial number stays hidden until requested. No driver installation is required for this check.

Remove serial numbers, user paths and device identifiers before sharing a report. Do not test an app replacement on your only working copy. Test update and rollback on a disposable copy with a known-good backup.
