using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
namespace Etiket.SolidWorks
{
 // Kalıcı onay ve iptal niyetlerini ortak bir işçiyle merkeze iletir.
 // COM/CAD/numara ayirma yok; eksik ag yaniti yerel gunlugu silmez.
 public sealed class IptalGonderimSirasi:IDisposable
 {
  readonly KaliciIslemGunlugu gunluk; readonly Func<IAdServisi> servisAc;
  readonly object kapisi=new object(); bool kapali,tekrarIste; Task isci;
  readonly bool onaylariGonder;
  public string SonDurum {get;private set;}="Henüz kontrol edilmedi.";
  public IptalGonderimSirasi(KaliciIslemGunlugu gunluk,Func<IAdServisi> servisAc,bool onaylariGonder=false)
  {this.gunluk=gunluk;this.servisAc=servisAc;this.onaylariGonder=onaylariGonder;}
  public Task Baslat()
  {
   lock(kapisi)
   {
    if(kapali)return Task.CompletedTask;
    if(isci!=null){tekrarIste=true;return isci;}
    return isci=Task.Run((Action)IsciyiCalistir);
   }
  }
  void IsciyiCalistir()
  {
   while(true)
   {
    Calis();
    lock(kapisi)
    {
     if(kapali||!tekrarIste){isci=null;return;}
     tekrarIste=false;
    }
   }
  }
  void Calis()
  {
   try
   {
    var adaylar=gunluk.BekleyenleriOku((id,h)=>KayitOlayTanisi.Yaz("GunlukIncelemeGerekli","islem="+id+" "+h.Message)).Where(i=>i.Asama=="IptalBekliyor"||(onaylariGonder&&KayitSonucuToparlama.Uygun(i))).Select(i=>i.IslemId).ToArray();
    if(adaylar.Length==0){SonDurum="Gönderilecek işlem sonucu yok.";return;}
    var elle=0;var bekleyen=0;var s=servisAc();
    try
    {
     var toparlama=new KayitSonucuToparlama(gunluk,new KaydetmeIslemYoneticisi(s,gunluk));
     foreach(var id in adaylar)
     {
      lock(kapisi){if(kapali)return;}
      using(var sahiplik=new Mutex(false,@"Global\Pronom.KayitSonucu."+id.ToString("N")))
      {
       bool sahip;
       try{sahip=sahiplik.WaitOne(0);}
       catch(AbandonedMutexException){sahip=true;}
       if(!sahip){bekleyen++;continue;}
       KaydetmeIslemi i=null;
       try
       {
        i=gunluk.Oku(id);
        if(onaylariGonder&&KayitSonucuToparlama.Uygun(i))
        {
         var sonuc=toparlama.Tamamla(id,dosyayiMerkezBoyuncaKilitle:false);
         KayitOlayTanisi.Yaz("ArkaPlanKayitSonucu","islem="+id+" asama="+sonuc.Asama);
        }
        else if(i.Asama=="IptalBekliyor")
        {
         if(KayitDosyaKaniti.Var(i)||!string.IsNullOrEmpty(i.GercekDosya))
         {elle++;KayitOlayTanisi.Yaz("IptalElleInceleme","islem="+id);continue;}
         s.IptalEt(id);
         i.Asama="Iptal";gunluk.Yaz(i);
         KayitOlayTanisi.Yaz("ArkaPlanIptalTamamlandi","islem="+id);
        }
       }
      catch(MerkeziIslemBulunamadiHatasi)
      {
       i.Asama=i.Asama=="IptalBekliyor"?"IptalMerkezdeBulunamadi":"KayitMerkezdeBulunamadi";
       gunluk.Yaz(i);elle++;
       KayitOlayTanisi.Yaz(i.Asama,"islem="+id+" ad="+i.AyrilanDosyaAdi);
      }
      catch(Exception h)
      {
       bekleyen++;
       KayitOlayTanisi.Yaz("ArkaPlanSonucBekliyor","islem="+id+" hata="+h);
      }
      finally{sahiplik.ReleaseMutex();}
      }
     }
     SonDurum="Merkez sonuçları kontrol edildi. Bekleyen: "+bekleyen+". İnceleme gereken: "+elle+".";
    }
    finally{(s as IDisposable)?.Dispose();}
   }
   catch(Exception h){SonDurum="Merkez sonucu bekliyor: "+h.Message;KayitOlayTanisi.Yaz("ArkaPlanIptalBekliyor",h.ToString());}
  }
  public void Dispose(){lock(kapisi)kapali=true;}
 }
 public sealed class KayitKurtarmaIslemleri
 {
  readonly KaliciIslemGunlugu gunluk;readonly Func<IAdServisi> servisAc;
  public KayitKurtarmaIslemleri(KaliciIslemGunlugu gunluk,Func<IAdServisi> servisAc){this.gunluk=gunluk;this.servisAc=servisAc;}
  public string Listele()
  {
   var okunamayanlar=new List<string>();
   var liste=gunluk.BekleyenleriOku((id,h)=>okunamayanlar.Add(id+" | Günlük okunamadı; inceleme gerekli.")).ToArray();
   if(liste.Length==0&&okunamayanlar.Count==0)return "Bekleyen işlem yok.";
   return string.Join(Environment.NewLine+Environment.NewLine,liste.Select(i=>i.IslemId+" | "+i.AyrilanDosyaAdi+" | "+i.Asama+Environment.NewLine+
    ((i.Asama=="IptalMerkezdeBulunamadi"||i.Asama=="KayitMerkezdeBulunamadi")?"Merkezde işlem bulunamadı. API adresi ve veritabanı geçmişi incelenmeli. Otomatik tekrar durduruldu.":i.Asama=="IptalBekliyor"?"Dosya yazımı başlamamış iptal, merkez yanıtını bekliyor.":KayitSonucuToparlama.Uygun(i)?"Dosya kanıtı eşleşirse aynı kimlikle toparlanabilir.":!string.IsNullOrEmpty(i.KuyruktanAyrilmaNedeni)?"Sıradan çıkarıldı. "+i.KuyruktanAyrilmaNedeni+" İşlem günlüğü ve rezervasyon inceleme için korundu.":"Yazım/işlem durumu belirsiz. Otomatik silinmez veya yeniden kaydedilmez.")).Concat(okunamayanlar));
  }
  public string Toparla()
  {
   var ids=gunluk.BekleyenleriOku().Where(KayitSonucuToparlama.Uygun).Select(i=>i.IslemId).ToArray();
   if(ids.Length==0)return "Kanıtla toparlanabilecek kayıt yok. İptaller arka planda gönderiliyor; belirsiz yazımlar korundu.";
   var s=servisAc();var sonuclar=new List<string>();
   try
   {
    var y=new KaydetmeIslemYoneticisi(s,gunluk);
    foreach(var id in ids)
     try{var i=new KayitSonucuToparlama(gunluk,y).Tamamla(id);sonuclar.Add(id+" : "+i.Asama);}
     catch(Exception h){sonuclar.Add(id+" : Korundu. "+h.Message);}
   }finally{(s as IDisposable)?.Dispose();}
   return string.Join(Environment.NewLine+Environment.NewLine,sonuclar);
  }
 }
}
