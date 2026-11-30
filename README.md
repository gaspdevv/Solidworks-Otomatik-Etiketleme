# SolidWorks Co-Pilot

SolidWorks içinde ürün kartı hazırlamak, teknik dosyaları toplamak ve ürünleri Odoo'ya yayımlamak için kullanılan Co-Pilot uzantıları. Bu depoda Windows uzantısının kaynakları, Odoo modülü, kurulum araçları ve delikli plaka pilotu bulunur.

| Bileşen | Sürüm |
| --- | --- |
| Temel Co-Pilot paketi | 2026.11.26.3, SolidWorks 2020 ve 2023 için ayrı paket |
| Bu depodaki CAD pilotu | 2026.11.30.1 |
| Odoo modülü | Odoo 20 |

- Ürün kartındaki açıklama, revizyon ve diğer dolu alanlar belge özelliklerine yazılır.
- Parça ve montaj dosyaları Drive'a aktarılabilir. Montaj yayını alt bileşenleri okuyabilir.
- Odoo'da teknik dosyalar biçime göre gösterilir. Aynı referansa ait PDF, STEP, DXF, Parasolid, STL, SolidWorks ve eDrawings varyantları ürünün **Teknik dosyalar** sekmesinden indirilebilir.
- Temel Co-Pilot ayrıca teknik resim, montaj BOM ve Excel satın alma listesi araçlarını içerir. Dosya numarası [Otomatik Etiketleme](https://github.com/gaspdevv/Solidworks-Otomatik-Etiketleme) eklentisi tarafından verilir.
- Delikli plaka pilotu ölçüleri önizler, SolidWorks'te kaydedilmemiş bir parça açar. Örnek komut ve kontrol adımları [pilot kılavuzunda](PILOT.md).

## Kaynaktan kurulum paketi hazırlama

Windows x64, .NET SDK 10, .NET Framework 4.8 Developer Pack ve lisansınızla eriştiğiniz **2026.11.26.3 Co-Pilot temel paketi** gerekir. Bu depo kendi uzantılarımızı içerir. Temel Co-Pilot'un ürün kartı ve ana eklenti DLL'lerini, SolidWorks API dosyalarını ve çalıştırma lisanslarını yetkili paketten sağlayın. Temel paket, `dist/addin-v24` dizinine kadar açılmış olmalı.

```powershell
.\PaketHazirla.ps1 -TemelPaket 'C:\Kurulum\CoPilot-2026.11.26.3\SolidWorks2020' -SolidWorks 2020 -Hedef 'C:\Kurulum\CoPilot-Pilot2020'
```

2023 için temel paketin 2023 klasörünü seçip `-SolidWorks 2023` kullanın. Betik yalnız tanınan temel eklentiyi kabul eder, yeni paketi derler, dosya özetlerini oluşturur ve kurulumu doğrulama modunda çalıştırır. Çıktı klasörünü kalıcı konumda tutun. İstemcide SolidWorks'ü kapatın ve o klasördeki `KURULUM.cmd` dosyasını çalıştırın. Yönetici izni COM kaydı için gerekir.

## Odoo'yu ve Drive'ı bağlama

1. `odoo/pronom_copilot` klasörünü Odoo 20 sunucusundaki ek modül dizinine kopyalayın. Dizin Odoo'nun `addons_path` ayarında yer almalı. Odoo'yu yeniden başlatın, Uygulamalar listesini yenileyin ve **Pronom Co-Pilot Ürün Yayınlama** modülünü kurun. Güncellemede önce Odoo veritabanını ve filestore'u yedekleyin, mevcut özel ürün formuyla modülün teknik dosyalar sekmesini test edin.
2. Modüldeki **Co-Pilot ürün yayınlama** grubunu yetkili Odoo kullanıcılarına verin. Her kullanıcının ilgili şirket ve ürünler için gerekli erişimi olmalı.
3. İstemci Windows kullanıcısında aşağıdaki değişkenleri kendi ortamınıza göre ayarlayın. Değişiklikten sonra SolidWorks'ü yeniden açın ve Co-Pilot'ta Odoo hesabını bağlayın. Hesap parolası yerel Windows kullanıcısına bağlı olarak saklanır.

| Ortam değişkeni | Değer |
| --- | --- |
| `COPILOT_ODOO_URL` | Odoo ana adresi. Varsayılan `http://127.0.0.1:8069`. |
| `COPILOT_ODOO_DB` | Odoo veritabanı adı. |
| `COPILOT_DRIVE_ROOT` | Drive aktarımındaki yayın klasörünün tam yolu. |
| `COPILOT_PROJECTS_ROOT` | Teknik dosya taraması için isteğe bağlı ortak proje klasörü. |

Delikli plaka pilotu yerel CAD komutunu çalıştırır. Genel sohbet ve farklı CAD komutları, temel Co-Pilot paketindeki hesap ve sağlayıcı bağlantısını kullanır.

## Kontrol

Test montajı ve test Odoo veritabanı kullanın. Delikli plakanın gövdesini ve ölçülerini SolidWorks'te doğrulayın. Ardından bir ürünü aynı referanslı iki DXF ile yayımlayın ve iki dosyanın da aynı ürün kartından indirildiğini kontrol edin. Güncelleme kabulünde ürün kartı uygulamasını, montaj yayını ve mevcut sohbet akışını da sınayın.
