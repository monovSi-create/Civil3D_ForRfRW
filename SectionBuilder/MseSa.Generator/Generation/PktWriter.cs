using System;
using System.IO;
using System.IO.Compression;

namespace MseSa.Generation
{
    /// <summary>
    /// Архив .pkt — обычный zip из .atc, DLL и картинок. Имена записей — с прямыми слешами:
    /// ZipFile.CreateFromDirectory из Windows PowerShell 5.1 кладёт обратные, и такой архив
    /// читается не везде.
    /// </summary>
    internal static class PktWriter
    {
        public static void Write(string zipPath, string folder)
        {
            if (File.Exists(zipPath)) File.Delete(zipPath);

            using (FileStream fs = File.Create(zipPath))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                {
                    string entryName = file.Substring(folder.Length).TrimStart('\\', '/').Replace('\\', '/');

                    ZipArchiveEntry entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
                    using (Stream es = entry.Open())
                    using (FileStream src = File.OpenRead(file))
                        src.CopyTo(es);
                }
            }
        }
    }
}
