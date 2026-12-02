using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;

internal static class StockFirmwareCatalog
{
    // The project keeps the stock catalog alongside dist. A portable copy can keep it beside the executable.
    private static readonly string ExecutableFolder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
    private static readonly string CacheFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Zero2FirmwareMapper", "firmware");
    private static readonly string[] Folders =
    {
        Path.Combine(ExecutableFolder, "firmware"),
        Path.GetFullPath(Path.Combine(ExecutableFolder, "..", "firmware")),
        CacheFolder
    };
    private static readonly Dictionary<int, string> DownloadSources = new Dictionary<int, string>
    {
        { 106, "http://dl.8bitdo.com:8080/firmwareFile/upload/3832eccc-c022-4f34-9f51-f13eb33b18ef.dat" },
        { 108, "http://dl.8bitdo.com:8080/firmwareFile/upload/69749f0f-bdf5-447c-be6a-d32f1394ed1e.dat" }
    };

    public static string Folder
    {
        get { return Array.Find(Folders, Directory.Exists) ?? Folders[0]; }
    }

    public static bool CanDownload(int version)
    {
        return DownloadSources.ContainsKey(version);
    }

    public static bool TryLoad(int version, out FirmwarePackage package, out string path)
    {
        package = null;
        path = null;
        if (!FirmwarePackage.IsKnownVersion(version))
            return false;

        string name = StockName(version);
        foreach (string folder in Folders)
        {
            foreach (string extension in new[] { ".dat", ".zip" })
            {
                string candidate = Path.Combine(folder, name + extension);
                if (!File.Exists(candidate))
                    continue;
                try
                {
                    FirmwarePackage stock = FirmwarePackage.Load(candidate);
                    if (stock.VersionCode != version)
                        continue;
                    package = stock;
                    path = candidate;
                    return true;
                }
                catch (InvalidDataException) { }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        return false;
    }

    public static FirmwarePackage Download(int version, out string path)
    {
        string source;
        if (!DownloadSources.TryGetValue(version, out source))
            throw new InvalidDataException("Automatic downloads are available for v1.06 and v1.08.");

        FirmwarePackage package;
        if (TryLoad(version, out package, out path))
            return package;

        var request = WebRequest.CreateHttp(source);
        request.Timeout = 15000;
        request.ReadWriteTimeout = 10000;
        request.AllowAutoRedirect = false;
        try
        {
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var stock = response.GetResponseStream())
            {
                if (response.StatusCode != HttpStatusCode.OK)
                    throw new WebException("8BitDo did not return a firmware file.");
                package = FirmwarePackage.ReadDownloadedStock(stock, version);
            }
        }
        catch (InvalidDataException error)
        {
            throw new InvalidDataException("The file from 8BitDo did not match the expected stock firmware.", error);
        }

        Directory.CreateDirectory(CacheFolder);
        path = Path.Combine(CacheFolder, StockName(version) + ".dat");
        try
        {
            AtomicFile.Write(path, package.CreateImage(KeyboardLayout.FactoryBindings), overwrite: true);
        }
        catch (IOException)
        {
            FirmwarePackage cached;
            if (TryLoad(version, out cached, out path))
                return cached;
            throw;
        }
        return package;
    }

    private static string StockName(int version)
    {
        return "Zero2_Firmware_v" + FirmwarePackage.FormatVersion(version);
    }
}
