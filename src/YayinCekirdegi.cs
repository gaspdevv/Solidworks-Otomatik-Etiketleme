using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
namespace Pronom.Copilot.Odoo {
 public sealed class YayinDosyasi {
  public string Tur,Yol;
  public override string ToString(){return string.IsNullOrEmpty(Yol)?"(Bu yayında yok)":Path.GetFileName(Yol);}
 }
 public static class YayinKurallari {
  public const long DosyaSiniri=50L*1024*1024,ToplamSinir=60L*1024*1024;
  const long MontajDosyaSiniri = 180L * 1024 * 1024;
  const long MontajToplamSinir = 256L * 1024 * 1024;
  const long MontajAktarimSiniri = 94L * 1024 * 1024;
  static readonly string[] MontajDosyaTurleri = { "native", "step", "pdf", "jpg", "edrawings" };
  public static string Kod(string value) {
   const string lower = "abcdefghijklmnopqrstuvwxyzçğıöşü";
   const string upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZÇĞIÖŞÜ";
   var key = (value ?? "").Trim().Normalize();
   string code = new string(key.Select(character => {
    int index = lower.IndexOf(character);
    return index < 0 ? character : upper[index];
   }).ToArray());
   if (code.Length == 0 || code.Length > 120 || code.EndsWith(".") ||
       code.Any(character => char.IsControl(character) || "\\/:*?\"<>|".Contains(character)) ||
       Regex.IsMatch(code, @"\A(?:CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(?:\.|\z)"))
    throw new InvalidOperationException("Yayın için geçerli bir dosya adı kullanın.");
   return code;
  }
  public static string DosyaKodu(string path) => Kod(Path.GetFileNameWithoutExtension(path));
  internal static bool Eslesir(string path, string code) {
   try {
    string fileCode = DosyaKodu(path);
    if (fileCode == code) return true;
    return fileCode.Length > code.Length + 1 &&
     fileCode.StartsWith(code + "_", StringComparison.Ordinal);
   }
   catch (InvalidOperationException) { return false; }
  }
  public static string Tur(string path){switch(Path.GetExtension(path).ToLowerInvariant()){case ".pdf":return "pdf";case ".step":case ".stp":return "step";case ".dxf":return "dxf";case ".stl":return "stl";case ".x_t":case ".x_b":return "parasolid";case ".jpg":case ".jpeg":return "jpg";case ".sldprt":case ".sldasm":case ".zip":return "native";case ".eprt":case ".easm":return "edrawings";default:return null;}}
  public static List<YayinDosyasi> Tara(string folder,string code){
   code=Kod(code);if(!Directory.Exists(folder))throw new IOException("Yayın klasörü bulunamadı. Klasör seçin veya Klasörü aç düğmesini kullanın.");
   for(var parent=new DirectoryInfo(Path.GetFullPath(folder));parent!=null;parent=parent.Parent)if((parent.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Yönlendirilmiş klasör kullanılamaz.");
   var files=new List<YayinDosyasi>();foreach(string path in Directory.EnumerateFiles(folder,"*",SearchOption.TopDirectoryOnly)){
    string kind=Tur(path);if(kind==null||!Eslesir(path,code))continue;
    if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("Yönlendirilmiş dosya kullanılamaz.");files.Add(new YayinDosyasi{Tur=kind,Yol=Path.GetFullPath(path)});
   }return files.OrderBy(f=>f.Yol,StringComparer.OrdinalIgnoreCase).ToList();
  }
  public static string Hash(byte[] data){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(data)).Replace("-","").ToLowerInvariant();}
  public static Dictionary<string,object> Paket(string code,string name,string revision,IEnumerable<YayinDosyasi> selected){
   return Paket(code, name, revision, selected, false);
  }
  internal static Dictionary<string,object> Paket(string code,string name,string revision,IEnumerable<YayinDosyasi> selected,bool verifiedDrive,
      Dictionary<string,object> publishedFiles = null){
   code=Kod(code);name=(name??"").Trim();revision=(revision??"").Trim();if(name.Length==0||name.Length>256)throw new InvalidOperationException("Ürün açıklaması 1–256 karakter olmalıdır.");if(revision.Length>40)throw new InvalidOperationException("Revizyon en fazla 40 karakter olabilir.");
   var selection = selected.Where(file => file != null && !string.IsNullOrEmpty(file.Yol)).ToArray();
   var limits = BoyutSinirlari(selection.Select(file => file.Yol));
   bool compressAssembly = limits.Total == MontajToplamSinir;
   var files=new Dictionary<string,object>(); var filenames=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   long total=0, transferTotal=0;foreach(var file in selection){
    if(Tur(file.Yol)!=file.Tur||!Eslesir(file.Yol,code))throw new InvalidOperationException("Dosya referansı veya türü uyuşmuyor.");
    if(!File.Exists(file.Yol))throw new IOException("Dosya eksik veya Drive eşitlemesi henüz bitmedi: " + Path.GetFileName(file.Yol));
    if(!verifiedDrive && (File.GetAttributes(file.Yol)&FileAttributes.ReparsePoint)!=0)throw new IOException("Yönlendirilmiş dosya kullanılamaz.");
    string filename = Path.GetFileName(file.Yol);
    if (!filenames.Add(filename))
     throw new InvalidOperationException("Yayın paketinde aynı dosya adı birden fazla bulundu: " + filename);
    string fileKey = files.ContainsKey(file.Tur) ? file.Tur + ":" + filename : file.Tur;
    if (file.Tur == "jpg" && fileKey != file.Tur)
     throw new InvalidOperationException("Yayın paketinde yalnızca bir ürün görseli seçilebilir.");
    byte[] data;
    using (var stream = new FileStream(file.Yol, FileMode.Open, FileAccess.Read, FileShare.Read))
    using (var reader = new BinaryReader(stream)) {
     long length = stream.Length;
     total += length;
     BoyutuDogrula(file.Yol, length, total, limits);
     if (compressAssembly && publishedFiles != null &&
         publishedFiles.TryGetValue(fileKey, out var previous) && previous is Dictionary<string,object> metadata &&
         metadata.TryGetValue("filename", out var savedName) && Equals(savedName, filename) &&
         metadata.TryGetValue("sha256", out var digest)) {
      using (var sha = SHA256.Create()) {
       var verifiedHash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
       if (Equals(digest, verifiedHash)) {
        files.Add(fileKey, new Dictionary<string,object> {
         ["filename"] = filename, ["sha256"] = verifiedHash, ["reuse"] = true
        });
        continue;
       }
      }
      stream.Position = 0;
     }
     data = reader.ReadBytes((int)length);
     if (data.Length != length)
      throw new IOException("Dosya aktarım sırasında eksik okundu: " + Path.GetFileName(file.Yol));
    }
    string checksum = Hash(data);
    bool compressed = false;
    if (compressAssembly && data.Length >= 64 * 1024 && file.Tur != "native" && file.Tur != "jpg") {
     using (var output = new MemoryStream()) {
      using (var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
       gzip.Write(data, 0, data.Length);
      if (output.Length < data.Length) {
       data = output.ToArray();
       compressed = true;
      }
     }
    }
    transferTotal += data.Length;
    if (compressAssembly && transferTotal > MontajAktarimSiniri)
     throw new IOException($"Montajın gönderim boyutu sıkıştırmadan sonra {transferTotal / 1048576.0:F1} MB oldu. Odoo aktarım sınırı {MontajAktarimSiniri / 1048576} MB.");
    var entry = new Dictionary<string,object> {
     ["filename"] = filename, ["content"] = Convert.ToBase64String(data), ["sha256"] = checksum
    };
    if (compressed)
     entry["encoding"] = "gzip";
    files.Add(fileKey, entry);
   }return new Dictionary<string,object>{{"reference",code},{"name",name},{"revision",revision},{"files",files}};
  }
  static (long File, long Total) BoyutSinirlari(IEnumerable<string> files) {
   var paths = files.ToArray();
   bool assembly = paths.Any(file => Path.GetExtension(file).Equals(".zip", StringComparison.OrdinalIgnoreCase)) &&
    !MontajDosyaTurleri.Except(paths.Select(Tur)).Any();
   return assembly ? (MontajDosyaSiniri, MontajToplamSinir) : (DosyaSiniri, ToplamSinir);
  }

  static void BoyutuDogrula(string file, long length, long total, (long File, long Total) limits) {
   if (length == 0)
    throw new IOException("Dosya boş veya Drive eşitlemesi henüz bitmedi: " + Path.GetFileName(file));
   if (length > limits.File)
    throw new IOException($"{Path.GetFileName(file)} ({length / 1048576.0:F1} MB) tek dosya sınırını ({limits.File / 1048576} MB) aşıyor.");
   if (total > limits.Total)
    throw new IOException($"Yayın paketi {total / 1048576.0:F1} MB. Bu paket türü için sınır {limits.Total / 1048576} MB.");
  }
  internal static void BoyutlariDogrula(IEnumerable<string> paths) {
   var files = paths.ToArray();
   var limits = BoyutSinirlari(files);
   long total = 0;
   foreach (var path in files) {
    long length = new FileInfo(path).Length;
    total += length;
    BoyutuDogrula(path, length, total, limits);
   }
  }
  internal static Dictionary<string,object> YayinlananDosyalariKullan(Dictionary<string,object> payload,
      Dictionary<string,object> check) {
   if (!check.TryGetValue("published_files", out var snapshot) || !(snapshot is Dictionary<string,object> previous))
    return payload;
   var files = (Dictionary<string,object>)payload["files"];
   if (!files.TryGetValue("native", out var native) ||
       !Convert.ToString(((Dictionary<string,object>)native)["filename"]).EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
    return payload;
   var outgoing = new Dictionary<string,object>(files);
   foreach (var entry in files) {
    var file = (Dictionary<string,object>)entry.Value;
    if (previous.TryGetValue(entry.Key, out var saved) && saved is Dictionary<string,object> metadata &&
        metadata.TryGetValue("filename", out var filename) && Equals(filename, file["filename"]) &&
        metadata.TryGetValue("sha256", out var sha) && Equals(sha, file["sha256"])) {
     outgoing[entry.Key] = new Dictionary<string,object> {
      ["filename"] = filename, ["sha256"] = sha, ["reuse"] = true
     };
    }
   }
   return new Dictionary<string,object>(payload) { ["files"] = outgoing };
  }
  internal static bool EksikYayinDosyasiVar(Dictionary<string,object> payload, Dictionary<string,object> check) {
   var files = (Dictionary<string,object>)payload["files"];
   var previous = check.TryGetValue("published_files", out var saved) ? saved as Dictionary<string,object> : null;
   return files.Any(entry => {
    var file = (Dictionary<string,object>)entry.Value;
    if (file.ContainsKey("content"))
     return false;
    return previous == null || !previous.TryGetValue(entry.Key, out var snapshot) ||
     !(snapshot is Dictionary<string,object> metadata) ||
     !metadata.TryGetValue("filename", out var filename) || !Equals(filename, file["filename"]) ||
     !metadata.TryGetValue("sha256", out var digest) || !Equals(digest, file["sha256"]);
   });
  }
  public static Uri Sunucu(string value){
   Uri uri;if(!Uri.TryCreate(value,UriKind.Absolute,out uri)||!(uri.Scheme=="http"||uri.Scheme=="https")||uri.AbsolutePath!="/"||!string.IsNullOrEmpty(uri.UserInfo)||!string.IsNullOrEmpty(uri.Query)||!string.IsNullOrEmpty(uri.Fragment))throw new InvalidOperationException("Odoo ana adresini girin. Örnek: http://127.0.0.1:8069");
   bool local=uri.IsLoopback;IPAddress ip;if(IPAddress.TryParse(uri.Host,out ip)&&ip.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork){var b=ip.GetAddressBytes();local|=b[0]==10||b[0]==192&&b[1]==168||b[0]==172&&b[1]>=16&&b[1]<=31;}if(uri.Scheme=="http"&&!local)throw new InvalidOperationException("HTTP yalnızca yerel ağda kullanılabilir; diğer adresler HTTPS olmalıdır.");return uri;
  }
 }
 public sealed class OdooHatasi:Exception {
  internal bool SessionExpired { get; }
  public OdooHatasi(string message):this(message, false){}
  internal OdooHatasi(string message, bool sessionExpired):base(message){SessionExpired=sessionExpired;}
 }
 public sealed class OdooIstemcisi:IDisposable {
  readonly HttpClient client;
  public OdooIstemcisi(Uri server):this(server,TimeSpan.FromMinutes(3)){}
  internal OdooIstemcisi(Uri server,TimeSpan timeout):this(server,new HttpClientHandler{CookieContainer=new CookieContainer(),AllowAutoRedirect=false}){client.Timeout=timeout;}
  public OdooIstemcisi(Uri server,HttpMessageHandler handler){client=new HttpClient(handler){BaseAddress=server,Timeout=TimeSpan.FromMinutes(3)};}
  public async Task Giris(string database,string login,string password){var response=await Post("web/session/authenticate",new Dictionary<string,object>{{"db",database},{"login",login},{"password",password}});if(!response.ContainsKey("uid")||Convert.ToInt32(response["uid"])<=0)throw new OdooHatasi("Odoo giriş bilgileri doğrulanamadı.");}
  internal Task<Dictionary<string,object>> YayinDurumlari(string[] codes) => Call("pronom_copilot_publication_status",codes);
  internal Task<Dictionary<string,object>> UretimDurumu(string code) => Call("pronom_copilot_manufacturing_status",code);
  public Task<Dictionary<string,object>> Kontrol(string code){return Call("pronom_copilot_preflight",code);}
  public Task<Dictionary<string,object>> Yayinla(Dictionary<string,object> payload){return Call("pronom_copilot_publish",payload);}
  internal Task<Dictionary<string,object>> MontajYayinla(Dictionary<string,object> payload) => Call("pronom_copilot_publish_tree", payload);
  internal Task<Dictionary<string,object>> MontajDosyasiYayinla(Dictionary<string,object> payload) => Call("pronom_copilot_publish_tree_files", payload);
  Task<Dictionary<string,object>> Call(string method,object value){return Post("web/dataset/call_kw/product.template/"+method,new Dictionary<string,object>{{"model","product.template"},{"method",method},{"args",new object[]{value}},{"kwargs",new Dictionary<string,object>()}});}
  async Task<Dictionary<string,object>> Post(string path,Dictionary<string,object> parameters){
   var body=new Dictionary<string,object>{{"jsonrpc","2.0"},{"method","call"},{"id",1},{"params",parameters}};
   var json=new JavaScriptSerializer{MaxJsonLength=128*1024*1024};
   using(var content=await Task.Run(() => new StringContent(json.Serialize(body),Encoding.UTF8,"application/json")).ConfigureAwait(false))
   using(var response=await client.PostAsync(path,content).ConfigureAwait(false)){
    if(!response.IsSuccessStatusCode)throw new HttpRequestException("Odoo bağlantısı başarısız (HTTP "+(int)response.StatusCode+").");var envelope=json.DeserializeObject(await response.Content.ReadAsStringAsync().ConfigureAwait(false)) as Dictionary<string,object>;if(envelope==null)throw new OdooHatasi("Odoo yanıtı okunamadı.");object error;
    if(envelope.TryGetValue("error",out error)){
     var failure=error as Dictionary<string,object>;
     var detail=failure!=null&&failure.ContainsKey("data")?failure["data"] as Dictionary<string,object>:null;
     bool sessionExpired=failure!=null&&failure.TryGetValue("code",out var failureCode)&&Equals(failureCode,100);
     throw new OdooHatasi(detail!=null&&detail.ContainsKey("message")?Convert.ToString(detail["message"]):"Odoo işlemi reddetti. Yetkileri ve yayınlama modülünü kontrol edin.",sessionExpired);
    }
    object result;if(!envelope.TryGetValue("result",out result)||!(result is Dictionary<string,object>))throw new OdooHatasi("Odoo yanıtı beklenen biçimde değil.");return (Dictionary<string,object>)result;
   }
  }
  public void Dispose(){client.Dispose();}
 }
}
