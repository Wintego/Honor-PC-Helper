using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace HonorPCHelper;

/// <summary>
/// Выключатель сенсорного экрана. Отдельной команды прошивки у него нет,
/// поэтому выключается само устройство.
///
/// Касания приходят через HID-коллекцию сенсорного экрана (usage page 0x0D,
/// usage 0x04, в Hardware ID - UP:000D_U:0004). Выключать нужно её родителя -
/// I2C-контроллер (на ZQC-P это ACPI\FTSC1000\2): выключенную саму коллекцию
/// Windows обратно не поднимает до перезагрузки. Пока контроллер выключен,
/// его дочерних коллекций в системе нет, поэтому найденный контроллер
/// запоминается.
///
/// Запоминает его привилегированный экземпляр, и в HKLM: команда фоновой
/// задачи несёт только "вкл/выкл", а не идентификатор устройства, иначе
/// через HKCU можно было бы выключить любое устройство.
/// </summary>
internal static class TouchscreenController
{
    private const string TouchscreenHardwareIdMarker = "UP:000D_U:0004";
    private const string MachineKeyPath = @"SOFTWARE\HonorPCHelper";
    private const string ControllerValue = "TouchscreenController";

    private const uint CrSuccess = 0;
    private const uint CmLocateDevnodePhantom = 0x1;
    private const uint DnHasProblem = 0x400;
    private const uint CmProbDisabled = 0x16;

    // Меню строится при каждом открытии, а перечисление устройств через WMI
    // занимает сотни миллисекунд. Контроллер за время работы не меняется.
    private static string? _controller;
    private static bool _searched;

    /// <summary>true - экран включён, false - выключен, null - сенсорного экрана нет.</summary>
    internal static bool? IsEnabled()
    {
        try
        {
            if (!_searched)
            {
                _controller = ReadRememberedController() ?? FindController();
                _searched = true;
            }
            return _controller is null ? null : !IsDisabled(_controller);
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not read touchscreen state", exception);
            return null;
        }
    }

    /// <summary>Выполняется в привилегированном экземпляре.</summary>
    internal static void SetEnabled(bool enabled)
    {
        var controller = FindController() ?? ReadRememberedController()
            ?? throw new InvalidOperationException(L.T(
                "Сенсорный экран не найден.",
                "Touchscreen was not found.",
                "未找到触摸屏。"));
        RememberController(controller);

        if (IsDisabled(controller) != enabled)
            return;

        var (exitCode, output) = RunPnpUtil(enabled ? "/enable-device" : "/disable-device", controller);
        // 3010 - устройство переключится только после перезагрузки: состояние
        // пока прежнее, и это не сбой.
        if (exitCode == 3010)
            throw new InvalidOperationException(L.T(
                "Сенсорный экран переключится после перезагрузки.",
                "The touchscreen will switch after a restart.",
                "触摸屏将在重启后切换。"));
        if (exitCode != 0 || IsDisabled(controller) == enabled)
            throw new InvalidOperationException(L.T(
                    "Не удалось переключить сенсорный экран",
                    "Could not switch the touchscreen",
                    "无法切换触摸屏") + $" (pnputil: {exitCode}). {LastLine(output)}");
        AppLog.Info($"Touchscreen {(enabled ? "enabled" : "disabled")} via {controller}");
    }

    /// <summary>Родитель присутствующей HID-коллекции сенсорного экрана.</summary>
    private static string? FindController()
    {
        using var searcher = new ManagementObjectSearcher(
            "SELECT DeviceID, HardwareID FROM Win32_PnPEntity WHERE PNPClass = 'HIDClass' AND Present = TRUE");
        using var devices = searcher.Get();
        foreach (ManagementBaseObject device in devices)
        {
            using (device)
            {
                if (device["HardwareID"] is not string[] hardwareIds
                    || !hardwareIds.Any(id => id.Contains(TouchscreenHardwareIdMarker, StringComparison.OrdinalIgnoreCase))
                    || device["DeviceID"] is not string deviceId)
                    continue;

                return GetParentId(deviceId);
            }
        }
        return null;
    }

    private static string? ReadRememberedController()
    {
        using var key = Registry.LocalMachine.OpenSubKey(MachineKeyPath);
        return key?.GetValue(ControllerValue) as string;
    }

    private static void RememberController(string controller)
    {
        using var key = Registry.LocalMachine.CreateSubKey(MachineKeyPath, true);
        key.SetValue(ControllerValue, controller, RegistryValueKind.String);
    }

    /// <summary>Выполняется в привилегированном экземпляре при удалении.</summary>
    internal static void Forget()
    {
        using var key = Registry.LocalMachine.OpenSubKey(MachineKeyPath, true);
        key?.DeleteValue(ControllerValue, false);
    }

    private static bool IsDisabled(string deviceId)
    {
        if (CM_Locate_DevNodeW(out var devInst, deviceId, CmLocateDevnodePhantom) != CrSuccess)
            throw new InvalidOperationException($"Device {deviceId} was not found.");
        return CM_Get_DevNode_Status(out var status, out var problem, devInst, 0) == CrSuccess
            && (status & DnHasProblem) != 0
            && problem == CmProbDisabled;
    }

    private static string? GetParentId(string deviceId)
    {
        if (CM_Locate_DevNodeW(out var devInst, deviceId, 0) != CrSuccess
            || CM_Get_Parent(out var parent, devInst, 0) != CrSuccess
            || CM_Get_Device_ID_Size(out var length, parent, 0) != CrSuccess)
            return null;

        var buffer = new char[length + 1];
        return CM_Get_Device_IDW(parent, buffer, (uint)buffer.Length, 0) == CrSuccess
            ? new string(buffer, 0, (int)length)
            : null;
    }

    private static (int ExitCode, string Output) RunPnpUtil(string verb, string deviceId)
    {
        var startInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pnputil.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add(verb);
        startInfo.ArgumentList.Add(deviceId);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException(L.T(
                "Не удалось запустить pnputil.",
                "Could not start pnputil.",
                "无法启动 pnputil。"));
        var standardOutput = process.StandardOutput.ReadToEndAsync();
        var standardError = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(30)))
        {
            process.Kill();
            throw new TimeoutException("pnputil did not finish in 30 seconds.");
        }
        return (process.ExitCode, standardOutput.Result + standardError.Result);
    }

    private static string LastLine(string output)
        => output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault() ?? string.Empty;

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_Parent(out uint parent, uint devInst, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_Device_ID_Size(out uint length, uint devInst, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_IDW(uint devInst, char[] buffer, uint length, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_DevNode_Status(out uint status, out uint problem, uint devInst, uint flags);
}
