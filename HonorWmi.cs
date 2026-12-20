using System.Management;

namespace HonorPCHelper;

internal sealed class HonorWmiCommandException(int errorCode, string message) : InvalidOperationException(message)
{
    internal int ErrorCode { get; } = errorCode;
}

/// <summary>
/// Reusable HONOR BIOS WMI connection. Connecting to the scope and locating the
/// OemWMIMethod instance is expensive, so a single session can be shared across
/// several commands (e.g. one sensor refresh) instead of reconnecting per call.
/// </summary>
internal sealed class HonorWmiSession : IDisposable
{
    // Экземпляров OemWMIMethod бывает два (HWMI_0 и HWMI_1), а порядок перечисления
    // WMI ничем не гарантирован. PC Manager обращается к HWMI_0.
    private const string PreferredInstance = "HWMI_0";

    // Зависший провайдер WMI иначе держал бы вызов бессрочно, а вместе с ним
    // и привилегированный экземпляр. Самые долгие команды - переключение
    // видеокарты - укладываются в несколько секунд.
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(20);

    private ManagementObject? _instance;

    /// <summary>
    /// Выбирает HWMI_0, а если его нет - первый найденный экземпляр.
    /// Невыбранные экземпляры освобождаются: это COM-объекты, а сессии
    /// создаются на каждый опрос датчиков.
    /// </summary>
    internal static ManagementObject? SelectInstance(IEnumerable<ManagementObject> instances)
    {
        ManagementObject? chosen = null;
        foreach (var instance in instances)
        {
            if (chosen is null || !IsPreferred(chosen) && IsPreferred(instance))
            {
                chosen?.Dispose();
                chosen = instance;
            }
            else
            {
                instance.Dispose();
            }
        }
        return chosen;
    }

    private static bool IsPreferred(ManagementObject instance)
        => instance["InstanceName"] is string name
            && name.EndsWith(PreferredInstance, StringComparison.OrdinalIgnoreCase);

    private ManagementObject GetInstance()
    {
        if (_instance is not null)
            return _instance;

        var scope = new ManagementScope(@"\\.\root\wmi");
        scope.Options.EnablePrivileges = true;
        scope.Connect();

        using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM OemWMIMethod"),
            new System.Management.EnumerationOptions { Timeout = CallTimeout });
        using var instances = searcher.Get();
        return _instance = SelectInstance(instances.Cast<ManagementObject>())
            ?? throw new InvalidOperationException(L.T(
                "Интерфейс HONOR BIOS WMI не найден.",
                "HONOR BIOS WMI interface was not found.",
                "未找到 HONOR BIOS WMI 接口。"));
    }

    /// <param name="logFailure">
    /// false для необязательных чтений при каждом опросе датчиков: на модели
    /// без команды отказ иначе попадал бы в журнал при каждом наведении на значок.
    /// </param>
    internal byte[] Call(ulong command, bool logFailure = true)
    {
        Exception? lastError = null;

        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                var instance = GetInstance();
                using var parameters = instance.GetMethodParameters("OemWMIfun");
                var input = new byte[64];
                BitConverter.GetBytes(command).CopyTo(input, 0);
                parameters["u8Input"] = input;
                using var result = instance.InvokeMethod("OemWMIfun", parameters,
                    new InvokeMethodOptions { Timeout = CallTimeout });
                var output = (byte[]?)result?["u8Output"]
                    ?? throw new InvalidOperationException(L.T(
                        "BIOS не вернул ответ.",
                        "BIOS did not return a response.",
                        "BIOS 未返回响应。"));

                if (output.Length > 0 && output[0] == 0)
                    return output;

                // BIOS ответил отказом - команда дошла, повторять её незачем.
                var errorCode = output.Length > 0 ? output[0] : 255;
                lastError = new HonorWmiCommandException(errorCode, L.T(
                    $"BIOS отклонил команду (код {errorCode}).",
                    $"BIOS rejected the command (code {errorCode}).",
                    $"BIOS 拒绝了该命令（代码 {errorCode}）。"));
                break;
            }
            catch (UnauthorizedAccessException exception)
            {
                throw new InvalidOperationException(L.T(
                    "Для обращения к HONOR BIOS нужны права администратора.",
                    "Administrator privileges are required to access HONOR BIOS.",
                    "访问 HONOR BIOS 需要管理员权限。"), exception);
            }
            catch (ManagementException exception)
            {
                lastError = new InvalidOperationException(L.T(
                    "Ошибка HONOR BIOS WMI: ",
                    "HONOR BIOS WMI error: ",
                    "HONOR BIOS WMI 错误：") + exception.Message, exception);
                // Drop the cached instance so the next attempt reconnects.
                _instance?.Dispose();
                _instance = null;
            }
        }

        var finalError = lastError ?? new InvalidOperationException(L.T(
            "Команда BIOS не выполнена.",
            "BIOS command was not executed.",
            "BIOS 命令未执行。"));
        if (logFailure)
            AppLog.Error($"HONOR WMI command 0x{command:X} failed", finalError);
        throw finalError;
    }

    public void Dispose()
    {
        _instance?.Dispose();
        _instance = null;
    }
}

internal static class HonorWmi
{
    internal static byte[] Call(ulong command)
    {
        using var session = new HonorWmiSession();
        return session.Call(command);
    }
}
