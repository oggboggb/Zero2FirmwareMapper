using System;
using System.IO;
using System.Linq;

internal static class ChordPatch
{
    private const int Gd32Helper = 0xc7d8;
    private const int Gd32Table = Gd32Helper + 16;
    private const int YichipReport = 0x637a;
    private const int YichipTable = 0x63e0;
    private const int YichipLoop = 0x63fc;

    // See v106-keyboard.s for the report builders and their v1.08 locations.
    private static readonly byte[] Gd32Original106 = FromHex("10B500211960084A5960996000280AD0C40702D0545C03F8014B400803D0491CC9B20C29F4D310BD54E40008");
    private static readonly byte[] Gd32Original108 = FromHex("10B500211960084A5960996000280AD0C40702D0545C03F8014B400803D0491CC9B20C29F4D310BD6CE30008");
    private static readonly byte[] Gd32Replacement106 = FromHex("F0B500211960596099609F1E39700E46C0F30B00044A400802D314880BF062FD02320028F7D1F0BDE8FB0008");
    private static readonly byte[] Gd32Replacement108 = FromHex("F0B500211960596099609F1E39700E46C0F30B00044A400802D314880BF096FD02320028F7D1F0BDE8FB0008");
    private static readonly byte[] Gd32HelperCode = FromHex("210A0E433E70E4B20CB103F8014B7047");
    private static readonly byte[] YichipOriginal = FromHex("0020059036E00C20784322494018801D0599465C002E29D0E02E02D10120287024E0E12E");
    private static readonly byte[] YichipReplacement = FromHex("0C2078432449401817A1C95D2A78114329708679002E04D00698844201D2267001342AE0");
    private static readonly byte[] YichipOriginalTable = FromHex("01E02670641C0598401CC0B205900598");
    private static readonly byte[] YichipOriginalLoop = FromHex("06988442B1D3");
    private static readonly byte[] YichipReplacementLoop = FromHex("B3E700BF00BF");

    public static byte ReadGd32Modifiers(byte[] section, int version, int index)
    {
        var code = version == 108 ? Gd32Replacement108 : Gd32Replacement106;
        if (!Matches(section, Gd32ReportOffset(version), code))
            return 0;
        return section[Gd32Table + 2 * index + 1];
    }

    public static void PatchGd32(byte[] section, int version, KeyBinding[] bindings)
    {
        int report = Gd32ReportOffset(version);
        var original = version == 108 ? Gd32Original108 : Gd32Original106;
        var replacement = version == 108 ? Gd32Replacement108 : Gd32Replacement106;
        int fill = version == 108 ? 0x00 : 0xff;
        int helperSize = Gd32HelperCode.Length + 2 * bindings.Length;
        if (!Matches(section, report, original) || section.Length - Gd32Helper < helperSize ||
            section.Skip(Gd32Helper).Take(helperSize).Any(value => value != fill))
            throw new InvalidDataException("The GD32 keyboard code or padding does not match the stock image.");

        Array.Copy(replacement, 0, section, report, replacement.Length);
        Array.Copy(Gd32HelperCode, 0, section, Gd32Helper, Gd32HelperCode.Length);
        for (int i = 0; i < bindings.Length; i++)
        {
            section[Gd32Table + 2 * i] = bindings[i].Usage;
            section[Gd32Table + 2 * i + 1] = bindings[i].Modifiers;
        }
    }

    public static void PatchYichip(byte[] section, int version, KeyBinding[] bindings)
    {
        // The v1.08 handler, literals, and loop moved together.
        int shift = version == 108 ? 8 : 0;
        int report = YichipReport + shift, table = YichipTable + shift, loop = YichipLoop + shift;
        if (!Matches(section, report, YichipOriginal) || !Matches(section, table, YichipOriginalTable) ||
            !Matches(section, loop, YichipOriginalLoop))
            throw new InvalidDataException("The Yichip keyboard code does not match the stock image.");

        Array.Copy(YichipReplacement, 0, section, report, YichipReplacement.Length);
        Array.Copy(YichipReplacementLoop, 0, section, loop, YichipReplacementLoop.Length);
        Array.Clear(section, table, YichipOriginalTable.Length);
        for (int i = 0; i < bindings.Length; i++)
            section[table + i] = bindings[i].Modifiers;
    }

    private static int Gd32ReportOffset(int version)
    {
        return version == 108 ? 0x0c8c : 0x0cf4;
    }

    private static bool Matches(byte[] section, int offset, byte[] expected)
    {
        return section.Skip(offset).Take(expected.Length).SequenceEqual(expected);
    }

    private static byte[] FromHex(string hex)
    {
        var bytes = new byte[hex.Length / 2];
        for (int i = 0; i < bytes.Length; i++)
            bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        return bytes;
    }
}
