using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace Pronom.Kurulum
{
 public sealed class PaketDosyasi {public string Ad{get;set;} public string SHA256{get;set;}}
 public sealed class KurulumBilgisi
 {
  public string Dugme{get;set;}
  public string Baslik{get;set;}
  public string Aciklama{get;set;}
 }
 public static class KurulumCekirdegi
 {
  public const string AddinGuid="{ADC907D3-B1B5-4EAB-9C3A-0B1885FB416C}";
  public const string EskiDll="92AFB675607548987A61F6F634A8AE2BB317A74683FA3B7BE2F5B0DE1B395E69";
  public const string PerformansDll="577227B6B52A5A94A2C354A5C25A359935FEA102E69FFC582DC394B48B053AD0";
  public const string DxfDll="650EC98C440A4D338DDB98D0F141E5F01FDFC24A7DD4CA3F64DF2155C3957B6C";
  public const string Kaydet25Dll="32DC633E46AAAD428B3516EA8D559E4D47810B5A13B11B9A0E696409A44D6983";
  public const string Kaydet26Dll="B6E859FCE2A8F41FB241F49205E2498D754EBC051570AAE65628832D63CB42E9";
  public const string Kaydet27Dll="10335C585CA6B439099F3930259DBF0CC0A3FF0F0037591AC340C7E14BBA4D7B";
  public const string Kaydet28Dll="6751FDB06B8701D9A36925CA12B123B475EE1EA25E6E826C3F01B052BE1B4EAA";
  public const string Kaydet29Dll="E2B39771BFE8CADEA1634211976C7C24EF293F8019273A8C61C59406F262F071";
  public const string Kaydet30Dll="33A45CA40F822B25D8156291947F835ACCFF4DCFF0D19F6DE6E2E45862A1FB0A";
  public const string Kaydet31Dll="B3124BDE48EB0D5A5AAD3CE8D35C8A9CC1995CF56793AACCE5F4F49CB8EE2407";
  public const string Kaydet32Dll="F2D3145A828003F7D40B569D5C253415760DB3223A25C74157623CE57818DC51";
  public const string Kaydet33Dll="FEE4AFDD9BAC14D41795103AE4338B61434C7839B4590089D9F2E34564FCE8A7";
  public const string Kaydet34IlkDll="73FCC77105F23FE5C13FCCCE22EBF98620A14624D56EC3C9E255D5BC0F5A54AE";
  public const string Kaydet34R2Dll="D1EF0F5AB54CC773F1E3B2D0F4F99C313DB7045508B817DF42AE91297D4DC749";
  public const string Kaydet35Dll="6A7CE5D23F3E59A9E92630B6E5AE2703BA5B5F4F94752CC30214F86EBBD6AB03";
  public const string Kaydet36Dll="EE5A2FA28A38954CC7E862F269BD939DDD82F952F7E3B9226DBD123751ABDA8F";
  public const string Kaydet37Dll="ADC8B4A9CBA985BEED59CF9BC3ED87F609B40E1C0BBAF8705BB1549CF6A32F50";
  public const string Kaydet38IlkDll="574D35307E60310D6E24E406F67388BCF4B9BD5635141AC965EE09A0BBD382BF";
  public const string Kaydet38R2Dll="E6C2E4AA4142025CA4610DEA5236E5C1EE7532175A52FCAE5E38E5D89BAEEADA";
  public const string YeniDll="4D6649C363F35555EA0582C85F5A30F0ECA691DDC7AA5516B316B15533A97AD3";
  public static bool BilinenDllMi(string hash)=>hash==EskiDll||hash==PerformansDll||hash==DxfDll||hash==Kaydet25Dll||hash==Kaydet26Dll||hash==Kaydet27Dll||hash==Kaydet28Dll||hash==Kaydet29Dll||hash==Kaydet30Dll||hash==Kaydet31Dll||hash==Kaydet32Dll||hash==Kaydet33Dll||hash==Kaydet34IlkDll||hash==Kaydet34R2Dll||hash==Kaydet35Dll||hash==Kaydet36Dll||hash==Kaydet37Dll||hash==Kaydet38IlkDll||hash==Kaydet38R2Dll||hash=="EB4FAEA2E5C47AB6F07C8CE010943EB21BC54A1AACB5A7E9DF75D708FB4CC8E9"||hash=="AB3D2CC23FE38350872D8CAA1241E009F2E8C70D7E3801B1E845AD5B61B2DD9A"||hash=="ADCA8D51EC9679F18FDB3D931BC57EE9CFFCE301E1FC4BCB86C7A4C78942209F"||hash=="EFEE291F926357AE0DD3F0238CA514DFB4C1C686CF35EED5057D0DBDC930D745"||hash==YeniDll;
  public static int[] SolidWorksKurulumYillari(Func<int,string> klasorOku,Func<string,bool> dosyaVar)
  {
   if(klasorOku==null||dosyaVar==null)throw new ArgumentNullException();
   return new[]{2020,2021,2022,2023,2027}.Where(yil=>
   {
    var klasor=klasorOku(yil);
    return !string.IsNullOrWhiteSpace(klasor)&&dosyaVar(Path.Combine(klasor,"SLDWORKS.exe"));
   }).ToArray();
  }
  public static KurulumBilgisi KurulumDurumu(string kayitHash,bool hedefVar,bool hazir,bool paketSaglam)
  {
   if(kayitHash!=null&&!BilinenDllMi(kayitHash))throw new IOException("Mevcut eklenti sürümü tanınmıyor; dosyalar değiştirilmedi.");
   if(kayitHash==null&&!hedefVar)return new KurulumBilgisi{Dugme="Kur",Baslik="Eklentiyi kullanıma hazır hale getirin",Aciklama="İlk kurulum yapılacak."};
   if(hazir)return new KurulumBilgisi{Dugme="Kontrol et",Baslik="Pronom güncel",Aciklama="Güncel sürüm kurulu. Bağlantı ayarlarını düzenleyebilirsiniz."};
   if(BilinenDllMi(kayitHash)&&(kayitHash!=YeniDll||paketSaglam))return new KurulumBilgisi{Dugme="Güncelle",Baslik="Pronom'u güncelleyin",Aciklama=kayitHash!=YeniDll?"SolidWorks 2020–2023 ve 2027 için güncel eklenti kurulacak.":"Eklenti güncel. Kurulum ve bağlantı araçları güncellenecek."};
   return new KurulumBilgisi{Dugme="Onar",Baslik="Pronom kurulumunu tamamlayın",Aciklama="Eksik dosyalar veya eklenti kaydı onarılacak."};
  }
  public static string Hash(string yol){using(var s=File.OpenRead(yol))using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(s)).Replace("-","");}
  public static string AltYol(string kok,string ad)
  {
   if(string.IsNullOrWhiteSpace(ad)||Path.IsPathRooted(ad)||ad.IndexOf(':')>=0)throw new IOException("Paket dosya yolu geçersiz.");
   var root=Path.GetFullPath(kok).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
   var result=Path.GetFullPath(Path.Combine(root,ad.Replace('/',Path.DirectorySeparatorChar)));
   if(!result.StartsWith(root,StringComparison.OrdinalIgnoreCase))throw new IOException("Paket klasör dışına çıkamaz.");
   return result;
  }
  public static void BaglantisizDizin(string path)
  {
   for(var d=new DirectoryInfo(Path.GetFullPath(path));d!=null;d=d.Parent)
    if(d.Exists&&(d.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Kurulum yolunda yönlendirilmiş klasör var: "+d.FullName);
  }
  public static Uri ApiAdresi(string metin)
  {
   if(!Uri.TryCreate((metin??"").Trim().TrimEnd('/')+"/",UriKind.Absolute,out var u)
    ||(u.Scheme!="http"&&u.Scheme!="https")||!string.IsNullOrEmpty(u.UserInfo)||!string.IsNullOrEmpty(u.Query)||!string.IsNullOrEmpty(u.Fragment)||u.AbsolutePath!="/")
    throw new ArgumentException("Merkez adresini http://127.0.0.1:5082 biçiminde yazın.");
   if(u.Host=="0.0.0.0")throw new ArgumentException("Merkezin belirli adresini yazın.");
   return u;
  }
  public static PaketDosyasi[] Liste()
  {
   using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Pronom.Paket.json"))
   using(var r=new StreamReader(s,Encoding.UTF8))return new JavaScriptSerializer().Deserialize<PaketDosyasi[]>(r.ReadToEnd());
  }
  public static void PaketiAc(string hedef)
  {
   BaglantisizDizin(hedef);
   Directory.CreateDirectory(hedef);
   var liste=Liste();var adlar=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   if(liste.Length<6)throw new IOException("Kurulum paketi eksik.");
   using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Pronom.Paket.zip"))
   using(var zip=new ZipArchive(s,ZipArchiveMode.Read))
   {
    long boyut=0;
    foreach(var e in zip.Entries)
    {
     var yol=AltYol(hedef,e.FullName);
     var kayit=liste.SingleOrDefault(x=>string.Equals(x.Ad,e.FullName,StringComparison.OrdinalIgnoreCase));
     if(kayit==null||!adlar.Add(e.FullName)||e.Length>40*1024*1024||(boyut+=e.Length)>100*1024*1024)throw new IOException("Paket içeriği uyuşmuyor.");
     BaglantisizDizin(Path.GetDirectoryName(yol));Directory.CreateDirectory(Path.GetDirectoryName(yol));
     using(var input=e.Open())using(var output=new FileStream(yol,FileMode.CreateNew,FileAccess.Write,FileShare.None))input.CopyTo(output);
     if(Hash(yol)!=kayit.SHA256)throw new IOException("Dosya özeti uyuşmuyor: "+e.FullName);
    }
   }
   if(adlar.Count!=liste.Length)throw new IOException("Paket dosyaları eksik.");
   if(Hash(AltYol(hedef,"Pronom.SolidWorks.dll"))!=YeniDll)throw new IOException("Eklenti DLL dosyası doğrulanamadı.");
  }
  public static void MakineDosyalari(string kaynak,string hedef,Action<string> kaydet,Action<string> geriKaydet,Action kapaliMi,Action<string,string> kopyala=null)
  {
   kapaliMi();BaglantisizDizin(hedef);Directory.CreateDirectory(hedef);
   var dll=Path.Combine(hedef,"Pronom.SolidWorks.dll");
   if(File.Exists(dll)&&!BilinenDllMi(Hash(dll)))throw new IOException("Bu klasörde tanınmayan Pronom DLL var; üzerine yazılmadı.");
   var backup=AltYol(hedef,"Yedekler/"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(backup);
   var once=new Dictionary<string,bool>();var degisen=new List<string>();
   Action<string,string> copy=kopyala??((a,b)=>File.Copy(a,b,true));
   foreach(var f in Liste())
   {
    var src=AltYol(kaynak,f.Ad);if(Hash(src)!=f.SHA256)throw new IOException("Kurulum kaynağı değişmiş: "+f.Ad);
    var dst=AltYol(hedef,f.Ad);BaglantisizDizin(Path.GetDirectoryName(dst));
    if(File.Exists(dst)&&(File.GetAttributes(dst)&FileAttributes.ReparsePoint)!=0)throw new IOException("Yönlendirilmiş dosya üzerine kurulamaz.");
    once[f.Ad]=File.Exists(dst);
    if(once[f.Ad]){var old=AltYol(backup,f.Ad);Directory.CreateDirectory(Path.GetDirectoryName(old));File.Copy(dst,old,false);}
   }
   try
   {
    foreach(var f in Liste())
    {
     kapaliMi();var dst=AltYol(hedef,f.Ad);Directory.CreateDirectory(Path.GetDirectoryName(dst));degisen.Add(f.Ad);copy(AltYol(kaynak,f.Ad),dst);
     if(Hash(dst)!=f.SHA256)throw new IOException("Kopyalanan dosya uyuşmuyor: "+f.Ad);
    }
    kapaliMi();kaydet(dll);
   }
   catch(Exception hata)
   {
    kapaliMi();
    foreach(var ad in degisen)
    {
     var dst=AltYol(hedef,ad);
     if(once[ad])File.Copy(AltYol(backup,ad),dst,true);else if(File.Exists(dst))File.Delete(dst);
    }
    try{geriKaydet(dll);}catch(Exception geri){throw new IOException("Kurulum tamamlanamadı; COM geri dönüşü de kontrol edilmeli. Yedek: "+backup,new AggregateException(hata,geri));}
    throw new IOException("Kurulum tamamlanamadı; önceki dosyalar geri alındı. "+hata.Message,hata);
   }
  }
  public static void KullaniciAyarlari(string klasor,Uri adres,bool baslangic,Func<object> okuBaslangic,Action<object> yazBaslangic)
  {
   BaglantisizDizin(klasor);Directory.CreateDirectory(klasor);
   var dosyalar=new Dictionary<string,byte[]> {{"ApiAdresi.txt",new UTF8Encoding(false).GetBytes(adres.AbsoluteUri)}};
   foreach(var ad in new[]{"StandartKayit.acik","BagimsizKayit.acik","NativeAdDenemesi.acik","KayitOlayTanisi.acik"})dosyalar[ad]=new byte[]{49};
   var backup=AltYol(klasor,"AyarYedekleri/Setup-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(backup);
   var onceki=new Dictionary<string,byte[]>();var startup=okuBaslangic();
   foreach(var ad in dosyalar.Keys)
   {
    var p=AltYol(klasor,ad);
    if(File.Exists(p)&&(File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException("Yönlendirilmiş kullanıcı ayarı değiştirilemez.");
    onceki[ad]=File.Exists(p)?File.ReadAllBytes(p):null;
   }
   try
   {
    foreach(var kv in dosyalar)
    {
     var p=AltYol(klasor,kv.Key);var temp=p+"."+Guid.NewGuid().ToString("N")+".tmp";
     try{File.WriteAllBytes(temp,kv.Value);if(File.Exists(p))File.Replace(temp,p,AltYol(backup,kv.Key));else File.Move(temp,p);}
     finally{if(File.Exists(temp))File.Delete(temp);}
    }
    yazBaslangic(baslangic?1:0);
   }
   catch
   {
    foreach(var kv in onceki){var p=AltYol(klasor,kv.Key);if(kv.Value==null){if(File.Exists(p))File.Delete(p);}else File.WriteAllBytes(p,kv.Value);}
    yazBaslangic(startup);throw;
   }
  }
 }
}
