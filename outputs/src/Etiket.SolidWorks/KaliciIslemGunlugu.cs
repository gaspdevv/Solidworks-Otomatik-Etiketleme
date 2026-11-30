using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Json;
namespace Etiket.SolidWorks
{
 public sealed class KaliciIslemGunlugu
 {
  readonly string klasor;
  public KaliciIslemGunlugu(string klasor){this.klasor=klasor;Directory.CreateDirectory(klasor);}
  string Yol(Guid id)=>Path.Combine(klasor,id.ToString("D")+".json");
  public void Yaz(KaydetmeIslemi islem)
  {
   var yol=Yol(islem.IslemId);var gecici=yol+"."+Guid.NewGuid().ToString("N")+".tmp";
   try
   {
    using(var dosya=new FileStream(gecici,FileMode.CreateNew,FileAccess.Write,FileShare.None))
    {new DataContractJsonSerializer(typeof(KaydetmeIslemi)).WriteObject(dosya,islem);dosya.Flush(true);}
    if(File.Exists(yol))File.Replace(gecici,yol,null);else File.Move(gecici,yol);
   }
   finally{if(File.Exists(gecici))File.Delete(gecici);}
  }
  public KaydetmeIslemi Oku(Guid id)
  {
   using(var dosya=new FileStream(Yol(id),FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
   {
    var sonuc=(KaydetmeIslemi)new DataContractJsonSerializer(typeof(KaydetmeIslemi)).ReadObject(dosya);
    if(sonuc.IslemId!=id)throw new InvalidDataException("İşlem günlüğü kimliği uyuşmuyor.");
    return sonuc;
   }
  }
  public IEnumerable<KaydetmeIslemi> BekleyenleriOku()=>BekleyenleriOku(null);
  internal IEnumerable<KaydetmeIslemi> BekleyenleriOku(Action<Guid,Exception> okunamadi)
  {
   foreach(var ad in Directory.GetFiles(klasor,"*.json"))
   {
    if(!Guid.TryParse(Path.GetFileNameWithoutExtension(ad),out var id))continue;
    KaydetmeIslemi islem;
    try{islem=Oku(id);}
    catch(Exception h) when(okunamadi!=null){okunamadi(id,h);continue;}
    if(islem.Asama!="Onaylandi"&&islem.Asama!="Iptal")yield return islem;
   }
  }
 }
}
