namespace HonorPCHelper;

/// <summary>
/// Включение ноутбука при открытии крышки: методы SPLO (06 1D) и GPLO (06 1E)
/// из таблицы WMI в ACPI. Ответ GPLO в байте 1: 0 - выключено, 1 - включено.
/// Чтение проверено на MagicBook Pro 14 2026 (ZQC-P).
/// </summary>
internal static class LidPowerOnController
{
    private const ulong SetCommand = 0x00001D06;
    private const ulong GetCommand = 0x00001E06;

    /// <summary>Состояние; null - прошивка команду не поддерживает или ответила вне диапазона.</summary>
    internal static bool? Read(HonorWmiSession session, bool logFailure = true)
    {
        try
        {
            var output = session.Call(GetCommand, logFailure);
            return output.Length > 1 && output[1] <= 1 ? output[1] == 1 : null;
        }
        catch (HonorWmiCommandException)
        {
            return null;
        }
    }

    internal static void SetEnabled(bool enabled)
    {
        using var session = new HonorWmiSession();
        session.Call(SetCommand | ((enabled ? 1UL : 0UL) << 16));
        // Запись подтверждается чтением: успех SPLO ещё не значит,
        // что прошивка сохранила значение.
        if (Read(session) != enabled)
            throw new InvalidOperationException(L.T(
                "BIOS не сохранил настройку включения при открытии крышки.",
                "BIOS did not keep the power-on-lid-open setting.",
                "BIOS 未保存开盖开机设置。"));
        HardwareSettings.LidPowerOn = enabled;
    }
}
