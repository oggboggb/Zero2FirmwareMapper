using System;
using System.IO;

internal static class AtomicFile
{
    public static void Write(string path, byte[] contents, bool overwrite = false)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                output.Write(contents, 0, contents.Length);
                output.Flush(true);
            }
            if (overwrite && File.Exists(path))
                File.Replace(temporary, path, null);
            else
                File.Move(temporary, path);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}
