using Microsoft.Win32;

namespace HonorPCHelper;

/// <summary>
/// Состояние приложения в HKCU\Software\HonorPCHelper.
///
/// Ветка открывается один раз и остаётся открытой на всё время работы процесса:
/// сборка меню трея читает два десятка значений подряд, а открытие ключа
/// заметно дороже самого чтения. GetValue и SetValue каждый раз обращаются
/// к реестру, поэтому значения, записанные привилегированным экземпляром
/// приложения, видны сразу - на этом построен обмен через PendingHardwareCommand.
/// </summary>
internal static class HardwareSettings
{
    private const string RegistryPath = @"Software\HonorPCHelper";
    private const string KeyboardBacklightValue = "KeyboardBacklightLevel";
    private const string KeyboardBacklightTimeoutValue = "KeyboardBacklightTimeout";
    private const ushort DefaultBacklightTimeout = 60;
    private const string PerformanceModeValue = "PerformanceModeActive";
    private const string PreferredPerformanceModeValue = "PreferredPerformanceMode";
    private const string HunterModeValue = "HunterModeActive";
    private const string BatteryProtectionValue = "BatteryProtectionMode";
    private const string PreferredBatteryProtectionValue = "PreferredBatteryProtectionMode";
    private const string FullChargeOnceValue = "FullChargeOnce";
    private const string WeakChargerAlertValue = "WeakChargerAlert";
    private const string PowerUnlockValue = "PowerUnlockEnabled";
    private const string BacklightScheduleEnabledValue = "BacklightScheduleEnabled";
    private const string BacklightOnHourValue = "BacklightOnHour";
    private const string BacklightOffHourValue = "BacklightOffHour";
    private const string BacklightScheduleLevelValue = "BacklightScheduleLevel";
    private const string TouchpadHapticsValue = "TouchpadHapticsLevel";
    private const string TouchpadEdgeGesturePrefix = "TouchpadEdgeGesture.";
    private const string RefreshRateSwitchValue = "RefreshRateSwitch";
    private const string BatteryRefreshRateValue = "BatteryRefreshRate";
    private const string AcRefreshRateValue = "AcRefreshRate";
    private const string SkipFullScreenRefreshRateValue = "SkipRefreshRateInFullScreen";
    private const uint DefaultBatteryRefreshRate = 60;
    private const uint DefaultAcRefreshRate = 120;
    private const string DiscreteGpuModeValue = "DiscreteGpuMode";
    private const string DiscreteGpuSupportedValue = "DiscreteGpuHotSwitch";
    private const string DiscreteGpuSnapshotValue = "DiscreteGpuSnapshot";
    private const string PendingHardwareCommandValue = "PendingHardwareCommand";
    private const string HardwareCommandResultValue = "HardwareCommandResult";
    private const string PrivilegedTaskVersionValue = "PrivilegedTaskVersion";
    private const string LidPowerOnValue = "LidPowerOn";
    private const string SensorSnapshotValue = "SensorSnapshot";

    // Обращения идут из UI-потока, фоновых задач и обработчика событий WMI,
    // поэтому доступ к общему ключу сериализуется.
    private static readonly Lock Gate = new();
    private static RegistryKey? _key;

    // Вызывается только под Gate.
    private static RegistryKey Key() => _key ??= Registry.CurrentUser.CreateSubKey(RegistryPath, true);

    internal readonly record struct TooltipState(
        string? SensorSnapshot,
        bool PerformanceModeActive,
        bool HunterModeActive,
        KeyboardBacklightLevel? KeyboardBacklight,
        BatteryProtectionMode? BatteryProtection);

    /// <summary>Читает всё, что нужно подсказке трея, за один заход.</summary>
    internal static TooltipState ReadTooltipState()
    {
        lock (Gate)
        {
            var key = Key();
            return new TooltipState(
                key.GetValue(SensorSnapshotValue) as string,
                key.GetValue(PerformanceModeValue) as int? is { } performance && performance != 0,
                key.GetValue(HunterModeValue) as int? is { } hunter && hunter != 0,
                ParseEnum<KeyboardBacklightLevel>(key.GetValue(KeyboardBacklightValue) as string),
                ParseEnum<BatteryProtectionMode>(key.GetValue(BatteryProtectionValue) as string));
        }
    }

    internal static string? SensorSnapshot
    {
        get => ReadString(SensorSnapshotValue);
        set => WriteString(SensorSnapshotValue, value);
    }

    internal static string? PendingHardwareCommand
    {
        get => ReadString(PendingHardwareCommandValue);
        set => WriteString(PendingHardwareCommandValue, value);
    }

    /// <summary>Итог последней команды привилегированного экземпляра: номер запроса и код.</summary>
    internal static string? HardwareCommandResult
    {
        get => ReadString(HardwareCommandResultValue);
        set => WriteString(HardwareCommandResultValue, value);
    }

    /// <summary>Включение при открытии крышки, как его прочитал опрос датчиков; null - не поддерживается.</summary>
    internal static bool? LidPowerOn
    {
        get => ReadInt(LidPowerOnValue) is { } value ? value != 0 : null;
        set => WriteInt(LidPowerOnValue, value.HasValue ? value.Value ? 1 : 0 : null);
    }

    /// <summary>Версия настроек, с которыми зарегистрирована фоновая задача.</summary>
    internal static int PrivilegedTaskVersion
    {
        get => ReadInt(PrivilegedTaskVersionValue) ?? 0;
        set => WriteInt(PrivilegedTaskVersionValue, value);
    }

    internal static bool BacklightScheduleEnabled
    {
        get => ReadInt(BacklightScheduleEnabledValue) is { } value && value != 0;
        set => WriteInt(BacklightScheduleEnabledValue, value ? 1 : 0);
    }

    internal static int BacklightOnHour
    {
        get => ReadInt(BacklightOnHourValue) ?? 18;
        set => WriteInt(BacklightOnHourValue, Math.Clamp(value, 0, 23));
    }

    internal static int BacklightOffHour
    {
        get => ReadInt(BacklightOffHourValue) ?? 6;
        set => WriteInt(BacklightOffHourValue, Math.Clamp(value, 0, 23));
    }

    /// <summary>Уровень, который включает расписание. Off здесь бессмысленно, поэтому заменяется на Low.</summary>
    internal static KeyboardBacklightLevel BacklightScheduleLevel
    {
        get => ReadEnum<KeyboardBacklightLevel>(BacklightScheduleLevelValue) is { } level
            && level != KeyboardBacklightLevel.Off
            ? level
            : KeyboardBacklightLevel.Low;
        set => WriteEnum<KeyboardBacklightLevel>(BacklightScheduleLevelValue,
            value == KeyboardBacklightLevel.Off ? KeyboardBacklightLevel.Low : value);
    }

    /// <summary>
    /// Режим, который сейчас в EC. Значение перечитывается при каждом опросе
    /// датчиков, поэтому прошивка, забывшая пороги, его перепишет.
    /// </summary>
    internal static BatteryProtectionMode? BatteryProtection
    {
        get => ReadEnum<BatteryProtectionMode>(BatteryProtectionValue);
        set => WriteEnum(BatteryProtectionValue, value);
    }

    /// <summary>
    /// Режим, выбранный человеком в меню. Опрос датчиков его не трогает -
    /// именно к нему возвращаются пороги после пробуждения.
    /// </summary>
    internal static BatteryProtectionMode? PreferredBatteryProtection
    {
        get => ReadEnum<BatteryProtectionMode>(PreferredBatteryProtectionValue);
        set => WriteEnum(PreferredBatteryProtectionValue, value);
    }

    /// <summary>
    /// Разовая зарядка до 100 %; null - не включена. Режим, к которому надо
    /// вернуться, всё это время лежит в PreferredBatteryProtection.
    /// </summary>
    internal static FullChargeOnceState? FullChargeOnce
    {
        get => ReadEnum<FullChargeOnceState>(FullChargeOnceValue);
        set => WriteEnum(FullChargeOnceValue, value);
    }

    /// <summary>Предупреждать, что зарядное устройство не справляется. По умолчанию включено.</summary>
    internal static bool WeakChargerAlert
    {
        get => ReadInt(WeakChargerAlertValue) is not { } value || value != 0;
        set => WriteInt(WeakChargerAlertValue, value ? 1 : 0);
    }

    /// <summary>
    /// Переносит выбор, сделанный до появления отдельного значения: при первом
    /// запуске новой сборки в BatteryProtectionMode лежит последний режим,
    /// который пользователь видел в меню.
    /// </summary>
    internal static void SeedPreferredBatteryProtection()
    {
        lock (Gate)
        {
            var key = Key();
            if (key.GetValue(PreferredBatteryProtectionValue) is not null)
                return;
            if (key.GetValue(BatteryProtectionValue) is string current)
                key.SetValue(PreferredBatteryProtectionValue, current, RegistryValueKind.String);
        }
    }

    internal static bool? PowerUnlock
    {
        get => ReadInt(PowerUnlockValue) is { } value ? value != 0 : null;
        set => WriteInt(PowerUnlockValue, value.HasValue ? value.Value ? 1 : 0 : null);
    }

    internal static KeyboardBacklightLevel? KeyboardBacklight
    {
        get => ReadEnum<KeyboardBacklightLevel>(KeyboardBacklightValue);
        set => WriteEnum(KeyboardBacklightValue, value);
    }

    /// <summary>
    /// Таймаут автоотключения подсветки в секундах; 0 - не выключать.
    /// Если пользователь ничего не выбирал, действует умолчание - 1 минута.
    /// </summary>
    internal static ushort KeyboardBacklightTimeout
    {
        get => ReadInt(KeyboardBacklightTimeoutValue) is { } value and >= 0 and <= ushort.MaxValue
            ? (ushort)value
            : DefaultBacklightTimeout;
        set => WriteInt(KeyboardBacklightTimeoutValue, value);
    }

    /// <summary>
    /// Переключение частоты обновления вслед за источником питания.
    ///
    /// По умолчанию выключено: режим экрана приложение меняет только после
    /// того, как человек выбрал это в меню. Обратная сторона - на новой
    /// установке пункт выглядит неактивным, пока его не включат.
    /// </summary>
    internal static bool RefreshRateSwitch
    {
        get => ReadInt(RefreshRateSwitchValue) is { } value && value != 0;
        set => WriteInt(RefreshRateSwitchValue, value ? 1 : 0);
    }

    /// <summary>Частота на батарее, Гц. 0 - не переключать.</summary>
    internal static uint BatteryRefreshRate
    {
        get => ReadInt(BatteryRefreshRateValue) is int value and >= 0
            ? (uint)value
            : DefaultBatteryRefreshRate;
        set => WriteInt(BatteryRefreshRateValue, (int)value);
    }

    /// <summary>Частота от сети, Гц. 0 - не переключать.</summary>
    internal static uint AcRefreshRate
    {
        get => ReadInt(AcRefreshRateValue) is int value and >= 0
            ? (uint)value
            : DefaultAcRefreshRate;
        set => WriteInt(AcRefreshRateValue, (int)value);
    }

    /// <summary>
    /// Не трогать частоту, пока на экране полноэкранное приложение: смена
    /// режима вырывает кадр из игры и перезапускает вывод видео.
    /// </summary>
    internal static bool SkipRefreshRateInFullScreen
    {
        get => ReadInt(SkipFullScreenRefreshRateValue) is not { } value || value != 0;
        set => WriteInt(SkipFullScreenRefreshRateValue, value ? 1 : 0);
    }

    /// <summary>
    /// Когда держать дискретную видеокарту выключенной. По умолчанию Both:
    /// приложение карту не трогает.
    /// </summary>
    internal static DiscreteGpuMode DiscreteGpuMode
    {
        get => ReadEnum<DiscreteGpuMode>(DiscreteGpuModeValue) ?? DiscreteGpuMode.Both;
        set => WriteEnum<DiscreteGpuMode>(DiscreteGpuModeValue, value);
    }

    /// <summary>
    /// Поддерживает ли прошивка горячее переключение видеокарты (06 2B).
    /// Перечитывается при каждом запуске; null - ещё не известно.
    /// </summary>
    internal static bool? DiscreteGpuSupported
    {
        get => ReadInt(DiscreteGpuSupportedValue) is { } value ? value != 0 : null;
        set => WriteInt(DiscreteGpuSupportedValue, value.HasValue ? value.Value ? 1 : 0 : null);
    }

    /// <summary>Ответ привилегированного экземпляра о видеокарте: номер запроса, поддержка, состояние.</summary>
    internal static string? DiscreteGpuSnapshot
    {
        get => ReadString(DiscreteGpuSnapshotValue);
        set => WriteString(DiscreteGpuSnapshotValue, value);
    }

    internal static TouchpadHapticsLevel? TouchpadHaptics
    {
        get => ReadEnum<TouchpadHapticsLevel>(TouchpadHapticsValue);
        set => WriteEnum(TouchpadHapticsValue, value);
    }

    internal static bool PerformanceModeActive
    {
        get => ReadInt(PerformanceModeValue) is { } value && value != 0;
        set => WriteInt(PerformanceModeValue, value ? 1 : 0);
    }

    /// <summary>
    /// Производительный режим, выбранный человеком в меню или клавишами Fn+P.
    /// В отличие от <see cref="PerformanceModeActive"/>, сон и отключение
    /// зарядки его не меняют. null - выбора ещё не было.
    /// </summary>
    internal static bool? PreferredPerformanceMode
    {
        get => ReadInt(PreferredPerformanceModeValue) is { } value ? value != 0 : null;
        set => WriteInt(PreferredPerformanceModeValue, value.HasValue ? value.Value ? 1 : 0 : null);
    }

    /// <summary>
    /// Режим HUNTER, третий режим игровых моделей. Его включает только
    /// HONOR PC Manager; приложение режим показывает, но не переключает.
    /// </summary>
    internal static bool HunterModeActive
    {
        get => ReadInt(HunterModeValue) is { } value && value != 0;
        set => WriteInt(HunterModeValue, value ? 1 : 0);
    }

    /// <summary>
    /// Состояние жеста на краю экрана. null - пользователь его не менял,
    /// действует умолчание прошивки (жест включён).
    /// </summary>
    internal static bool? GetTouchpadEdgeGesture(TouchpadEdgeGesture gesture)
        => ReadInt(TouchpadEdgeGesturePrefix + gesture) is { } value ? value != 0 : null;

    internal static void SetTouchpadEdgeGesture(TouchpadEdgeGesture gesture, bool? enabled)
        => WriteInt(TouchpadEdgeGesturePrefix + gesture, enabled.HasValue ? enabled.Value ? 1 : 0 : null);

    private static string? ReadString(string name)
    {
        lock (Gate)
            return Key().GetValue(name) as string;
    }

    private static void WriteString(string name, string? value)
    {
        lock (Gate)
        {
            if (value is null)
                Key().DeleteValue(name, false);
            else
                Key().SetValue(name, value, RegistryValueKind.String);
        }
    }

    private static int? ReadInt(string name)
    {
        lock (Gate)
            return Key().GetValue(name) as int?;
    }

    private static void WriteInt(string name, int? value)
    {
        lock (Gate)
        {
            if (value is null)
                Key().DeleteValue(name, false);
            else
                Key().SetValue(name, value.Value, RegistryValueKind.DWord);
        }
    }

    private static T? ReadEnum<T>(string name) where T : struct, Enum
        => ParseEnum<T>(ReadString(name));

    private static void WriteEnum<T>(string name, T? value) where T : struct, Enum
        => WriteString(name, value?.ToString());

    private static T? ParseEnum<T>(string? value) where T : struct, Enum
        => Enum.TryParse<T>(value, out var parsed) ? parsed : null;
}
