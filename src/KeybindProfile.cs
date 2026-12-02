using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

internal static class KeybindProfile
{
    public const string Extension = ".zero2profile";
    public const string Filter = "Zero 2 keybind profile (*" + Extension + ")|*" + Extension;
    private const string RootName = "zero2-keybind-profile";
    private const string Version = "1";

    public static void Save(string path, KeyBinding[] bindings)
    {
        if (!String.Equals(Path.GetExtension(path), Extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a filename ending in " + Extension + ".");
        if (bindings == null || bindings.Length != KeyboardLayout.Buttons.Length ||
            !Array.TrueForAll(bindings, KeyboardLayout.IsSupportedBinding))
            throw new InvalidDataException("A profile requires all 12 Zero 2 button assignments.");

        var document = new XDocument(new XElement(RootName, new XAttribute("version", Version),
            bindings.Select((binding, index) => new XElement("button",
                new XAttribute("name", KeyboardLayout.Buttons[index]),
                new XAttribute("usage", binding.Usage), new XAttribute("modifiers", binding.Modifiers)))));
        using (var stream = new MemoryStream())
        {
            document.Save(stream);
            AtomicFile.Write(path, stream.ToArray(), overwrite: true);
        }
    }

    public static KeyBinding[] Load(string path)
    {
        XElement root;
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 16384
        };
        try
        {
            using (var stream = File.OpenRead(path))
            using (var reader = XmlReader.Create(stream, settings))
                root = XDocument.Load(reader).Root;
        }
        catch (XmlException error)
        {
            throw new InvalidDataException("The keybind profile is damaged or has an invalid format.", error);
        }
        if (root == null || root.Name != RootName)
            throw new InvalidDataException("Choose a Zero 2 keybind profile.");
        if ((string)root.Attribute("version") != Version)
            throw new InvalidDataException("This keybind profile version is unsupported.");

        var bindings = new KeyBinding[KeyboardLayout.Buttons.Length];
        var seen = new bool[bindings.Length];
        foreach (XElement element in root.Elements())
        {
            string name = (string)element.Attribute("name");
            int index = Array.IndexOf(KeyboardLayout.Buttons, name);
            if (element.Name != "button" || index < 0 || seen[index] || element.HasElements)
                throw new InvalidDataException("The profile must list each Zero 2 button once.");

            byte usage, modifiers;
            if (!TryReadByte(element, "usage", out usage) || !TryReadByte(element, "modifiers", out modifiers))
                throw new InvalidDataException("Invalid key assignment for " + name + ".");
            var binding = new KeyBinding(usage, modifiers);
            if (!KeyboardLayout.IsSupportedBinding(binding))
                throw new InvalidDataException("Unsupported key or modifier for " + name + ".");
            bindings[index] = binding;
            seen[index] = true;
        }
        if (Array.IndexOf(seen, false) >= 0)
            throw new InvalidDataException("The profile must include all 12 Zero 2 buttons.");
        return bindings;
    }

    private static bool TryReadByte(XElement element, string name, out byte value)
    {
        return Byte.TryParse((string)element.Attribute(name), NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
