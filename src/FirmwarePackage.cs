using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;

internal sealed class FirmwarePackage
{
    private const int HeaderSize = 28;
    private const int MaxInput = 16 * 1024 * 1024;
    private const int MaxDat = 256 * 1024;

    private sealed class Revision
    {
        public readonly int Version, Length, MainMap, RadioMap, RadioInitialData;
        public readonly string StockHash;

        public Revision(int version, int length, string stockHash, int mainMap, int radioMap = 0, int radioInitialData = 0)
        {
            Version = version;
            Length = length;
            StockHash = stockHash;
            MainMap = mainMap;
            RadioMap = radioMap;
            RadioInitialData = radioInitialData;
        }
    }

    private static readonly Revision[] Revisions =
    {
        new Revision(103, 50716,  "cfb9bcd33f4eb238e0f6b63cf98b027d5450bd4a39f14a3ae6680b9e28836598", 0xacac),
        new Revision(104, 50716,  "618f76b160a28e4dfea44f2afa825cce67090dcf470fac7660501aa615832066", 0xae24),
        new Revision(105, 51228,  "63847c12bad8d22e1829cab4dcbda2a75bc492f07b4c186aadf370d1e8f40f82", 0xb010),
        new Revision(106, 123960, "a5aba21c926ed3fe9df009e297ef9db15e3e070ca6e3ede139754597734f0dfb", 0xb054, 0x1033b, 0x117e0),
        new Revision(108, 124472, "43a313564ac1125df1de9c5b47c393fb5ebfc4d9ff70790e519fb72e609da808", 0xaf6c, 0x103a7, 0x1184c)
    };

    private readonly Revision revision;
    private readonly byte[] stock;

    public string Version { get { return FormatVersion(revision.Version); } }
    public int VersionCode { get { return revision.Version; } }
    public string VersionLabel { get { return "v" + Version; } }
    public string ImageLayout { get { return revision.RadioMap == 0 ? "GD32" : "GD32 + Yichip"; } }
    public bool RequiresGd32Target { get { return revision.RadioMap == 0; } }
    public string StockHash { get { return revision.StockHash; } }
    public bool SupportsUsbFlash { get { return MapperBuild.SupportsUsbTarget(revision.Version); } }
    public bool SupportsModifiers { get { return revision.Version == 106 || (revision.Version == 108 && SupportsUsbFlash); } }

    public static string FormatVersion(int version)
    {
        return String.Format("{0}.{1:00}", version / 100, version % 100);
    }

    public static bool IsKnownVersion(int version)
    {
        return Array.Exists(Revisions, revision => revision.Version == version);
    }

    private FirmwarePackage(byte[] bytes)
    {
        string digest;
        using (var sha256 = SHA256.Create())
            digest = BitConverter.ToString(sha256.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();

        revision = Array.Find(Revisions, candidate => candidate.Length == bytes.Length && candidate.StockHash == digest);
        if (revision == null)
            throw new InvalidDataException("Unrecognized stock image. Select an original Zero 2 v1.03, v1.04, v1.05, v1.06 or v1.08 package.");
        stock = bytes;
    }

    public static FirmwarePackage Load(string path)
    {
        using (var input = File.OpenRead(path))
        {
            if (input.Length > MaxInput)
                throw new InvalidDataException("The selected firmware package is too large.");

            if (String.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase))
            {
                using (var archive = new ZipArchive(input, ZipArchiveMode.Read))
                {
                    var entries = archive.Entries.Where(entry =>
                        String.Equals(Path.GetExtension(entry.Name), ".dat", StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (entries.Length != 1)
                        throw new InvalidDataException("The ZIP must contain a single stock firmware .dat file.");

                    using (var firmware = entries[0].Open())
                        return new FirmwarePackage(ReadFirmware(firmware, entries[0].Length));
                }
            }

            return new FirmwarePackage(ReadFirmware(input, input.Length));
        }
    }

    public static FirmwarePackage ReadDownloadedStock(Stream input, int version)
    {
        Revision expected = Array.Find(Revisions, revision => revision.Version == version);
        if (expected == null)
            throw new InvalidDataException("Unknown stock firmware version.");

        var package = new FirmwarePackage(ReadFirmware(input, expected.Length));
        if (package.VersionCode != version)
            throw new InvalidDataException("The downloaded stock firmware is for a different version.");
        return package;
    }

    public byte[] CreateImage(KeyBinding[] bindings)
    {
        if (bindings == null || bindings.Length != KeyboardLayout.Factory.Length ||
            !Array.TrueForAll(bindings, KeyboardLayout.IsSupportedBinding))
            throw new ArgumentException("The layout must contain twelve supported key assignments.", "bindings");
        bool chords = Array.Exists(bindings, binding => binding.Modifiers != 0);
        if (chords && !SupportsModifiers)
            throw new InvalidDataException("Modifier combinations require stock Zero 2 " + MapperBuild.ModifierFirmware + " firmware.");
        if (KeyboardLayout.CountChanges(bindings) == 0)
            return (byte[])stock.Clone();

        var image = (byte[])stock.Clone();
        int offset = PatchSection(image, 0, revision.MainMap, false, bindings, chords);
        if (revision.RadioMap != 0)
            offset = PatchSection(image, offset, revision.RadioMap, true, bindings, chords);
        if (offset != image.Length)
            throw new InvalidDataException("The firmware package contains an unexpected section.");
        return image;
    }

    public KeyBinding[] ReadUsbRemap(string path)
    {
        if (!SupportsUsbFlash)
            throw new InvalidDataException("USB flashing requires stock Zero 2 " + MapperBuild.UsbTargetFirmware + " firmware.");
        byte[] image;
        using (var stream = File.OpenRead(path))
            image = ReadFirmware(stream, stream.Length);
        if (image.Length != revision.Length || !image.Take(HeaderSize).SequenceEqual(stock.Take(HeaderSize)))
            throw new InvalidDataException("This remap does not match the stock Zero 2 v" + Version + " package.");

        int length = BitConverter.ToInt32(stock, 8);
        var plain = new byte[length];
        FirmwareCodec.Transform(image, HeaderSize, plain, 0, length, false, false);
        var bindings = new KeyBinding[KeyboardLayout.Factory.Length];
        for (int i = 0; i < bindings.Length; i++)
        {
            byte modifiers = SupportsModifiers ? ChordPatch.ReadGd32Modifiers(plain, revision.Version, i) : (byte)0;
            bindings[i] = new KeyBinding(plain[revision.MainMap + i], modifiers);
        }
        if (!Array.TrueForAll(bindings, KeyboardLayout.IsSupportedBinding) ||
            !image.SequenceEqual(CreateImage(bindings)))
            throw new InvalidDataException("This file contains changes outside the supported v" + Version + " keyboard layout.");
        return bindings;
    }

    private int PatchSection(byte[] image, int header, int table, bool radio, KeyBinding[] bindings, bool chords)
    {
        int length = BitConverter.ToInt32(image, header + 8);
        int payload = header + HeaderSize;
        if (BitConverter.ToInt32(image, header) != revision.Version ||
            BitConverter.ToInt32(image, header + 4) != (radio ? 0x01018000 : 0x08003400) ||
            BitConverter.ToInt32(image, header + 12) != (radio ? 0x9018 : 0) ||
            length <= 0 || length % 512 != 0 || payload + length > image.Length)
            throw new InvalidDataException("Unexpected firmware section header.");

        var plain = new byte[length];
        FirmwareCodec.Transform(image, payload, plain, 0, length, radio, false);
        for (int i = 0; i < bindings.Length; i++)
        {
            if (plain[table + i] != KeyboardLayout.Factory[i])
                throw new InvalidDataException("The factory keyboard table does not match.");
            plain[table + i] = bindings[i].Usage;
        }

        if (radio)
        {
            YichipInitialData.Patch(plain, revision.RadioInitialData, bindings);
            if (chords)
                ChordPatch.PatchYichip(plain, revision.Version, bindings);
        }
        else if (chords)
        {
            ChordPatch.PatchGd32(plain, revision.Version, bindings);
        }

        FirmwareCodec.Transform(plain, 0, image, payload, length, radio, true);
        var verified = new byte[length];
        FirmwareCodec.Transform(image, payload, verified, 0, length, radio, false);
        if (!plain.SequenceEqual(verified))
            throw new InvalidDataException("The exported section failed verification.");
        return payload + length;
    }

    private static byte[] ReadFirmware(Stream input, long length)
    {
        if (length <= 0 || length > MaxDat)
            throw new InvalidDataException("Unexpected firmware image size.");
        var data = new byte[(int)length];
        int filled = 0;
        while (filled < data.Length)
        {
            int count = input.Read(data, filled, data.Length - filled);
            if (count == 0)
                throw new InvalidDataException("The firmware file is incomplete.");
            filled += count;
        }
        if (input.ReadByte() != -1)
            throw new InvalidDataException("Unexpected data after the firmware image.");
        return data;
    }
}
