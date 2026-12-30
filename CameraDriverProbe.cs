using System.Security;
using System.Text;
using Microsoft.Win32;

namespace HonorPCHelper;

/// <summary>
/// Умеет ли драйвер камеры гасить кадры по <c>CameraStatus</c>.
///
/// Наличие самой ветки реестра ничего не доказывает: её не создаёт ни один INF,
/// а прежние версии приложения заводили её сами и на неподходящей камере
/// сообщали "Камера выключена", пока та продолжала снимать. Поэтому проверяется
/// тот, кто значение читает: из регистрации камеры берётся цепочка Device MFT,
/// по CLSID находится библиотека, и в ней ищется путь этой ветки.
/// Снято с ZQC-P: SonixDeviceMFT.dll, строка SOFTWARE\HONOR\ASvidDMFT\Settings.
/// </summary>
internal static class CameraDriverProbe
{
    private const string Marker = @"HONOR\ASvidDMFT";
    private const string DeviceClassesPath = @"SYSTEM\CurrentControlSet\Control\DeviceClasses";
    private const int ChunkSize = 1024 * 1024;

    // KSCATEGORY_VIDEO_CAMERA, KSCATEGORY_SENSOR_CAMERA, KSCATEGORY_CAPTURE, KSCATEGORY_VIDEO:
    // под какими категориями зарегистрирована камера, решает её драйвер.
    private static readonly string[] CameraCategories =
    [
        "{e5323777-f976-4f5b-9b55-b94699c46e44}",
        "{24e552d7-6523-47f7-a647-d3465bf1f5ca}",
        "{65e8773d-8f56-11d0-a3b9-00a0c9223196}",
        "{6994ad05-93ef-11d0-a3cc-00a0c9223196}"
    ];

    private static readonly Lock Gate = new();
    private static bool _supported;

    /// <summary>
    /// Первый вызов читает библиотеку драйвера (десятки мегабайт), поэтому
    /// не для UI-потока. Запоминается только положительный ответ: драйвер
    /// камеры могли поставить уже после запуска приложения.
    /// </summary>
    internal static bool IsSwitchSupported()
    {
        lock (Gate)
        {
            if (_supported)
                return true;

            var libraries = FindDeviceMftLibraries();
            foreach (var library in libraries)
            {
                try
                {
                    if (!ContainsMarker(library))
                        continue;
                    _supported = true;
                    return true;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    AppLog.Error($"Could not inspect the camera driver library {library}", exception);
                }
            }

            AppLog.Info("The camera driver does not read the HONOR camera switch; Device MFT libraries: "
                + (libraries.Count > 0 ? string.Join(", ", libraries) : "none"));
            return false;
        }
    }

    private static List<string> FindDeviceMftLibraries()
    {
        var libraries = new List<string>();
        try
        {
            foreach (var category in CameraCategories)
            {
                using var root = TryOpen(Registry.LocalMachine, $@"{DeviceClassesPath}\{category}");
                foreach (var device in root?.GetSubKeyNames() ?? [])
                {
                    using var deviceKey = TryOpen(root!, device);
                    foreach (var reference in deviceKey?.GetSubKeyNames() ?? [])
                    {
                        using var parameters = TryOpen(deviceKey!, $@"{reference}\Device Parameters");
                        foreach (var clsid in ReadClsids(parameters))
                        {
                            if (LibraryPath(clsid) is { } path
                                && !libraries.Contains(path, StringComparer.OrdinalIgnoreCase))
                                libraries.Add(path);
                        }
                    }
                }
            }
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not enumerate camera Device MFTs", exception);
        }
        return libraries;
    }

    /// <summary>
    /// Рядом с устройствами лежит служебный раздел Properties, закрытый для
    /// обычного пользователя. Отказ на нём не должен обрывать весь поиск.
    /// </summary>
    private static RegistryKey? TryOpen(RegistryKey parent, string name)
    {
        try
        {
            return parent.OpenSubKey(name);
        }
        catch (SecurityException)
        {
            return null;
        }
    }

    private static IEnumerable<string> ReadClsids(RegistryKey? parameters)
    {
        // Старые драйверы записывают один CLSID, новые - цепочку.
        foreach (var name in new[] { "CameraDeviceMftCLSIDChain", "CameraDeviceMftClsid" })
        {
            var values = parameters?.GetValue(name) switch
            {
                string[] chain => chain,
                string single => [single],
                _ => []
            };
            foreach (var value in values)
            {
                if (Guid.TryParse(value, out var clsid))
                    yield return clsid.ToString("B");
            }
        }
    }

    private static string? LibraryPath(string clsid)
    {
        // У платформенного MFT самой Windows библиотеки здесь нет.
        using var key = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Classes\CLSID\{clsid}\InprocServer32");
        var path = (key?.GetValue(null) as string)?.Trim('"', ' ');
        return !string.IsNullOrEmpty(path) && File.Exists(path) ? Path.GetFullPath(path) : null;
    }

    internal static bool ContainsMarker(string path)
    {
        // Имена веток реестра к регистру не чувствительны, и другая сборка
        // драйвера может писать, например, Honor вместо HONOR.
        var marker = Marker.ToLowerInvariant();
        var wide = Encoding.Unicode.GetBytes(marker);
        var narrow = Encoding.ASCII.GetBytes(marker);
        // Хвост прошлого куска остаётся в начале буфера: строка может лечь на границу.
        var overlap = wide.Length - 1;
        var buffer = new byte[ChunkSize + overlap];
        var kept = 0;

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        int read;
        while ((read = stream.Read(buffer, kept, ChunkSize)) > 0)
        {
            var window = buffer.AsSpan(0, kept + read);
            foreach (ref var value in window[kept..])
            {
                if (value is >= (byte)'A' and <= (byte)'Z')
                    value += 'a' - 'A';
            }
            if (window.IndexOf(wide) >= 0 || window.IndexOf(narrow) >= 0)
                return true;

            kept = Math.Min(overlap, window.Length);
            window[^kept..].CopyTo(buffer);
        }
        return false;
    }
}
