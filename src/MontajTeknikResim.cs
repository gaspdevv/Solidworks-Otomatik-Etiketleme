using System;
using System.IO;
using System.Text;

namespace Pronom.Copilot.Odoo
{
    internal static class MontajTeknikResim
    {
        internal static string GetOrCreate(string cache, string code, Func<string> revision, Action<string> write)
        {
            string stamp = revision();
            string folder = Path.Combine(cache, stamp);
            string target = Path.Combine(folder, YayinKurallari.Kod(code) + ".pdf");
            if (ValidPdf(target)) return target;
            Directory.CreateDirectory(folder);
            string temporary = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".pdf");
            try {
                write(temporary);
                if (!ValidPdf(temporary)) throw new IOException("SolidWorks geçerli bir PDF oluşturamadı.");
                if (revision() != stamp) throw new IOException("Teknik resim oluşturulurken model değişti. Kaydedip yeniden deneyin.");
                if (!ValidPdf(target)) {
                    if (File.Exists(target)) File.Delete(target);
                    File.Move(temporary, target);
                }
                return target;
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        internal static bool ValidPdf(string path)
        {
            if (!File.Exists(path)) return false;
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                if (file.Length < 16) return false;
                var header = new byte[5];
                if (file.Read(header, 0, header.Length) != header.Length || Encoding.ASCII.GetString(header) != "%PDF-") return false;
                file.Seek(Math.Max(0, file.Length - 1024), SeekOrigin.Begin);
                var tail = new byte[(int)(file.Length - file.Position)];
                return file.Read(tail, 0, tail.Length) == tail.Length && Encoding.ASCII.GetString(tail).Contains("%%EOF");
            }
        }
    }
}
