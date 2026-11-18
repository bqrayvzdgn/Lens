namespace Lens.Core.Input;

/// <summary>Values match the Win32 MOD_* flags used by RegisterHotKey.</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 0x1,
    Control = 0x2,
    Shift = 0x4,
    Windows = 0x8,
}

/// <summary>A parsed shortcut such as "Ctrl+Shift+F9". The key is a name; the app maps it to a virtual key.</summary>
public readonly record struct HotkeyGesture(HotkeyModifiers Modifiers, string Key)
{
    /// <summary>Ctrl+Alt is AltGr on Turkish-Q and other layouts, so it would steal typed characters (AltGr+T = ₺).</summary>
    public bool UsesAltGr => Modifiers.HasFlag(HotkeyModifiers.Control) && Modifiers.HasFlag(HotkeyModifiers.Alt);

    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
        {
            return false;
        }

        var modifiers = HotkeyModifiers.None;
        foreach (var part in parts[..^1])
        {
            var modifier = part.ToUpperInvariant() switch
            {
                "CTRL" or "CONTROL" => HotkeyModifiers.Control,
                "SHIFT" => HotkeyModifiers.Shift,
                "ALT" => HotkeyModifiers.Alt,
                "WIN" or "WINDOWS" => HotkeyModifiers.Windows,
                _ => HotkeyModifiers.None,
            };

            if (modifier == HotkeyModifiers.None || modifiers.HasFlag(modifier))
            {
                return false;
            }

            modifiers |= modifier;
        }

        gesture = new HotkeyGesture(modifiers, parts[^1]);
        return true;
    }

    public override string ToString()
    {
        var names = new List<string>(5);
        if (Modifiers.HasFlag(HotkeyModifiers.Control))
        {
            names.Add("Ctrl");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Shift))
        {
            names.Add("Shift");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Alt))
        {
            names.Add("Alt");
        }

        if (Modifiers.HasFlag(HotkeyModifiers.Windows))
        {
            names.Add("Win");
        }

        names.Add(Key);
        return string.Join('+', names);
    }
}
