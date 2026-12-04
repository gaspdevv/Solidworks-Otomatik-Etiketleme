using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace Etiket.SolidWorks
{
    internal sealed class MontajAgaciKaydi
    {
        private sealed class Belge
        {
            internal IModelDoc2 Model;
            internal IntPtr Kimlik;
            internal string Ad;
            internal string KayitliYol;
            internal readonly List<IComponent2> Ornekler = new List<IComponent2>();
            internal readonly HashSet<Belge> AltBelgeler = new HashSet<Belge>();
            internal readonly HashSet<Belge> UstMontajlar = new HashSet<Belge>();
        }

        private readonly KaydetmeIslemYoneticisi yonetici;
        // Keep the parent documents alive while their new references are in memory.
        private readonly Dictionary<IntPtr, IModelDoc2> baglantisiBekleyen = new Dictionary<IntPtr, IModelDoc2>();
        private readonly Dictionary<IntPtr, KaydetmeIslemi> bekleyenEtiketler = new Dictionary<IntPtr, KaydetmeIslemi>();
        private readonly Dictionary<IntPtr, IModelDoc2> bekleyenBelgeler = new Dictionary<IntPtr, IModelDoc2>();
        private readonly Dictionary<IntPtr, Belge> belgeler = new Dictionary<IntPtr, Belge>();
        private readonly HashSet<(IntPtr, string)> tarananMontajlar = new HashSet<(IntPtr, string)>();
        private readonly HashSet<string> diskDosyalari = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private IModelDoc2 bekleyenAnaMontaj;
        private int bastirilan;

        internal MontajAgaciKaydi(KaydetmeIslemYoneticisi yonetici) { this.yonetici = yonetici; }

        internal string Kaydet(IModelDoc2 kok, string klasor)
        {
            var kaydedilen = 0;
            var baglantisiKaydedilen = 0;
            var belgeAdi = kok.GetTitle();
            bastirilan = 0;
            try
            {
                var montaj = (IAssemblyDoc)kok;
                if (montaj.GetEditTargetComponent() != null)
                    throw new IOException("Toplu kaydı başlatmadan önce bileşen düzenlemesinden çıkın.");
                if (bekleyenAnaMontaj != null && Kimlik(bekleyenAnaMontaj) == Kimlik(kok))
                {
                    var belirsiz = bekleyenEtiketler.Values.FirstOrDefault(islem => islem.Asama == "NativeYazimBasladi");
                    if (belirsiz != null)
                        throw new IOException("Önceki kaydın sonucu doğrulanamadı. Montajı kapatmadan ilgili dosyayı ve bağlantıyı denetleyin. İşlem: " + belirsiz.IslemId);
                }
                else if (bekleyenEtiketler.Count > 0 || baglantisiBekleyen.Count > 0)
                    throw new IOException("Başka bir montajın bekleyen toplu kaydı var. Önce o montaja dönüp sonucu kontrol edin.");
                bekleyenAnaMontaj = kok;
                if (montaj.GetLightWeightComponentCount() > 0)
                    montaj.ResolveAllLightWeightComponents(false);
                var ana = BelgeyiAl(kok, DiskYolu(kok.GetPathName(), false));
                var kokBilesen = kok.ConfigurationManager.ActiveConfiguration.GetRootComponent3(true);
                if (kokBilesen == null) throw new IOException("Etkin montaj ağacı okunamadı.");
                AltlariniOku(ana, kokBilesen);

                var sira = new List<Belge>();
                Sirala(ana, new HashSet<Belge>(), new HashSet<Belge>(), sira);
                var yeni = sira.Where(belge => belge.KayitliYol == null).ToList();
                var guncellenecek = new HashSet<Belge>(yeni.SelectMany(belge => belge.UstMontajlar));
                guncellenecek.UnionWith(sira.Where(belge => baglantisiBekleyen.ContainsKey(belge.Kimlik)));
                foreach (var belge in yeni.Concat(guncellenecek))
                    if (belge.Model.IsOpenedReadOnly())
                        throw new IOException("Salt okunur belgeye kayıt yapılamıyor: " + belge.Ad);

                foreach (var belge in sira)
                {
                    belgeAdi = belge.Ad;
                    if (belge.KayitliYol == null)
                    {
                        YeniBelgeyiKaydet(belge, klasor);
                        kaydedilen++;
                    }
                    else if (baglantisiBekleyen.ContainsKey(belge.Kimlik))
                    {
                        int hata = 0, uyari = 0;
                        if (!belge.Model.Save3((int)swSaveAsOptions_e.swSaveAsOptions_Silent, ref hata, ref uyari) || hata != 0)
                            throw new IOException("Montaj bağlantıları kaydedilemedi. SolidWorks hata kodu: " + hata);
                        baglantisiBekleyen.Remove(belge.Kimlik);
                        baglantisiKaydedilen++;
                    }
                }

                var sonuc = $"Tamamlandı. {kaydedilen} yeni dosya etiketlenip kaydedildi. " +
                    $"{diskDosyalari.Count} mevcut dosya adı korundu.";
                if (baglantisiKaydedilen > 0) sonuc += $" {baglantisiKaydedilen} montajın bağlantıları mevcut dosyasında kaydedildi.";
                if (bastirilan > 0) sonuc += $" Etkin yapılandırmada bastırılmış {bastirilan} bileşen geçildi.";
                return sonuc;
            }
            catch (Exception hata)
            {
                throw new IOException($"Toplu kayıt durdu. Bu çalıştırmada kaydedilen dosya: {kaydedilen}. " +
                    $"Kontrol edilecek belge: {belgeAdi}. {hata.Message}", hata);
            }
            finally
            {
                if (baglantisiBekleyen.Count == 0 && bekleyenEtiketler.Count == 0)
                    bekleyenAnaMontaj = null;
                belgeler.Clear();
                tarananMontajlar.Clear();
                diskDosyalari.Clear();
            }
        }

        private Belge BelgeyiAl(IModelDoc2 model, string kayitliYol)
        {
            var kimlik = Kimlik(model);
            if (belgeler.TryGetValue(kimlik, out var belge)) return belge;
            belge = new Belge { Model = model, Kimlik = kimlik, Ad = model.GetTitle(), KayitliYol = kayitliYol };
            belgeler.Add(kimlik, belge);
            return belge;
        }

        private void AltlariniOku(Belge ust, IComponent2 ornek)
        {
            if (!(ornek.GetChildren() is object[] cocuklar)) return;
            foreach (IComponent2 cocuk in cocuklar)
            {
                if (cocuk.IsSuppressed())
                {
                    bastirilan++;
                    continue;
                }

                var yol = DiskYolu(cocuk.GetPathName(), cocuk.IsVirtual);
                if (yol != null && string.Equals(Path.GetExtension(yol), ".sldprt", StringComparison.OrdinalIgnoreCase))
                    continue;
                var model = cocuk.GetModelDoc2() as IModelDoc2;
                if (model == null)
                    throw new IOException("Bileşen yüklenemedi: " + cocuk.Name2 + ". Montajı çözümlenmiş olarak açın.");
                var belge = BelgeyiAl(model, yol ?? DiskYolu(model.GetPathName(), cocuk.IsVirtual));
                belge.Ornekler.Add(cocuk);
                belge.UstMontajlar.Add(ust);
                ust.AltBelgeler.Add(belge);
                if (model.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY &&
                    tarananMontajlar.Add((belge.Kimlik, cocuk.ReferencedConfiguration ?? "")))
                    AltlariniOku(belge, cocuk);
            }
        }

        private string DiskYolu(string yol, bool sanal)
        {
            if (sanal || string.IsNullOrWhiteSpace(yol)) return null;
            if (diskDosyalari.Contains(yol)) return yol;
            if (!File.Exists(yol)) throw new IOException("Var olan dosya bağlantısı okunamadı: " + yol);
            diskDosyalari.Add(yol);
            return yol;
        }

        private static void Sirala(Belge belge, HashSet<Belge> ziyaret, HashSet<Belge> tamam, List<Belge> sira)
        {
            if (tamam.Contains(belge)) return;
            if (!ziyaret.Add(belge)) throw new IOException("Montaj ağacında döngü bulundu: " + belge.Ad);
            foreach (var alt in belge.AltBelgeler) Sirala(alt, ziyaret, tamam, sira);
            ziyaret.Remove(belge);
            tamam.Add(belge);
            sira.Add(belge);
        }

        private void YeniBelgeyiKaydet(Belge belge, string klasor)
        {
            if (!bekleyenEtiketler.TryGetValue(belge.Kimlik, out var islem))
            {
                var tur = belge.Model.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY ? "M" : "P";
                islem = yonetici.Baslat(tur, klasor, KaydetmeBicimi.StandartPencere);
                bekleyenEtiketler.Add(belge.Kimlik, islem);
                bekleyenBelgeler.Add(belge.Kimlik, belge.Model);
            }
            if (!DosyaAdiKurali.AyniYol(islem.HedefKlasor, klasor))
                throw new IOException("Ayrılmış etiketin hedef klasörü değiştirilemez: " + islem.HedefKlasor);
            if (islem.Asama == "NativeYazimBasladi")
                throw new IOException("Önceki kayıt sonucu belirsiz. Günlük korunuyor. İşlem: " + islem.IslemId);

            var hedef = yonetici.AdiAl(islem);
            yonetici.StandartKaydiHazirla(islem, Path.GetFileName(hedef));
            foreach (var ust in belge.UstMontajlar)
                baglantisiBekleyen[ust.Kimlik] = ust.Model;
            var sanal = belge.Ornekler.FirstOrDefault(ornek => ornek.IsVirtual);
            int hata = 0, uyari = 0;
            var basarili = sanal != null
                ? sanal.SaveVirtualComponent(hedef)
                : belge.Model.Extension.SaveAs(hedef, (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
                    (int)swSaveAsOptions_e.swSaveAsOptions_Silent, null, ref hata, ref uyari);

            if (!basarili || hata != 0 || !File.Exists(hedef) ||
                (belge.Ornekler.Count == 0 && !DosyaAdiKurali.AyniYol(belge.Model.GetPathName(), hedef)) ||
                belge.Ornekler.Any(ornek => ornek.IsVirtual || !DosyaAdiKurali.AyniYol(ornek.GetPathName(), hedef)))
                throw new IOException("Dosya veya montaj bağlantısı doğrulanamadı. SolidWorks hata kodu: " + hata +
                    ". İşlem kimliği: " + islem.IslemId);

            yonetici.DogrulanmisOtomatikKaydiTamamla(islem, hedef);
            bekleyenEtiketler.Remove(belge.Kimlik);
            bekleyenBelgeler.Remove(belge.Kimlik);
            baglantisiBekleyen.Remove(belge.Kimlik);
        }

        private static IntPtr Kimlik(IModelDoc2 model)
        {
            var kimlik = Marshal.GetIUnknownForObject(model);
            Marshal.Release(kimlik);
            return kimlik;
        }
    }
}
