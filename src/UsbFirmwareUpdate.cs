using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static class UsbFirmwareUpdate
{
    public const string UsbMutexName = "Local\\Zero2FirmwareMapper.UsbUpdate";
    private const string LibraryName = "8BitDoFirmwareUpdaterTools.dll";
    private const string LibraryHash = "B38FFA61B12AF29D41DC55212E5BA44E509130FACF6E3C4DB9A7141AA313F974";
    private const string UpdaterZip = "https://download.8bitdo.com/Tools/FirmwareUpdater/8BitDo_Firmware_Updater_Win.zip?00";
    private static readonly string EngineDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Zero2FirmwareMapper", "updater-2.52");

    public static void Flash(FirmwarePackage package, KeyBinding[] bindings, IProgress<string> progress)
    {
        if (!package.SupportsUsbFlash)
            throw new InvalidDataException("USB flashing requires a verified stock " + MapperBuild.UsbTargetFirmware + " package.");
        byte[] image = package.CreateImage(bindings);
        progress.Report("Preparing the 8BitDo USB updater…");
        PrepareEngine();
        string staging = Path.Combine(EngineDirectory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            var stockPath = Path.Combine(staging, "stock.dat");
            var imagePath = Path.Combine(staging, "custom.dat");
            AtomicFile.Write(stockPath, package.CreateImage(KeyboardLayout.FactoryBindings));
            AtomicFile.Write(imagePath, image);
            var info = new ProcessStartInfo
            {
                FileName = Assembly.GetExecutingAssembly().Location,
                Arguments = "--usb-write \"" + stockPath + "\" \"" + imagePath + "\"",
                WorkingDirectory = EngineDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            using (var process = Process.Start(info))
            {
                string lastError = null;
                bool completed = false;
                string line;
                while ((line = process.StandardOutput.ReadLine()) != null)
                {
                    if (line.StartsWith("ERROR ", StringComparison.Ordinal))
                        lastError = line.Substring(6);
                    else if (line == "DONE")
                        completed = true;
                    else if (line.StartsWith("STATUS ", StringComparison.Ordinal))
                        progress.Report(line.Substring(7));
                }
                process.WaitForExit();
                if (process.ExitCode != 0 || !completed)
                    throw new IOException(lastError ?? "The 8BitDo updater stopped without confirming completion (exit " +
                        process.ExitCode.ToString(CultureInfo.InvariantCulture) + ").");
            }
        }
        finally
        {
            try
            {
                File.Delete(Path.Combine(staging, "stock.dat"));
                File.Delete(Path.Combine(staging, "custom.dat"));
                Directory.Delete(staging);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public static int RunWorker(string stockPath, string imagePath)
    {
        // Keep native faults in the worker and let the editor display its exit status.
        SetErrorMode(0x8003);
        Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
        try
        {
            using (var exclusive = new Mutex(false, UsbMutexName))
            {
                try
                {
                    if (!exclusive.WaitOne(0))
                        throw new IOException("Another Zero 2 USB update is already running.");
                }
                catch (AbandonedMutexException)
                {
                    // Windows transfers ownership when the previous worker has exited.
                }
                try
                {
                    var package = FirmwarePackage.Load(stockPath);
                    package.ReadUsbRemap(imagePath);
                    string library = Path.Combine(EngineDirectory, LibraryName);
                    using (var libraryFile = File.OpenRead(library))
                    {
                        if (!IsVerifiedLibrary(libraryFile))
                            throw new InvalidDataException("The 8BitDo USB updater library could not be verified.");
                        if (!Zero2Usb.IsInUpdateMode())
                        {
                            WriteStatus("Switching the Zero 2 into USB update mode…");
                            Zero2Usb.EnterUpdateMode(package.VersionCode);
                        }
                        WriteStatus("Checking the Zero 2 bootloader’s USB identity…");
                        byte firmwareType = Zero2Usb.ReadBootloaderFirmwareType();
                        ValidateBootloaderTarget(package, firmwareType);
                        if (package.RequiresGd32Target)
                            WriteStatus("GD32 flash target verified.");
                        VendorWrite(library, imagePath, package.VersionLabel);
                    }
                }
                finally
                {
                    exclusive.ReleaseMutex();
                }
            }
            Console.WriteLine("DONE");
            Console.Out.Flush();
            return 0;
        }
        catch (Exception error)
        {
            Console.WriteLine("ERROR " + OneLine(error.Message));
            Console.Out.Flush();
            return 1;
        }
    }

    private static void ValidateBootloaderTarget(FirmwarePackage package, byte firmwareType)
    {
        if (package.RequiresGd32Target && !Zero2Usb.IsGd32FlashTarget(firmwareType))
            throw new IOException("The bootloader did not identify a GD32 flash target. " + package.VersionLabel +
                " requires GD32 hardware. No firmware write was started.");
    }

    private static void VendorWrite(string library, string image, string version)
    {
        IntPtr module = LoadLibraryEx(library, IntPtr.Zero, 0x900);
        if (module == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not load the 8BitDo USB updater library.");

        var write = Bind<WriteImage>(module, "_updateGampeWithFile@4");
        var readProgress = Bind<ReadProgress>(module, "_dll_getProgress@0");
        var find = Bind<FindHid>(module, "FindHid");
        string error = null;
        ErrorSignal unsupported = () => Interlocked.Exchange(ref error, "8BitDo's updater rejected the USB target.");
        ErrorText text = pointer => Interlocked.Exchange(ref error,
            Marshal.PtrToStringAnsi(pointer) ?? "8BitDo's updater reported an error.");
        ErrorProduct product = (fileId, deviceId) => Interlocked.Exchange(ref error,
            String.Format("Firmware target {0:X4} does not match the controller {1:X4}.", fileId, deviceId));
        Register(module, "_Callback@4", unsupported);
        Register(module, "_CallbackString@4", text);
        Register(module, "_CallbackChangeErrorPID@4", product);

        if (!find(0x0483, 0x5760) || !Zero2Usb.IsInUpdateMode())
            throw new IOException("8BitDo's updater could not find the Zero 2 bootloader.");

        WriteStatus("Writing " + version + " over USB. Keep the controller connected.");
        int maximum = 0;
        var sinceProgress = Stopwatch.StartNew();
        var operation = Task.Run(() => write(image));
        do
        {
            int current = readProgress();
            if (current > maximum && current <= 100)
            {
                maximum = current;
                sinceProgress.Restart();
                WriteStatus(current == 100 ? "The updater reported 100%. Waiting for it to finish…"
                    : "Writing " + version + " over USB… " + current + "%");
            }
            else if (sinceProgress.ElapsedMilliseconds >= 30000)
            {
                WriteStatus("Waiting for the USB updater. Keep the controller connected.");
                sinceProgress.Restart();
            }
            if (!operation.IsCompleted)
                Thread.Sleep(125);
        } while (!operation.IsCompleted);
        operation.GetAwaiter().GetResult();
        maximum = Math.Max(maximum, readProgress());
        GC.KeepAlive(unsupported);
        GC.KeepAlive(text);
        GC.KeepAlive(product);
        if (error != null)
            throw new IOException(error);
        if (maximum != 100)
            throw new IOException("8BitDo's updater stopped at " + maximum + "% without confirming a completed write.");
    }

    private static void PrepareEngine()
    {
        // The vendor library opens data\updateLog.txt relative to its module.
        // It treats a missing log directory as a fatal C runtime error.
        Directory.CreateDirectory(Path.Combine(EngineDirectory, "data"));
        string path = Path.Combine(EngineDirectory, LibraryName);
        if (File.Exists(path))
        {
            using (var existing = File.OpenRead(path))
            {
                if (IsVerifiedLibrary(existing))
                    return;
            }
            throw new IOException("The cached 8BitDo updater does not match the supported library. Remove the mismatched copy at " + path);
        }

        var request = WebRequest.CreateHttp(UpdaterZip);
        request.Timeout = 20000;
        request.ReadWriteTimeout = 20000;
        using (var response = request.GetResponse())
        using (var stream = response.GetResponseStream())
        using (var data = new MemoryStream())
        {
            CopyBounded(stream, data, 32 * 1024 * 1024);
            data.Position = 0;
            using (var zip = new ZipArchive(data, ZipArchiveMode.Read))
            {
                var files = zip.Entries.Where(entry => entry.Name == LibraryName).ToArray();
                if (files.Length != 1 || files[0].Length != 2045440)
                    throw new InvalidDataException("The official download does not contain the supported 8BitDo USB updater.");
                using (var input = files[0].Open())
                using (var library = new MemoryStream())
                {
                    CopyBounded(input, library, 2045440);
                    library.Position = 0;
                    if (!IsVerifiedLibrary(library))
                        throw new InvalidDataException("The downloaded 8BitDo USB updater did not match the verified library.");
                    try { AtomicFile.Write(path, library.ToArray()); }
                    catch (IOException)
                    {
                        if (!File.Exists(path))
                            throw;
                        using (var existing = File.OpenRead(path))
                            if (!IsVerifiedLibrary(existing))
                                throw;
                    }
                }
            }
        }
    }

    private static void CopyBounded(Stream input, Stream output, int maximum)
    {
        var buffer = new byte[16384];
        int count;
        while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
        {
            if (count > maximum - output.Length)
                throw new InvalidDataException("The 8BitDo updater download is larger than expected.");
            output.Write(buffer, 0, count);
        }
    }

    private static bool IsVerifiedLibrary(Stream stream)
    {
        using (var hash = SHA256.Create())
            return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "") == LibraryHash;
    }

    private static void Register(IntPtr module, string name, Delegate callback)
    {
        Bind<RegisterCallback>(module, name)(Marshal.GetFunctionPointerForDelegate(callback));
    }

    private static T Bind<T>(IntPtr module, string name) where T : class
    {
        IntPtr address = GetProcAddress(module, name);
        if (address == IntPtr.Zero)
            throw new EntryPointNotFoundException(name);
        return Marshal.GetDelegateForFunctionPointer(address, typeof(T)) as T;
    }

    private static void WriteStatus(string message)
    {
        Console.WriteLine("STATUS " + message);
        Console.Out.Flush();
    }

    private static string OneLine(string message)
    {
        return message.Replace('\r', ' ').Replace('\n', ' ');
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    [return: MarshalAs(UnmanagedType.I1)]
    private delegate bool FindHid(ushort vendor, ushort product);
    [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)]
    private delegate void WriteImage([MarshalAs(UnmanagedType.LPWStr)] string path);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int ReadProgress();
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void RegisterCallback(IntPtr callback);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ErrorSignal();
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ErrorText(IntPtr message);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ErrorProduct(int image, int device);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);
    [DllImport("kernel32.dll")]
    private static extern uint SetErrorMode(uint mode);
}
