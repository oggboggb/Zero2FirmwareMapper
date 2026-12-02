using System;

internal static class MapperBuild
{
    private static readonly int[] UsbTargets = { 103, 104, 105, 106, 108 };
    public static readonly string UsbTargetFirmware = FormatVersions(UsbTargets);
    public const string ModifierFirmware = "v1.06 or v1.08";

    public static bool SupportsUsbTarget(int version)
    {
        return Array.IndexOf(UsbTargets, version) >= 0;
    }

    public static bool SupportsUsbSource(int version, int target)
    {
        return SupportsUsbTarget(target) && SupportsUsbTarget(version);
    }

    private static string FormatVersions(int[] versions)
    {
        string[] labels = Array.ConvertAll(versions, version => "v" + FirmwarePackage.FormatVersion(version));
        return labels.Length == 1 ? labels[0] : String.Join(", ", labels, 0, labels.Length - 1) + " or " + labels[labels.Length - 1];
    }
}
