using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

internal static class Zero2Usb
{
    private const string RuntimeId = "vid_2dc8&pid_9018";
    private const string BootloaderId = "vid_0483&pid_5760";
    private const int BootloaderReportLength = 65;
    private const int VerificationIdLength = 36;
    private const int VerificationIdOffset = 6;
    private const byte Gd32FirmwareType = 1;
    private const string IdentityTimeout = "The Zero 2 bootloader did not answer its USB identity query. No firmware write was started. " +
        "Unplug the controller, turn it off, press L + R + Start, and reconnect it in update mode.";
    private static readonly string[] UpdaterIds =
    {
        BootloaderId, "vid_0483&pid_5750", "vid_0483&pid_5001",
        "vid_2dc8&pid_5750", "vid_2dc8&pid_3002", "vid_2dc8&pid_3007",
        "vid_2dc8&pid_3206", "vid_2dc8&pid_3208", "vid_2dc8&pid_3209", "vid_2dc8&pid_320a"
    };

    public static bool IsInUpdateMode()
    {
        return FindBootloader() != null;
    }

    private static string FindBootloader()
    {
        var devices = DevicePaths().Where(path => UpdaterIds.Any(id => HasId(path, id))).ToArray();
        if (devices.Length == 0)
            return null;
        if (devices.Length != 1 || !HasId(devices[0], BootloaderId) ||
            !MatchesProduct(devices[0], "8BitDo Zero 2 BootLoader", 0x8c, 1, 65, 65))
            throw new IOException("Disconnect other USB devices in firmware update mode and leave one Zero 2 connected.");
        return devices[0];
    }

    public static byte ReadBootloaderFirmwareType()
    {
        string path = FindBootloader();
        if (path == null)
            throw new IOException("The Zero 2 is no longer in USB update mode.");
        using (var stream = OpenDevice(path))
        {
            var request = new byte[BootloaderReportLength];
            request[1] = 5;
            request[3] = 0x1a; // Request the bootloader's verification ID.
            request[4] = 1;
            var handle = stream.SafeFileHandle;
            var reply = new byte[BootloaderReportLength];
            try
            {
                CompleteRequest(handle, stream.WriteAsync(request, 0, request.Length), 2000);
                var clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < 2500)
                {
                    var read = stream.ReadAsync(reply, 0, reply.Length);
                    CompleteRequest(handle, read, Math.Max(1, 2500 - (int)clock.ElapsedMilliseconds));
                    byte firmwareType;
                    if (TryReadBootloaderFirmwareType(reply, read.Result, out firmwareType))
                        return firmwareType;
                }
            }
            catch (IOException error)
            {
                throw new IOException(IdentityTimeout, error);
            }
            throw new IOException(IdentityTimeout);
        }
    }

    private static bool TryReadBootloaderFirmwareType(byte[] reply, int bytesRead, out byte firmwareType)
    {
        firmwareType = 0;
        if (bytesRead != BootloaderReportLength || reply.Length != BootloaderReportLength ||
            reply[0] != 0 || reply[2] != 0 || reply[3] != 0x19 ||
            BitConverter.ToUInt16(reply, 4) != VerificationIdLength)
            return false;

        // The vendor updater reads the target type immediately after the 36-byte verification ID.
        // Type 1 selects the GD32 section at 0x08003400. An absent or unknown type cannot confirm GD32.
        firmwareType = reply[VerificationIdOffset + VerificationIdLength];
        return true;
    }

    public static bool IsGd32FlashTarget(byte firmwareType)
    {
        return firmwareType == Gd32FirmwareType;
    }

    public static bool EnterUpdateMode(int targetVersion)
    {
        if (IsInUpdateMode())
            return false;
        string runtime = FindRuntime();
        if (runtime == null)
            throw new IOException("Connect one Zero 2 in its normal wired USB mode using a data cable.");

        using (var stream = OpenDevice(runtime))
        {
            int version = ReadVersion(stream);
            if (!MapperBuild.SupportsUsbSource(version, targetVersion))
                throw new IOException("The connected Zero 2 is running v" + FirmwarePackage.FormatVersion(version) +
                    ". Flashing v" + FirmwarePackage.FormatVersion(targetVersion) + " requires a controller running " +
                    MapperBuild.UsbTargetFirmware + ".");
            WriteCommand(stream, 0x50);
        }

        var wait = Stopwatch.StartNew();
        while (wait.ElapsedMilliseconds < 7000)
        {
            if (IsInUpdateMode())
                return true;
            Thread.Sleep(150);
        }
        throw new IOException("The controller did not enter USB update mode. Reconnect it with L + R + Start and try again.");
    }

    public static int? TryReadRuntimeVersion()
    {
        string path = FindRuntime();
        if (path == null)
            return null;
        using (var stream = OpenDevice(path))
            return ReadVersion(stream);
    }

    private static string FindRuntime()
    {
        var candidates = DevicePaths().Where(path => HasId(path, RuntimeId) &&
            MatchesProduct(path, "8BitDo Zero 2 gamepad", 1, 5, 10, 9)).ToArray();
        if (candidates.Length > 1)
            throw new IOException("Connect only one Zero 2 over USB.");
        return candidates.SingleOrDefault();
    }

    private static FileStream OpenDevice(string path)
    {
        var handle = CreateFile(path, 0xc0000000u, 3, IntPtr.Zero, 3, 0x40000000u, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new IOException("Could not open the Zero 2 over USB. Close any other controller updater and try again.",
                new Win32Exception(error));
        }
        return new FileStream(handle, FileAccess.ReadWrite, 1, true);
    }

    private static int ReadVersion(FileStream stream)
    {
        WriteCommand(stream, 0x21);
        var report = new byte[10];
        var handle = stream.SafeFileHandle;
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 2000)
        {
            var read = stream.ReadAsync(report, 0, report.Length);
            CompleteRequest(handle, read, Math.Max(1, 2000 - (int)clock.ElapsedMilliseconds));
            if (read.Result == report.Length && report[0] == 0 && report[1] == 0x22)
                return BitConverter.ToInt32(report, 2);
        }
        throw new IOException("The Zero 2 did not return its firmware version.");
    }

    private static void WriteCommand(FileStream stream, byte command)
    {
        // Windows HID buffers start with a zero report ID on this collection.
        var report = new byte[] { 0, 5, 0, command, 1, 0, 0, 0, 0 };
        var handle = stream.SafeFileHandle;
        CompleteRequest(handle, stream.WriteAsync(report, 0, report.Length), 2000);
    }

    private static void CompleteRequest(SafeFileHandle handle, Task pending, int timeout)
    {
        // WhenAny leaves USB errors on the original task and avoids an AggregateException.
        if (Task.WhenAny(pending, Task.Delay(timeout)).GetAwaiter().GetResult() != pending)
        {
            CancelIoEx(handle, IntPtr.Zero);
            try { pending.GetAwaiter().GetResult(); }
            catch (IOException) { }
            catch (OperationCanceledException) { }
            throw new IOException("Timed out waiting for a response from the Zero 2.");
        }
        pending.GetAwaiter().GetResult();
    }

    private static bool MatchesProduct(string path, string expected, ushort page, ushort usage, ushort input, ushort output)
    {
        using (var handle = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            if (handle.IsInvalid)
                return false;
            var name = new StringBuilder(128);
            if (!HidD_GetProductString(handle, name, name.Capacity * 2) ||
                !String.Equals(name.ToString(), expected, StringComparison.OrdinalIgnoreCase))
                return false;
            IntPtr data;
            if (!HidD_GetPreparsedData(handle, out data))
                return false;
            try
            {
                HidCaps caps;
                return HidP_GetCaps(data, out caps) == 0x00110000 &&
                    caps.UsagePage == page && caps.Usage == usage && caps.InputLength == input && caps.OutputLength == output;
            }
            finally
            {
                HidD_FreePreparsedData(data);
            }
        }
    }

    private static bool HasId(string path, string id)
    {
        return path.IndexOf("#" + id + "#", StringComparison.OrdinalIgnoreCase) >= 0 ||
            path.IndexOf("#" + id + "&", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string[] DevicePaths()
    {
        Guid hid;
        HidD_GetHidGuid(out hid);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            uint size;
            if (CM_Get_Device_Interface_List_Size(out size, ref hid, null, 0) != 0 || size > 1000000)
                break;
            var paths = new char[(int)size];
            int status = CM_Get_Device_Interface_List(ref hid, null, paths, size, 0);
            if (status == 0)
                return new String(paths).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
            if (status != 0x1a) // CR_BUFFER_SMALL
                break;
        }
        throw new IOException("Windows could not list USB HID devices.");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HidCaps
    {
        public ushort Usage, UsagePage, InputLength, OutputLength, FeatureLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 27)]
        public ushort[] OtherFields;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_Interface_List_Size(out uint length, ref Guid id, string device, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_Interface_List(ref Guid id, string device, [Out] char[] paths, uint length, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CancelIoEx(SafeFileHandle handle, IntPtr request);

    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid hid);

    [DllImport("hid.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetProductString(SafeFileHandle handle, StringBuilder text, int bytes);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr data);

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FreePreparsedData(IntPtr data);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr data, out HidCaps caps);
}
