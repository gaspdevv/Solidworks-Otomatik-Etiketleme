using System;
using System.Drawing;
using System.Windows.Forms;
namespace Etiket.SolidWorks
{
 internal sealed class KayitKurtarmaPenceresi:Form
 {
  readonly KayitKurtarmaIslemleri islemler;readonly IptalGonderimSirasi iptaller;
  readonly Func<KaydetmeIslemi> siradakiIslem;
  readonly Func<Guid,bool> siradanCikar;
  Guid? gosterilenIslemId;
  readonly Button cikar=new Button{Text="Sıradan çıkar",AutoSize=true};
  readonly Label siradaki=new Label{Dock=DockStyle.Top,Height=42,AutoEllipsis=true,Padding=new Padding(10,6,10,6)};
  readonly TextBox liste=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill};
  readonly Button dugme=new Button{Text="Güvenli işlemleri toparla",AutoSize=true};bool mesgul;
  public KayitKurtarmaPenceresi(KayitKurtarmaIslemleri islemler,IptalGonderimSirasi iptaller,Func<KaydetmeIslemi> siradakiIslem,Func<Guid,bool> siradanCikar)
  {
   this.islemler=islemler;this.iptaller=iptaller;
   this.siradakiIslem=siradakiIslem;this.siradanCikar=siradanCikar;Text="Otomatik Etiketleme — Kayıtları toparla";
   Size=new Size(760,470);MinimumSize=new Size(550,350);StartPosition=FormStartPosition.CenterScreen;AutoScaleMode=AutoScaleMode.Dpi;
   var bilgi=new Label{Dock=DockStyle.Top,Height=65,Padding=new Padding(10),Text="Sıradan çıkar yalnızca CAD yazımı başlamamış işlemi durdurur. Güvenli işlemleri toparla, doğrulanmış sonuçları aynı işlem kimliğiyle merkeze gönderir."};
   var alt=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,Padding=new Padding(8)};
   var yenile=new Button{Text="Yenile",AutoSize=true};yenile.Click+=(s,e)=>Yenile();
   alt.Controls.Add(cikar);alt.Controls.Add(dugme);alt.Controls.Add(yenile);Controls.Add(liste);Controls.Add(alt);Controls.Add(siradaki);Controls.Add(bilgi);
   cikar.Click+=(s,e)=>
   {
    if(!gosterilenIslemId.HasValue)return;
    var ayrildi=siradanCikar(gosterilenIslemId.Value);
    Yenile(ayrildi?"İşlem sıradan çıkarıldı. Dosya ve işlem günlüğü korundu.":"Bu işlem artık yazım sırasında değil. Liste yenilendi.");
   };
   dugme.Click+=async(s,e)=>{if(mesgul)return;mesgul=true;dugme.Enabled=false;
    try{liste.Text="Merkez ve dosya kanıtları kontrol ediliyor…";await iptaller.Baslat();if(!IsDisposed)liste.Text=islemler.Listele()+Environment.NewLine+Environment.NewLine+iptaller.SonDurum;}
    catch(Exception h){if(!IsDisposed)liste.Text="İşlemler korundu: "+h.Message;}
    finally{mesgul=false;if(!IsDisposed){dugme.Enabled=true;SirayiGoster();}}};
   FormClosing+=(s,e)=>{if(mesgul){e.Cancel=true;return;}};Yenile();
  }
  void SirayiGoster()
  {
   var i=siradakiIslem();
   gosterilenIslemId=i?.IslemId;
   siradaki.Text=i==null?"Yazım sırasından çıkarılabilecek işlem yok.":"Yazım sırasındaki işlem  "+System.IO.Path.GetFileName(i.GercekDosya)+"  "+i.IslemId;
   cikar.Enabled=i!=null;
  }
  void Yenile(string bilgi=null)
  {
   if(mesgul)return;
   SirayiGoster();
   try{liste.Text=(bilgi==null?"":bilgi+Environment.NewLine+Environment.NewLine)+islemler.Listele()+Environment.NewLine+Environment.NewLine+iptaller.SonDurum;}
   catch(Exception h){liste.Text="Günlük okunamadı. "+h.Message;}
  }
 }
}
