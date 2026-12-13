using System.Runtime.InteropServices;

namespace HonorPCHelper;

/// <summary>F7/F8/F12 use the firmware event subscription. F10/F11 are
/// ordinary Windows keys and are registered only on an explicit mapping.</summary>
internal sealed partial class KeyRouter(nint window, Action<KeyAction> invoke) : IDisposable
{
    private KeyBindings _bindings = new();
    private readonly HashSet<int> _owned = [];

    internal void Configure(KeyBindings bindings)
    {
        var added = new List<int>();
        foreach (var key in new[] { 10, 11 })
        {
            if (ActionFor(bindings, key) == KeyAction.None || _owned.Contains(key))
                continue;
            if (!RegisterHotKey(window, key, 0x4000, (uint)Keys.F1 + (uint)key - 1))
            {
                foreach (var id in added)
                    UnregisterHotKey(window, id);
                throw new InvalidOperationException(L.T($"Не удалось назначить F{key}. Клавиша уже используется.",
                    $"Could not register F{key}. The key is already in use.", $"无法注册 F{key}，按键已被占用。"));
            }
            added.Add(key);
        }

        foreach (var key in _owned.ToArray())
        {
            if (ActionFor(bindings, key) != KeyAction.None)
                continue;
            UnregisterHotKey(window, key);
            _owned.Remove(key);
        }
        _owned.UnionWith(added);
        _bindings = bindings;
    }

    private static KeyAction ActionFor(KeyBindings bindings, int key) => key switch
    {
        7 => bindings.F7,
        8 => bindings.F8,
        10 => bindings.F10,
        11 => bindings.F11,
        12 => bindings.F12,
        _ => KeyAction.None
    };

    internal void Press(int key) => invoke(ActionFor(_bindings, key));

    public void Dispose()
    {
        foreach (var key in _owned)
            UnregisterHotKey(window, key);
        _owned.Clear();
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint virtualKey);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(nint hwnd, int id);
}
