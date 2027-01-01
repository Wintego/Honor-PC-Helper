using System.ComponentModel;

namespace HonorPCHelper;

internal enum DiscreteGpuMode
{
    /// <summary>Приложение карту не выключает - умолчание.</summary>
    Both,
    IntegratedOnly,
    /// <summary>От батареи - только встроенная, от сети - обе.</summary>
    ByPowerSource
}

/// <summary>
/// Экспериментальное отключение дискретной видеокарты NVIDIA, пока она не нужна.
///
/// Карта выключается только после 30 секунд простоя и только если всё
/// изображение выводит Intel. Опрос идёт лишь пока ждём простоя; поводом
/// для прохода служат смена питания или дисплеев, пробуждение и выбор в меню.
///
/// Пока карта выключена приложением, на диске лежит флаг. С ним карта
/// включается обратно при выходе, а если приложение упало или система
/// выключилась, - при следующем запуске.
/// </summary>
internal sealed class DiscreteGpuService : IDisposable
{
    private static readonly TimeSpan IdleRequired = TimeSpan.FromSeconds(30);
    // Каждое чтение - запуск привилегированного экземпляра, поэтому не чаще
    // раза в 10 секунд. За 30 секунд простоя набирается четыре чтения.
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(10);
    // Карту может держать приложение, которое не закрывают часами. Дальше
    // не ждём: новый проход начнётся при смене дисплеев, питания или пробуждении.
    private static readonly TimeSpan WaitLimit = TimeSpan.FromMinutes(10);
    // Выход не ждёт дольше: задача берёт команду до 10 секунд и опрашивает карту до 5.
    private static readonly TimeSpan ExitWait = TimeSpan.FromSeconds(20);
    // Отключение зарядки приходит двумя-тремя StatusChange подряд: пауза перед
    // проходом даёт следующему событию отменить предыдущее до запуска задачи.
    private static readonly TimeSpan DebounceDelay = TimeSpan.FromSeconds(2);

    private static readonly string RestoreFlagPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HonorPCHelper",
        "dgpu-restore.flag");

    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenSource? _pending;
    private volatile bool _disposed;
    private volatile bool _suspended;

    private static bool RestorePending => File.Exists(RestoreFlagPath);

    /// <summary>
    /// Запуск приложения: вернуть карту, если её оставила выключенной прошлая
    /// сессия, и узнать, поддерживает ли прошивка переключение, - от этого
    /// зависит, будет ли пункт в меню.
    /// </summary>
    internal async Task StartAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed)
                return;

            if (RestorePending)
            {
                AppLog.Info("Discrete GPU: restore flag left by the previous session");
                try
                {
                    await RestoreAsync("startup", Elevation.UnlessDeclined).ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    // Флаг остаётся: карту вернут выход или следующий проход.
                    AppLog.Error("Discrete GPU restore on startup failed", exception);
                }
            }

            if (await Task.Run(() => PrivilegedHardware.TryReadDiscreteGpu(Elevation.UnlessDeclined))
                    .ConfigureAwait(false) is { } status)
                HardwareSettings.DiscreteGpuSupported = status.HotSwitchSupported;
        }
        catch (Exception exception)
        {
            AppLog.Error("Discrete GPU startup check failed", exception);
        }
        finally
        {
            _gate.Release();
        }

        Request("startup");
    }

    /// <summary>
    /// Новый проход. Прежний, если он ещё ждёт простоя, отменяется: решение
    /// принимается по новому поводу заново.
    /// </summary>
    internal void Request(string trigger, Elevation elevation = Elevation.Never)
    {
        if (_disposed || (HardwareSettings.DiscreteGpuSupported != true && !RestorePending))
            return;

        var cancellation = new CancellationTokenSource();
        Interlocked.Exchange(ref _pending, cancellation)?.Cancel();
        // Вне контекста UI: выход ждёт этот проход в потоке интерфейса.
        _ = Task.Run(() => RunAsync(trigger, elevation, cancellation.Token));
    }

    /// <summary>Перед сном: ожидание простоя после пробуждения начнётся заново.</summary>
    internal void Suspend()
    {
        _suspended = true;
        Cancel();
    }

    internal void Resume() => _suspended = false;

    // После отключения монитора ожидание простоя могло уже завершиться.
    // Повторяем обычную проверку с задержкой, без запроса UAC.
    internal void OnDisplayChanged()
    {
        if (!_disposed && !_suspended && HardwareSettings.DiscreteGpuSupported == true
            && !RestorePending && !KeepDiscreteOn(HardwareSettings.DiscreteGpuMode))
            Request("display");
    }

    private void Cancel() => Interlocked.Exchange(ref _pending, null)?.Cancel();

    /// <summary>
    /// Включился HUNTER, а карта выключена приложением. Режим меняет
    /// PC Manager, и узнаём мы об этом только из опроса датчиков.
    /// </summary>
    internal void OnPerformanceModeRead()
    {
        if (HardwareSettings.HunterModeActive && RestorePending)
            Request("hunter");
    }

    /// <summary>
    /// Нужна ли карта сейчас. HUNTER работает на обеих картах, поэтому
    /// в нём встроенная одна не остаётся ни в каком режиме.
    /// </summary>
    private static bool KeepDiscreteOn(DiscreteGpuMode mode)
    {
        if (HardwareSettings.HunterModeActive)
            return true;

        return mode switch
        {
            DiscreteGpuMode.IntegratedOnly => false,
            DiscreteGpuMode.ByPowerSource =>
                SystemInformation.PowerStatus.PowerLineStatus != PowerLineStatus.Offline,
            _ => true
        };
    }

    private async Task RunAsync(string trigger, Elevation elevation, CancellationToken token)
    {
        try
        {
            await Task.Delay(DebounceDelay, token).ConfigureAwait(false);
            await _gate.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            token.ThrowIfCancellationRequested();
            if (trigger == "display")
            {
                if (_suspended || RestorePending || KeepDiscreteOn(HardwareSettings.DiscreteGpuMode))
                    return;
                AppLog.Info("Discrete GPU: checking outputs after display change");
            }
            await ApplyAsync(trigger, elevation, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            AppLog.Info($"Discrete GPU: pass cancelled ({trigger})");
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 1223)
        {
            AppLog.Info($"Discrete GPU: elevation declined ({trigger})");
        }
        catch (Exception exception)
        {
            AppLog.Error($"Discrete GPU switching failed ({trigger})", exception);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task ApplyAsync(string trigger, Elevation elevation, CancellationToken token)
    {
        var mode = HardwareSettings.DiscreteGpuMode;
        if (KeepDiscreteOn(mode))
        {
            if (RestorePending)
            {
                await RestoreAsync(trigger, elevation).ConfigureAwait(false);
                return;
            }

            // В режиме Both карту, выключенную не нами, не трогаем: так решил
            // человек или PC Manager. Остальные режимы ею управляют.
            if (mode == DiscreteGpuMode.Both)
                return;

            if (await ReadAsync(elevation).ConfigureAwait(false) is { HotSwitchSupported: true, IsOff: true })
            {
                AppLog.Info($"Discrete GPU: off while it should be on, turning on ({trigger}, {mode})");
                await SwitchAsync(true, Elevation.Never).ConfigureAwait(false);
            }
            return;
        }

        AppLog.Info($"Discrete GPU: waiting for idle to turn off ({trigger}, {mode})");
        var started = DateTime.UtcNow;
        DateTime? idleSince = null;
        int? lastState = -1;
        string? lastOutputs = null;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            // HUNTER мог включиться, пока ждали: смену питания и меню отменяют
            // проход сами, а этот режим видно только здесь.
            if (KeepDiscreteOn(HardwareSettings.DiscreteGpuMode))
            {
                AppLog.Info("Discrete GPU: no longer needs to be off, stop waiting");
                return;
            }

            if (DateTime.UtcNow - started > WaitLimit)
            {
                AppLog.Info($"Discrete GPU: not idle for {WaitLimit.TotalMinutes:0} minutes, giving up until the next trigger");
                return;
            }

            // Выходы проверяются до чтения прошивки: это дешевле, чем запуск
            // привилегированного экземпляра, а при мониторе на NVIDIA читать незачем.
            if (!DiscreteGpuController.OutputsOnIntegrated(out var outputs))
            {
                if (outputs != lastOutputs)
                    AppLog.Info($"Discrete GPU: waiting, display outputs not all on Intel ({outputs})");
                lastOutputs = outputs;
                idleSince = null;
            }
            else
            {
                lastOutputs = null;
                if (await ReadAsync(elevation).ConfigureAwait(false) is not { } status)
                {
                    AppLog.Info("Discrete GPU: state could not be read, stop waiting");
                    return;
                }
                // UAC допустим только на первом чтении: дальше задача уже есть или человек отказал.
                elevation = Elevation.Never;

                if (!status.HotSwitchSupported)
                    return;

                if (status.State != lastState)
                    AppLog.Info($"Discrete GPU: state {DiscreteGpuStatus.Describe(status.State)}");
                lastState = status.State;

                if (status.IsOff)
                    return;

                if (status.State == DiscreteGpuStatus.Idle)
                {
                    idleSince ??= DateTime.UtcNow;
                    if (DateTime.UtcNow - idleSince >= IdleRequired)
                    {
                        token.ThrowIfCancellationRequested();
                        if (KeepDiscreteOn(HardwareSettings.DiscreteGpuMode))
                            return;
                        await TurnOffAsync(trigger).ConfigureAwait(false);
                        return;
                    }
                }
                else
                {
                    idleSince = null;
                }
            }

            await Task.Delay(PollInterval, token).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Флаг пишется до команды: если приложение упадёт посреди переключения,
    /// следующий запуск всё равно вернёт карту.
    /// </summary>
    private async Task TurnOffAsync(string trigger)
    {
        AppLog.Info($"Discrete GPU: idle for {IdleRequired.TotalSeconds:0} s, turning off ({trigger})");
        Directory.CreateDirectory(Path.GetDirectoryName(RestoreFlagPath)!);
        await File.WriteAllTextAsync(RestoreFlagPath, DateTime.Now.ToString("O")).ConfigureAwait(false);

        var after = await SwitchAsync(false, Elevation.Never).ConfigureAwait(false);
        if (after is { IsOn: true })
        {
            // Карта занялась в последний момент или откатилась после неудачи.
            DeleteRestoreFlag();
            AppLog.Info("Discrete GPU: stayed on");
        }
        else if (after is { IsOff: true })
        {
            AppLog.Info("Discrete GPU: off, restore flag kept");
        }
        else
        {
            AppLog.Info($"Discrete GPU: state after switching {DiscreteGpuStatus.Describe(after?.State)}, restore flag kept");
        }
    }

    private async Task RestoreAsync(string trigger, Elevation elevation)
    {
        AppLog.Info($"Discrete GPU: turning back on ({trigger})");
        var after = await SwitchAsync(true, elevation).ConfigureAwait(false);
        if (after is { IsOn: true })
        {
            DeleteRestoreFlag();
            AppLog.Info("Discrete GPU: back on, restore flag removed");
        }
        else
        {
            AppLog.Info($"Discrete GPU: state after turning on {DiscreteGpuStatus.Describe(after?.State)}, restore flag kept");
        }
    }

    private static Task<DiscreteGpuStatus?> ReadAsync(Elevation elevation)
        => Task.Run(() => PrivilegedHardware.TryReadDiscreteGpu(elevation));

    private static Task<DiscreteGpuStatus?> SwitchAsync(bool enable, Elevation elevation)
        => Task.Run(() => PrivilegedHardware.TrySwitchDiscreteGpu(enable, elevation));

    private static void DeleteRestoreFlag()
    {
        try
        {
            File.Delete(RestoreFlagPath);
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not delete the discrete GPU restore flag", exception);
        }
    }

    /// <summary>
    /// Выход из приложения: карта, выключенная им, включается обратно.
    /// Вызывается из потока интерфейса и ждёт синхронно - после выхода
    /// вернуть её будет некому до следующего запуска.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Cancel();
        // Проход мог быть посреди команды: дожидаемся её, чтобы не включать
        // карту одновременно с выключением.
        var entered = _gate.Wait(ExitWait);
        try
        {
            if (!RestorePending)
                return;

            AppLog.Info("Discrete GPU: turning back on before exit");
            if (PrivilegedHardware.TrySwitchDiscreteGpu(true, Elevation.Never) is { IsOn: true })
                DeleteRestoreFlag();
            else
                AppLog.Info("Discrete GPU: could not confirm it is on, restore flag kept for the next start");
        }
        catch (Exception exception)
        {
            AppLog.Error("Discrete GPU restore on exit failed", exception);
        }
        finally
        {
            if (entered)
                _gate.Release();
        }
    }
}
