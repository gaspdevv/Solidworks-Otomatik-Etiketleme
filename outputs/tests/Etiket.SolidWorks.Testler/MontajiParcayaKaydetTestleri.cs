using System;
using System.IO;
using Etiket.SolidWorks;

partial class Program
{
 static void MontajiParcayaKaydetTestleri()
 {
  Kontrol(DisAktarimKurali.YerelBelgeTuru("SOLIDWORKS Parçası (*.prt;*.SLDPRT)")=="P","Yerel parça filtresi.");
  Kontrol(DisAktarimKurali.YerelBelgeTuru("SOLIDWORKS Assembly (*.asm;*.sldasm)")=="M","Yerel montaj filtresi.");
  foreach(var filtre in new[]{"STEP (*.step;*.stp)","Tüm dosyalar (*.*)","SOLIDWORKS (*.sldprt;*.sldasm)"})
   Kontrol(DisAktarimKurali.YerelBelgeTuru(filtre)==null,"Harici veya belirsiz filtre yerel hedef bildiremez.");
  Kontrol(!DisAktarimKurali.MontajdanParcayaMi("P","M"),"Parçadan montaja ters dönüşüme izin verilmez.");

  foreach(var durum in new[]{"basari","bos-olay","yanlis-yol","yanlis-kimlik","dosya-yok","yanlis-post-turu","kaynak-dosya"})
  {
   var kok=new DirectoryInfo(AppContext.BaseDirectory);
   while(kok!=null&&!File.Exists(Path.Combine(kok.FullName,"outputs","SolidWorksEtiketleme.slnx")))kok=kok.Parent;
   var alan=Path.Combine(kok.FullName,"work","std-test",Guid.NewGuid().ToString("N"));
   Directory.CreateDirectory(alan);
   var kaynak=Path.Combine(alan,"Orijinal.STEP.SLDASM");
   File.WriteAllText(kaynak,"Kaynak");
   var servis=new SahteServis();
   var gunluk=new KaliciIslemGunlugu(Path.Combine(alan,"gunluk"));
   var yonetici=new KaydetmeIslemYoneticisi(servis,gunluk);
   var pencere=new NativeAdDenemeIslemi(yonetici);
   pencere.Hazirla("M",alan,true,true);
   var montaj=pencere.IslemId;
   pencere.IptalEt();
   var ad=pencere.Hazirla("P",alan,true,true);
   var islem=pencere.KaydaAktar(alan,ad);
   Kontrol(islem.BelgeTuru=="P"&&islem.IslemId!=montaj&&Path.GetExtension(islem.GercekDosya)==".SLDPRT","Hedef yalnızca yeni parça etiketi alır.");
   Kontrol(gunluk.Oku(montaj).Asama=="Iptal"&&servis.IptalEdilen.Contains(montaj),"Kullanılmayan montaj rezervasyonu iptal edilir.");

   var kayit=new StandartKayitYoneticisi(yonetici,gunluk);
   kayit.Hazirla(islem,kaynak,"M");
   if(durum!="dosya-yok")File.WriteAllText(islem.GercekDosya,"Parça çıktısı taklidi");
   var basari=durum=="basari";
   var olay=durum=="bos-olay"?"":durum=="kaynak-dosya"?kaynak:islem.GercekDosya;
   var model=durum=="yanlis-yol"?Path.Combine(alan,"Diger.SLDASM"):kaynak;
   var kimlik=durum=="yanlis-kimlik"?Guid.NewGuid().ToString("D"):islem.IslemId.ToString("D");
   Action post=()=>kayit.Kaydedildi(durum=="yanlis-post-turu"?0:2,olay,model,kimlik);
   if(basari){post();post();}
   else Hata(post,"Doğrulanmamış dönüşüm onaylanamaz: "+durum);
   Kontrol(servis.OnayCagrisi==(basari?1:0)&&!servis.Onaylanan.Contains(montaj),"Yalnızca doğrulanan parça, bir kez onaylanır.");
   Kontrol(gunluk.Oku(islem.IslemId).Asama==(basari?"Onaylandi":"NativeYazimBasladi"),"Belirsiz sonuç aynı işlem kimliğiyle korunur.");
   Kontrol(File.ReadAllText(kaynak)=="Kaynak","Kaynak dosya korunur.");
  }
 }
}
