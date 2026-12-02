using System.Collections.Generic;
using System.Linq;

internal struct KeyBinding
{
    public readonly byte Usage;
    public readonly byte Modifiers;

    public KeyBinding(byte usage, byte modifiers = 0)
    {
        Usage = usage;
        Modifiers = modifiers;
    }
}

internal sealed class KeyChoice
{
    public string Name { get; private set; }
    public byte Usage { get; private set; }

    public KeyChoice(string name, int usage)
    {
        Name = name;
        Usage = (byte)usage;
    }

    public override string ToString()
    {
        return Name;
    }
}

internal static class KeyboardLayout
{
    // Firmware order is shared by the GD32 table and the Yichip report builder.
    public static readonly byte[] Factory = { 0x06, 0x07, 0x08, 0x09, 0x11, 0x12, 0x0A, 0x0D, 0x0B, 0x0C, 0x0E, 0x10 };
    public static readonly string[] Buttons =
    {
        "D-pad Up", "D-pad Down", "D-pad Left", "D-pad Right",
        "Select", "Start", "A", "B", "X", "Y", "L", "R"
    };
    public static readonly KeyChoice[] Choices = CreateChoices();
    public static readonly string[] ModifierNames = { "Ctrl", "Shift", "Alt", "Win/⌘" };
    public const byte CommandModifier = 0x08;
    public const byte SupportedModifiers = 0x0f;
    public static readonly KeyBinding[] FactoryBindings = Factory.Select(usage => new KeyBinding(usage)).ToArray();

    public static bool IsSupported(byte usage)
    {
        return System.Array.Exists(Choices, key => key.Usage == usage);
    }

    public static bool IsSupportedBinding(KeyBinding binding)
    {
        return IsSupported(binding.Usage) && (binding.Modifiers & ~SupportedModifiers) == 0;
    }

    public static bool IsFactory(KeyBinding binding, int index)
    {
        return binding.Usage == Factory[index] && binding.Modifiers == 0;
    }

    public static int CountChanges(KeyBinding[] bindings)
    {
        return bindings.Where((binding, index) => !IsFactory(binding, index)).Count();
    }

    private static KeyChoice[] CreateChoices()
    {
        var keys = new List<KeyChoice> { new KeyChoice("Disabled", 0) };
        Add(keys, 0x28, "Enter", "Escape", "Backspace", "Tab", "Space");
        Add(keys, 0x49, "Insert", "Home", "Page Up", "Delete", "End", "Page Down",
            "Right Arrow", "Left Arrow", "Down Arrow", "Up Arrow");
        for (int i = 0; i < 26; i++)
            keys.Add(new KeyChoice(((char)('A' + i)).ToString(), 0x04 + i));
        Add(keys, 0x1E, "1", "2", "3", "4", "5", "6", "7", "8", "9", "0");
        Add(keys, 0x2D, "-  Minus", "=  Equals", "[  Left Bracket", "]  Right Bracket", "\\  Backslash");
        Add(keys, 0x33, ";  Semicolon", "'  Apostrophe", "`  Grave", ",  Comma", ".  Period", "/  Slash", "Caps Lock");
        for (int i = 1; i <= 12; i++)
            keys.Add(new KeyChoice("F" + i, 0x39 + i));
        Add(keys, 0x46, "Print Screen", "Scroll Lock", "Pause");
        Add(keys, 0x53, "Num Lock", "Keypad /", "Keypad *", "Keypad -", "Keypad +", "Keypad Enter",
            "Keypad 1", "Keypad 2", "Keypad 3", "Keypad 4", "Keypad 5", "Keypad 6",
            "Keypad 7", "Keypad 8", "Keypad 9", "Keypad 0", "Keypad .");
        return keys.ToArray();
    }

    private static void Add(List<KeyChoice> keys, int firstUsage, params string[] names)
    {
        for (int i = 0; i < names.Length; i++)
            keys.Add(new KeyChoice(names[i], firstUsage + i));
    }
}
