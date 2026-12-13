namespace HonorPCHelper;

/// <summary>
/// Клавиша F8: выключение камеры.
///
/// Прошивка по нажатию только шлёт событие OemWMIEvent 0x288 - саму камеру она
/// не трогает. Honor PC Manager по этому событию переключал значение
/// <see cref="CameraMuteController"/>; без него клавиша мертва.
///
/// Ветка реестра принадлежит администраторам, поэтому первое нажатие идёт
/// через привилегированную задачу - она выдаёт текущему пользователю право
/// записи. Дальше значение пишется прямо отсюда, и клавиша отрабатывает сразу.
/// </summary>
internal sealed class CameraMuteService
{
    private readonly Lock _gate = new();
    private bool _accessRequested;

    /// <summary>
    /// Переключает камеру и возвращает новое состояние: true - выключена.
    /// null - переключить не удалось, причина уже в журнале.
    /// </summary>
    internal bool? Toggle()
    {
        lock (_gate)
        {
            var target = !CameraMuteController.IsCameraOff();
            if (!Apply(target))
                return null;

            // Драйвер может игнорировать CameraStatus даже после успешной записи.
            AppLog.Info($"Camera {(target ? "off" : "on")} requested by Fn key");
            return target;
        }
    }

    private bool Apply(bool off)
    {
        if (CameraMuteController.TrySetCameraOff(off))
            return true;

        try
        {
            // Права ещё не выданы. Сначала выдаём их: запуск задачи стоит секунд,
            // и платить эту цену на каждом нажатии незачем - после выдачи значение
            // пишется прямо отсюда.
            if (GrantAccessOnce(Elevation.Interactive) && CameraMuteController.TrySetCameraOff(off))
                return true;

            // Выдать права не удалось - остаётся длинный путь: значение пишет
            // сама привилегированная задача.
            if (PrivilegedHardware.TryRunCameraTask(off))
                return true;
        }
        catch (Exception exception)
        {
            // В том числе отказ от запроса UAC - клавиша тогда просто не сработала.
            AppLog.Error("Could not switch the camera", exception);
            return false;
        }

        AppLog.Error("Could not switch the camera");
        return false;
    }

    /// <summary>
    /// Один раз за сеанс просит привилегированную задачу выдать текущему
    /// пользователю право записи. Повторные попытки не делаются: если задача
    /// недоступна, она недоступна и для следующего нажатия.
    /// </summary>
    private bool GrantAccessOnce(Elevation elevation)
    {
        if (_accessRequested)
            return false;
        _accessRequested = true;

        if (!PrivilegedHardware.TryRunGrantCameraAccessTask(elevation))
            return false;

        AppLog.Info("Camera switch write access granted");
        return true;
    }
}
