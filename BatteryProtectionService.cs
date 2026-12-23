namespace HonorPCHelper;

/// <summary>Стадия разовой зарядки до 100 %.</summary>
internal enum FullChargeOnceState
{
    /// <summary>Включена от батареи: отключать пока нечего, ждём кабель.</summary>
    WaitingForCharger,
    /// <summary>Кабель подключали: следующее отключение вернёт ограничение.</summary>
    Charging
}

/// <summary>
/// Пределы заряда живут в контроллере батареи, и после пробуждения - в первую
/// очередь после закрытия и открытия крышки - прошивка на части моделей
/// возвращает их к 0-100 %. Служба сверяет пороги с режимом, выбранным
/// в меню, и восстанавливает их, если EC их потерял.
///
/// Проверка идёт несколько раз: пороги сбрасываются не в момент пробуждения,
/// а через несколько секунд после него, когда EC заканчивает инициализацию.
///
/// Здесь же заканчивается разовая зарядка до 100 %. Прошивка про неё не знает:
/// для EC это обычное снятое ограничение, и вернуть его может только приложение.
/// </summary>
internal sealed class BatteryProtectionService : IDisposable
{
    private const int CheckDelayMilliseconds = 3000;
    private const int CheckCount = 3;
    // Кабель, задетый на секунду, разовую зарядку не заканчивает.
    private const int UnplugConfirmMilliseconds = 2000;
    private readonly SemaphoreSlim _restoreLock = new(1, 1);
    private int _resumeCheckRunning;
    private bool _disposed;

    /// <summary>Режим, который сейчас должен быть в EC; null - человек его не выбирал.</summary>
    private static BatteryProtectionMode? ExpectedMode()
        => HardwareSettings.FullChargeOnce.HasValue
            ? BatteryProtectionMode.Disabled
            : HardwareSettings.PreferredBatteryProtection;

    /// <summary>Разовая зарядка включена из меню, ограничение в EC уже снято.</summary>
    internal static void StartFullChargeOnce(BatteryProtectionMode returnMode)
    {
        HardwareSettings.PreferredBatteryProtection = returnMode;
        HardwareSettings.BatteryProtection = BatteryProtectionMode.Disabled;
        HardwareSettings.FullChargeOnce =
            SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online
                ? FullChargeOnceState.Charging
                : FullChargeOnceState.WaitingForCharger;
    }

    /// <summary>
    /// Возвращает ограничение, если во время разовой зарядки отключили кабель.
    /// Если команда не прошла, стадия остаётся прежней и попытку повторит
    /// следующее событие питания: на батарее они приходят регулярно.
    /// </summary>
    internal async Task CheckFullChargeOnceAsync(string trigger)
    {
        if (_disposed || !HardwareSettings.FullChargeOnce.HasValue)
            return;

        // Ждём, а не выходим: проверка после пробуждения держит семафор
        // несколько секунд, и отключение кабеля за это время терять нельзя.
        await _restoreLock.WaitAsync();
        try
        {
            await FinishFullChargeOnceIfUnpluggedAsync(trigger);
        }
        catch (Exception exception)
        {
            AppLog.Error($"Charge limit restore after one-time full charge failed ({trigger})", exception);
        }
        finally
        {
            _restoreLock.Release();
        }
    }

    // Вызывается только под _restoreLock.
    private async Task FinishFullChargeOnceIfUnpluggedAsync(string trigger)
    {
        if (HardwareSettings.FullChargeOnce is not { } state)
            return;

        var power = SystemInformation.PowerStatus.PowerLineStatus;
        if (power == PowerLineStatus.Online && state == FullChargeOnceState.WaitingForCharger)
            HardwareSettings.FullChargeOnce = FullChargeOnceState.Charging;
        if (power != PowerLineStatus.Offline || state != FullChargeOnceState.Charging)
            return;

        await Task.Delay(UnplugConfirmMilliseconds);
        // За это время человек мог выбрать другой режим или вернуть кабель.
        if (_disposed
            || SystemInformation.PowerStatus.PowerLineStatus != PowerLineStatus.Offline
            || HardwareSettings.FullChargeOnce != FullChargeOnceState.Charging
            || HardwareSettings.PreferredBatteryProtection is not { } returnMode)
            return;

        AppLog.Info($"One-time full charge ended ({trigger}), restoring {returnMode}");
        if (!await PrivilegedHardware.TryRunBatteryTaskSilentlyAsync(returnMode))
        {
            AppLog.Error($"Charge limit {returnMode} was not restored, the next power event will retry");
            return;
        }

        // Пока команда ждала очереди, в меню могли выбрать другой режим.
        // Наша запись легла поверх него, поэтому выбор применяется ещё раз.
        if (!HardwareSettings.FullChargeOnce.HasValue)
        {
            if (HardwareSettings.PreferredBatteryProtection is { } chosen && chosen != returnMode)
                await PrivilegedHardware.TryRunBatteryTaskSilentlyAsync(chosen);
            return;
        }

        HardwareSettings.BatteryProtection = returnMode;
        HardwareSettings.FullChargeOnce = null;
    }

    internal async Task RestoreAfterResumeAsync()
    {
        if (_disposed || HardwareSettings.PreferredBatteryProtection is null)
            return;

        // Восстановление идёт само по себе, без участия человека, поэтому оно
        // возможно только через фоновую задачу: показывать запрос UAC после
        // каждого открытия крышки нельзя.
        if (!PrivilegedHardware.AreTasksAvailable()
            || Interlocked.Exchange(ref _resumeCheckRunning, 1) != 0)
            return;

        // Семафор может держать конец разовой зарядки: его ждём, иначе сверка
        // порогов пропала бы как раз тогда, когда кабель отключили во сне.
        await _restoreLock.WaitAsync();
        try
        {
            for (var attempt = 0; attempt < CheckCount && !_disposed; attempt++)
            {
                await Task.Delay(CheckDelayMilliseconds);
                if (_disposed)
                    return;

                try
                {
                    // Кабель могли отключить, пока ноутбук спал.
                    await FinishFullChargeOnceIfUnpluggedAsync("resume");

                    if (ExpectedMode() is not { } mode)
                        return;
                    // Чтение занимает секунды: если режим за это время сменили
                    // в меню, прочитанное сравнивать уже не с чем.
                    if (await ReadThresholdsAsync() == BatteryProtectionController.Thresholds(mode)
                        || ExpectedMode() != mode)
                        continue;

                    AppLog.Info($"Charge thresholds were lost after resume, restoring {mode}");
                    if (await PrivilegedHardware.TryRunBatteryTaskSilentlyAsync(mode))
                        HardwareSettings.BatteryProtection = mode;
                }
                catch (Exception exception)
                {
                    AppLog.Error("Charge limit restore after resume failed", exception);
                }
            }
        }
        finally
        {
            _restoreLock.Release();
            Interlocked.Exchange(ref _resumeCheckRunning, 0);
        }
    }

    /// <summary>
    /// Пороги из EC; (null, null), если опрос не удался - тогда настройку
    /// имеет смысл применить заново, а не считать её уцелевшей.
    /// </summary>
    private static async Task<(int? Start, int? End)> ReadThresholdsAsync()
    {
        if (!await PrivilegedHardware.TryReadSensorsSilentlyAsync()
            || !HardwareSensorSnapshot.TryParse(HardwareSettings.SensorSnapshot, out var snapshot))
            return (null, null);

        return (snapshot.ChargeStart, snapshot.ChargeEnd);
    }

    public void Dispose()
    {
        // Семафор не освобождается: проход, который ещё идёт, вызовет Release.
        _disposed = true;
    }
}
