using System;
using System.IO;
namespace Etiket.SolidWorks
{
 public static class NativeKayitPenceresiKurali
 {
  public static bool Eslesiyor(string baslik,string dugme)
  {
   var b=(baslik??"").Trim();var d=(dugme??"").Replace("&","").Trim();
   return (string.Equals(b,"Farklı Kaydet",StringComparison.OrdinalIgnoreCase)||string.Equals(b,"Save As",StringComparison.OrdinalIgnoreCase))
    &&(string.Equals(d,"Kaydet",StringComparison.OrdinalIgnoreCase)||string.Equals(d,"Save",StringComparison.OrdinalIgnoreCase));
  }
 }
 // Önizleme veya gerçek kayıt için aynı rezervasyonu taşır; CAD yazımı dışarıda yapılır.
 public sealed class NativeAdDenemeIslemi
 {
  readonly KaydetmeIslemYoneticisi yonetici;
  KaydetmeIslemi bekleyen;readonly Action<KaydetmeIslemi> iptal;
  public NativeAdDenemeIslemi(KaydetmeIslemYoneticisi yonetici,Action<KaydetmeIslemi> iptal=null){this.yonetici=yonetici;this.iptal=iptal??yonetici.IptalEt;}
  public bool Aktif=>bekleyen!=null;
  public Guid IslemId=>bekleyen?.IslemId??Guid.Empty;
  public bool KaydaDevredildi {get;private set;}
  public string BelgeTuru=>bekleyen?.BelgeTuru;
  public string BekleyenAsama=>bekleyen?.Asama??"";
  public string Hazirla(string tur,string baslangicKlasoru,bool gercekKayit=false,bool standartKayit=false,bool hazirlikHatasindaIptal=false)
  {
   if(bekleyen!=null&&bekleyen.Asama=="IptalBekliyor")IptalEt();
   if(KaydaDevredildi)throw new InvalidOperationException("Önceki bağımsız kayıt işleminin sonucu bekleniyor; yeni numara ayrılmadı.");
   if(bekleyen==null)bekleyen=yonetici.Baslat(tur,baslangicKlasoru,standartKayit?KaydetmeBicimi.StandartPencere:gercekKayit?KaydetmeBicimi.BagimsizBilesen:KaydetmeBicimi.FarkliKaydet);
   if(bekleyen.BelgeTuru!=tur)throw new InvalidOperationException("Önce önceki pencere denemesinin iptalini tamamlayın.");
   try
   {
    return Path.GetFileName(yonetici.AdiAl(bekleyen,hedefiDogrula:!yonetici.ArkaPlanSonucu));
   }
   catch(Exception hazirlikHatasi) when(hazirlikHatasindaIptal)
   {
    // Pencere henüz açılmadı. Ayrılmış olabilecek numarayı aynı kimlikle
    // iptal kuyruğuna taşı ve sonraki pencerenin kendi işlemini başlatmasını sağla.
    try{IptalEt();}
    catch(Exception iptalHatasi)
    {
     KayitOlayTanisi.Yaz("NativeHazirlikIptalHatasi","islem="+IslemId+" "+iptalHatasi);
     throw new IOException(hazirlikHatasi.Message+" İşlem günlüğüne iptal yazılamadı. İşlem: "+IslemId,
      new AggregateException(hazirlikHatasi,iptalHatasi));
    }
    throw;
   }
  }
  public string HedefKlasoruBagla(string klasor){if(bekleyen==null)throw new InvalidOperationException("Rezervasyon yok.");return yonetici.HedefKlasoruBagla(bekleyen,klasor);}
  public KaydetmeIslemi KaydaAktar(string klasor,string dosyaAdi)
  {
   if(bekleyen==null||KaydaDevredildi)throw new InvalidOperationException("Kayıt zaten devredildi veya rezervasyon yok.");
   var ad=BagimsizDosyaAdiKurali.Tamamla(dosyaAdi,bekleyen.BelgeTuru);
   HedefKlasoruBagla(klasor);
   if(bekleyen.KaydetmeBicimi==KaydetmeBicimi.StandartPencere)yonetici.StandartKaydiHazirla(bekleyen,ad);else yonetici.BagimsizKaydiSirayaAl(bekleyen,ad);
   KaydaDevredildi=true;return bekleyen;
  }
  public void KayitSonucunuAl()
  {if(bekleyen==null)return;var son=yonetici.SonDurumuOku(bekleyen.IslemId);if(son.Asama=="Onaylandi"||son.Asama=="Iptal"){bekleyen=null;KaydaDevredildi=false;}}
  public void DevredileniBirak()
  {if(KaydaDevredildi){bekleyen=null;KaydaDevredildi=false;}}
  public void PencereIptaliniTamamla(bool iptalIstendi)
  {
   if(iptalIstendi&&!KaydaDevredildi)IptalEt();
  }
  public void IptalEt()
  {
   if(KaydaDevredildi)return; // Pencerenin programatik kapanışı, kayıt iptali değildir.
   if(bekleyen==null)return;
   iptal(bekleyen);bekleyen=null;
  }
 }
}
