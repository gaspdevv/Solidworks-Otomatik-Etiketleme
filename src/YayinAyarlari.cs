using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace Pronom.Copilot.Odoo
{
    public static class YayinAyarlari
    {
        static byte[] Scope(string server, string database, string login)
        {
            return Encoding.UTF8.GetBytes(YayinKurallari.Sunucu(server).AbsoluteUri + "\n" + database + "\n" + login);
        }

        public static string ProtectPassword(string password, string server, string database, string login)
        {
            byte[] clear = Encoding.UTF8.GetBytes(password);
            try
            {
                return Convert.ToBase64String(ProtectedData.Protect(clear, Scope(server, database, login), DataProtectionScope.CurrentUser));
            }
            finally { Array.Clear(clear, 0, clear.Length); }
        }

        public static string ReadPassword(string protectedPassword, string server, string database, string login)
        {
            byte[] clear = ProtectedData.Unprotect(Convert.FromBase64String(protectedPassword), Scope(server, database, login), DataProtectionScope.CurrentUser);
            try { return Encoding.UTF8.GetString(clear); }
            finally { Array.Clear(clear, 0, clear.Length); }
        }

        public static void Save(string path, string server, string database, string login, string folder, string password)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var values = new Dictionary<string, string>
            {
                ["server"] = server,
                ["database"] = database,
                ["login"] = login,
                ["folder"] = folder,
                ["protectedPassword"] = ProtectPassword(password, server, database, login)
            };
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, new JavaScriptSerializer().Serialize(values), Encoding.UTF8);
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { File.Delete(temporary); }
        }
    }
}
