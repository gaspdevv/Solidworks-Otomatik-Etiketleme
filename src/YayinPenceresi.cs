using System;
using System.Collections.Generic;
using System.Drawing;
using System.Collections;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Environment = System.Environment;
namespace Pronom.Copilot.Odoo {
 public static class CopilotMenu {
  internal static ISldWorks Application { get; private set; }
  public static void Attach(object launcherObject, object application) {
   if (application is ISldWorks hostApplication) Application = hostApplication;
   if (!(launcherObject is FlowLayoutPanel launcher) || launcher.Controls.ContainsKey("PronomDriveAktar"))
    return;
   var original = launcher.Controls.Cast<Control>().ToArray();
   var title = original.OfType<Label>().FirstOrDefault();
   if (title != null) title.Text = "Pronom Co-Pilot";
   foreach (var label in original.OfType<Label>().Where(label => label != title))
    label.Dispose();

   var export = new Button {
    Name = "PronomDriveAktar", Text = "Drive’a aktar", Height = 40,
    FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(18, 63, 92),
    ForeColor = Color.White, Font = new Font("Segoe UI", 10, FontStyle.Bold)
   };
   export.FlatAppearance.BorderSize = 0;
   var batchExport = new Button {
    Name = "PronomMontajDriveAktar", Text = "Montaj ağacını Drive’a aktar", Height = 40,
    FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(236, 243, 247),
    ForeColor = Color.FromArgb(18, 63, 92), Font = new Font("Segoe UI", 9, FontStyle.Bold)
   };
   batchExport.FlatAppearance.BorderColor = Color.FromArgb(193, 210, 220);
   var tip = new ToolTip();
   tip.SetToolTip(batchExport, "Ana montaj ve tüm alt bileşenler için PDF, STEP, SolidWorks ve eDrawings dosyaları oluşturur.");
   launcher.Disposed += (sender, args) => tip.Dispose();
   batchExport.Click += (sender, args) => {
    try {
     if (!(application is ISldWorks host) || !(host.ActiveDoc is ModelDoc2 model) || model.GetType() != 2)
      throw new InvalidOperationException("Tüm bileşenleri aktarmak için ana montajı açın.");
     MontajDrivePenceresi.Show(launcher, host, model);
    } catch (Exception error) {
     MessageBox.Show(launcher, error.Message, "Montaj aktarımı", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
   };
   export.Click += (sender, args) => {
    export.Enabled = false;
    try {
     if (!(application is ISldWorks host) || !(host.ActiveDoc is ModelDoc2 model))
      throw new InvalidOperationException("Drive’a aktarmak için bir parça veya montaj açın.");
     DriveAktarimi.Export(host, model, message => {
      export.Text = message;
      export.Refresh();
     });
     MessageBox.Show(launcher, "Dosyalar ortak Drive klasörüne aktarıldı.", "Drive aktarımı");
    } catch (Exception error) {
     MessageBox.Show(launcher, error.Message, "Drive aktarımı", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    } finally { export.Text = "Drive’a aktar"; export.Enabled = true; }
   };
   var account = new LinkLabel { Text = "Odoo hesabı", AutoSize = true, Margin = new Padding(3, 12, 3, 4) };
   account.LinkClicked += (sender, args) => YayinPenceresi.ConfigureAccount(launcher);
   var tools = new Label {
    Text = "Diğer araçlar", AutoSize = true, ForeColor = Color.FromArgb(72, 88, 103),
    Margin = new Padding(3, 16, 3, 4)
   };
   var product = original.OfType<Button>().FirstOrDefault(button => button.Text == "Ürün kartı");
   if (product != null) product.Text = "Ürün Kartı";
   launcher.SuspendLayout();
   launcher.Controls.Add(export);
   launcher.Controls.SetChildIndex(export, title == null ? 0 : 1);
   launcher.Controls.Add(batchExport);
   launcher.Controls.SetChildIndex(batchExport, launcher.Controls.IndexOf(export) + 1);
   if (product != null) launcher.Controls.SetChildIndex(product, launcher.Controls.IndexOf(batchExport) + 1);
   launcher.Controls.Add(tools);
   launcher.Controls.SetChildIndex(tools, launcher.Controls.IndexOf(batchExport) + (product == null ? 1 : 2));
   launcher.Controls.Add(account);
   Action resize = () => {
    int width = Math.Max(1, launcher.ClientSize.Width - launcher.Padding.Horizontal
     - SystemInformation.VerticalScrollBarWidth - 6);
    foreach (var button in launcher.Controls.OfType<Button>()) {
     button.AutoSize = false;
     button.MinimumSize = Size.Empty;
     button.Size = new Size(width, 40);
    }
   };
   launcher.ClientSizeChanged += (sender, args) => resize();
   resize();
   launcher.ResumeLayout();
   PronomTema.Menu(launcher, title, product, export, batchExport, tools, account);

  }
 }

 public static class UrunYayinlama {
  static IEnumerable<Control> Children(Control parent){foreach(Control c in parent.Controls){yield return c;foreach(var child in Children(c))yield return child;}}
  public static void Attach(Form owner,object modelObject,object fieldObject){
   var model=modelObject as ModelDoc2;var fields=fieldObject as IDictionary<string,TextBox>;if(fields==null||!fields.ContainsKey("Description"))return;
   var apply=Children(owner).OfType<Button>().FirstOrDefault(b=>b.Text=="Özel özelliklere uygula");if(apply==null||apply.Parent.Controls.ContainsKey("PronomOdooYayin"))return;
   var button=new Button{Name="PronomOdooYayin",Text="Ürünü Odoo’ya yayınla",AutoSize=true,Padding=new Padding(10,5,10,5),BackColor=Color.FromArgb(18,63,92),ForeColor=Color.White,FlatStyle=FlatStyle.Flat,Enabled=model!=null};apply.Parent.Controls.Add(button);apply.Parent.Controls.SetChildIndex(button,Math.Min(1,apply.Parent.Controls.Count-1));
   PronomTema.ProductCard(owner);
   button.Click+=(s,e)=>{try{
    string path=model.GetPathName();int kind=model.GetType();if((kind!=1&&kind!=2)||string.IsNullOrEmpty(path))throw new InvalidOperationException("Önce parçayı veya montajı kaydedin.");
    if(model.GetSaveFlag())throw new InvalidOperationException("Belgede kaydedilmemiş değişiklikler var. Önce kaydedin ve dışa aktarma dosyalarını yenileyin.");
    string code=YayinKurallari.DosyaKodu(path),name=fields["Description"].Text.Trim();if(name.Length==0)throw new InvalidOperationException("Ürün açıklamasına Odoo ürün adını girin.");

    using(var dialog=new YayinPenceresi(code,name,fields.ContainsKey("Revision")?fields["Revision"].Text:"",model)){
     if(dialog.ShowDialog(owner)==DialogResult.OK)owner.Close();
    }
   }catch(Exception error){MessageBox.Show(owner,error.Message,"Odoo ürün yayını",MessageBoxButtons.OK,MessageBoxIcon.Information);}};
  }
 }
 public sealed class YayinPenceresi:Form {
  readonly string code,name,revision;
  readonly ModelDoc2 model;
  static string DefaultServer => System.Environment.GetEnvironmentVariable("COPILOT_ODOO_URL") ?? "http://127.0.0.1:8069";
  static string DefaultDatabase => System.Environment.GetEnvironmentVariable("COPILOT_ODOO_DB") ?? "";
  string server=DefaultServer,database=DefaultDatabase;
  string login, password;
  Dictionary<string,object> fetchedPackage;
  Dictionary<string,object> inventorySnapshot;
  Func<Dictionary<string,object>> readFullDrivePackage;
  MontajYayini projectTree;
  Dictionary<string, Dictionary<string, string>> assemblyFiles;
  CancellationTokenSource assemblyCancellation;
  Dictionary<string,object> pendingTree;
  readonly Label status = new Label();
  TableLayoutPanel connectionTable;
  Control connectionPanel, connectionLabel;
  int connectionRow;
  readonly Label inventoryStatus = new Label { AutoSize = true, MaximumSize = new Size(345, 0) };
  readonly LinkLabel retryInventory = new LinkLabel { Text = "Seçenekleri yeniden yükle", AutoSize = true };
  readonly LinkLabel changeAccount = new LinkLabel { Text = "Odoo hesabı", AutoSize = true };
  readonly LinkLabel stopAssembly = new LinkLabel { Text = "Durdur", AutoSize = true, Visible = false };
  readonly Label driveFiles = new Label { AutoSize = true, MaximumSize = new Size(345, 0) };
  readonly Button publish = new Button();
  readonly ComboBox category = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Enabled = false };
  readonly FlowLayoutPanel operations = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
  readonly List<CategoryChoice> availableCenters = new List<CategoryChoice>();
  readonly List<ComboBox> centerRows = new List<ComboBox>();
  readonly CheckBox mto=new CheckBox{Text="(MTO) Sipariş Üzerine İkmal",AutoSize=true,Enabled=false};
  readonly CheckBox assemblyMass = new CheckBox { Text = "Montaj ağırlığı ve hacmini hesapla", AutoSize = true };
  int inventoryCompany;
  int originalCategory;
  bool originalMto, mtoAvailable;
  double massKg, volumeM3;
  double[] dimensionsMm;
  sealed class CategoryChoice {
   public int Id;
   public string Name;
   public override string ToString()=>Name;
  }
  static readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=100*1024*1024};
  static readonly string settings=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Pronom","CoPilotOdoo","ayar.json");
  OdooIstemcisi session;Dictionary<string,object> pending;bool running,loadingInventory,loadingFiles,done;
  public YayinPenceresi(string reference,string productName,string rev):this(reference,productName,rev,null){}
  internal YayinPenceresi(string reference,string productName,string rev,ModelDoc2 document){
   model=document;code=reference;name=productName;revision=rev;Text="Pronom | Odoo ürün yayını";Font=new Font("Segoe UI",10);Size=new Size(740,700);MinimumSize=new Size(620,480);BackColor=Color.White;MaximizeBox=false;MinimizeBox=false;StartPosition=FormStartPosition.CenterParent;
   PronomTema.Form(this);
   Height = Math.Min(Height, Screen.FromControl(this).WorkingArea.Height - 32);
   var shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(16) };
   shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 122));
   shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
   shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
   Controls.Add(shell);
   var banner = new PronomBaslik("SolidWorks’ten üretime, tek bir akışta", "ODOO YAYINI") { Dock = DockStyle.Fill, Margin = new Padding(0,0,0,12) };
   shell.Controls.Add(banner, 0, 0);
   var table=new TableLayoutPanel{Dock=DockStyle.Fill,AutoScroll=true,BackColor=Color.White,Padding=new Padding(22,18,22,12),ColumnCount=2,Margin=Padding.Empty};table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,175));table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));shell.Controls.Add(table,0,1);
   var heading = new Label {
    Text = name, AutoSize = true, MaximumSize = new Size(430, 0),
    Font = new Font(Font.FontFamily, 14, FontStyle.Bold), ForeColor = Color.FromArgb(18, 63, 92)
   };
   Add(table, code, heading);
   Section(table, "DOSYALAR VE BAĞLANTI");
   LoadSettings();
   driveFiles.MaximumSize = inventoryStatus.MaximumSize = new Size(420, 0);
   driveFiles.Font = inventoryStatus.Font = new Font("Segoe UI", 9);
   driveFiles.ForeColor = inventoryStatus.ForeColor = PronomTema.Muted;
   Add(table, "Drive dosyaları", driveFiles);
   Text += " · " + typeof(YayinPenceresi).Assembly.GetName().Version;
   var connection = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
   var recovery = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
   recovery.Controls.Add(retryInventory);

   connection.Controls.Add(inventoryStatus);
   connection.Controls.Add(recovery);
   Add(table, "Odoo bağlantısı", connection);
   connectionTable = table; connectionPanel = connection; connectionRow = table.RowCount - 1;
   connectionLabel = table.GetControlFromPosition(0, connectionRow);
   retryInventory.LinkClicked += async (sender, args) => await LoadInventory();
   changeAccount.LinkClicked += async (sender, args) => {
    if (ConfigureAccount(this, server, database, login)) {
     LoadSettings();
     await LoadInventory();
    }
   };
   Section(table, "ÜRÜN AYARLARI");
   PronomTema.Input(category); PronomTema.Input(retryInventory); PronomTema.Input(changeAccount);
   category.FlatStyle = FlatStyle.Standard;
   category.BackColor = PronomTema.Canvas;
   Add(table, "Kategori", category);
   category.SelectedIndexChanged += (sender, args) => UpdatePublish();
   Add(table, "Rotalar (isteğe bağlı)", mto);
   Add(table, "Operasyonlar (isteğe bağlı)", operations);
   if (model != null && model.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY)
    Add(table, "Model bilgileri (isteğe bağlı)", assemblyMass);
   operations.ClientSizeChanged += (sender, args) => {
    foreach (var row in operations.Controls.OfType<ComboBox>()) row.Width = Math.Max(270, operations.ClientSize.Width - 6);
   };
   status.AutoSize = true;
   status.MaximumSize = new Size(370, 0);
   status.Font = new Font("Segoe UI", 9);
   status.ForeColor = Color.FromArgb(72, 88, 103);
   publish.Text = "Ürünü yayınla";
   publish.AutoSize = true;
   publish.Enabled = false;
   publish.BackColor = Color.FromArgb(18,63,92);
   publish.ForeColor = Color.White;
   publish.FlatStyle = FlatStyle.Flat;
   publish.FlatAppearance.BorderSize = 0;
   publish.Padding = new Padding(8, 6, 8, 6);
   var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty, Padding = new Padding(0,14,0,0) };
   footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,210));
   status.Dock = DockStyle.Fill; status.TextAlign = ContentAlignment.MiddleLeft;
   publish.Dock = DockStyle.Fill; publish.Margin = Padding.Empty; publish.AutoSize = false;
   PronomTema.Button(publish, true, "upload");
   var footerInfo = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
   status.Dock = DockStyle.None;
   var footerLinks = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
   footerLinks.Controls.Add(changeAccount); footerLinks.Controls.Add(stopAssembly);
   footerInfo.Controls.Add(status); footerInfo.Controls.Add(footerLinks);
   stopAssembly.LinkClicked += (sender, args) => {
    stopAssembly.Enabled = false;
    status.Text = "Durduruluyor · devam eden adım tamamlanıyor…";
    assemblyCancellation?.Cancel();
   };
   footer.Controls.Add(footerInfo,0,0); footer.Controls.Add(publish,1,0); shell.Controls.Add(footer,0,2);
   publish.Click += async (sender, args) => await Publish();
   Shown += async (sender, args) => {
    var inventoryReady = LoadInventory();
    await Task.WhenAll(FetchFiles(inventoryReady), inventoryReady);
   };
   FormClosing += (sender, args) => { if (running || loadingInventory || loadingFiles) args.Cancel = true; };
   FormClosed += (sender, args) => { session?.Dispose(); password = null; };
  }
  static void Section(TableLayoutPanel table, string text) {
   int row = table.RowCount++;
   table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
   var label = new Label { Text = text, AutoSize = true, ForeColor = PronomTema.Muted,
    Font = new Font("Segoe UI", 8, FontStyle.Bold), Margin = new Padding(0,17,0,12) };
   table.Controls.Add(label,0,row); table.SetColumnSpan(label,2);
  }
  static void Add(TableLayoutPanel table,string label,Control c){int row=table.RowCount++;table.RowStyles.Add(new RowStyle(SizeType.AutoSize));table.Controls.Add(new Label{Text=label,AutoSize=true,ForeColor=PronomTema.Muted,Font=new Font("Segoe UI",9),Margin=new Padding(0,7,14,13)},0,row);c.Dock=DockStyle.Top;c.Margin=new Padding(0,3,0,13);table.Controls.Add(c,1,row);}
  void LoadSettings(){
   password = null;
   try {
    if (!File.Exists(settings)) return;
    var saved = json.Deserialize<Dictionary<string,string>>(File.ReadAllText(settings,Encoding.UTF8));
    server = saved["server"]; database = saved["database"]; login = saved["login"];
    if (saved.TryGetValue("protectedPassword", out var encrypted))
     password = YayinAyarlari.ReadPassword(encrypted,server,database,login);
   } catch { password = null; }
  }
  internal static bool ConfigureAccount(IWin32Window owner, string destination = null,
   string db = null, string login = null) {
   destination = destination ?? DefaultServer;
   db = db ?? DefaultDatabase;
   using (var settingsDialog = new Form { Text = "Pronom | Odoo hesabı", Width = 540, Height = 300, StartPosition = FormStartPosition.CenterParent }) {
    PronomTema.Form(settingsDialog);
    var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(24) };
    layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,140));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
    var user = new TextBox { Text = login ?? "" };
    var secret = new TextBox { UseSystemPasswordChar = true };
    var save = new Button { Text = "Hesabı kaydet", AutoSize = true };
    PronomTema.Input(user); PronomTema.Input(secret); PronomTema.Button(save,true); save.MinimumSize = new Size(170,42);
    settingsDialog.Controls.Add(layout);
    Add(layout, "Odoo kullanıcısı", user);
    Add(layout, "Odoo parolası", secret);
    Add(layout, "", save);
    save.Click += async (sender, args) => {
     save.Enabled = user.Enabled = secret.Enabled = false;
     try {
      using (var client = new OdooIstemcisi(YayinKurallari.Sunucu(destination), TimeSpan.FromSeconds(15)))
       await client.Giris(db, user.Text.Trim(), secret.Text);
      YayinAyarlari.Save(settings, destination, db, user.Text.Trim(), "", secret.Text);

      settingsDialog.DialogResult = DialogResult.OK;
     } catch (Exception error) { MessageBox.Show(settingsDialog, error.Message, "Odoo hesabı"); }
     finally { if (!settingsDialog.IsDisposed) save.Enabled = user.Enabled = secret.Enabled = true; }
    };
    settingsDialog.FormClosing += (sender,args) => {
     if (!save.Enabled && settingsDialog.DialogResult != DialogResult.OK) args.Cancel = true;
    };
    return settingsDialog.ShowDialog(owner) == DialogResult.OK;
   }
  }
  void AddCenterRow(){
   var row = new ComboBox { Width = 330, DropDownStyle = ComboBoxStyle.DropDownList };
   PronomTema.Input(row);
   row.Width = Math.Max(270, operations.ClientSize.Width - 6);
   row.Items.Add(new CategoryChoice { Name = (centerRows.Count + 1) + ". İş merkezi seçin" });
   row.Items.AddRange(availableCenters.ToArray());
   row.SelectedIndex = 0;
   centerRows.Add(row);
   operations.Controls.Add(row);
   row.SelectedIndexChanged += (sender, args) => {
    int index = centerRows.IndexOf(row);
    if (row.SelectedIndex == 0) {
     while (centerRows.Count > index + 1) {
      var last = centerRows[centerRows.Count - 1];
      centerRows.RemoveAt(centerRows.Count - 1);
      last.Dispose();
     }
    } else if (index == centerRows.Count - 1 && centerRows.Count < 51) AddCenterRow();
    UpdatePublish();
   };
  }
  void SetInputs(bool enabled){
   assemblyMass.Enabled = enabled;
   category.Enabled = enabled && inventoryCompany != 0;
   mto.Enabled = category.Enabled && mtoAvailable;
   operations.Enabled = category.Enabled;
   retryInventory.Enabled = changeAccount.Enabled = enabled;
  }
  void UpdatePublish(){
   publish.Enabled = !running && !loadingInventory && !loadingFiles && !done && (pending != null ||
    ((fetchedPackage != null || projectTree != null) && inventoryCompany != 0 && category.SelectedIndex >= 0));
  }
  void ResetInventory(){
   inventorySnapshot = null;
   inventoryCompany = 0;
   originalCategory = 0; originalMto = mtoAvailable = false;
   mto.Checked = false;
   category.Items.Clear();
   foreach (var row in centerRows) row.Dispose();
   centerRows.Clear();
   availableCenters.Clear();
  }
  async Task LoadInventory(){
   if (running || loadingInventory || pending != null || pendingTree != null) return;
   loadingInventory = true;
   SetInputs(false);
   ResetInventory();
   UpdatePublish();
   ShowConnection(true);
   inventoryStatus.Text = "Odoo seçenekleri yükleniyor…";
   try{
    if (string.IsNullOrWhiteSpace(password) || string.IsNullOrWhiteSpace(login) || string.IsNullOrWhiteSpace(database))
     throw new OdooHatasi("Devam etmek için Odoo hesabınızı kaydedin.");
    session?.Dispose();
    session = new OdooIstemcisi(YayinKurallari.Sunucu(server.Trim()));
    {
     await session.Giris(database.Trim(),login.Trim(),password);
     var check=await session.Kontrol(code);
     if(!check.ContainsKey("category_choices"))throw new OdooHatasi("Önce Odoo yayın modülünü güncelleyin.");
     originalCategory=Convert.ToInt32(check["category_id"]);
     foreach(Dictionary<string,object> item in (IEnumerable)check["category_choices"]){
      int id=Convert.ToInt32(item["id"]);
      var choice=new CategoryChoice{Id=id,Name=Convert.ToString(item["name"])};
      category.Items.Add(choice);
      if(id==originalCategory)category.SelectedItem=choice;
     }
     mtoAvailable=Convert.ToBoolean(check["mto_available"]);
     if (!check.TryGetValue("ordered_operations_supported", out var supported) || !Convert.ToBoolean(supported))
      throw new OdooHatasi("Sıralı operasyonlar için Odoo yayın modülünü güncelleyin.");
     foreach (Dictionary<string,object> item in (IEnumerable)check["workcenters"])
      availableCenters.Add(new CategoryChoice { Id = Convert.ToInt32(item["id"]), Name = Convert.ToString(item["name"]) });
     AddCenterRow();
     mto.Checked=originalMto=Convert.ToBoolean(check["mto_selected"]);
     inventoryCompany=Convert.ToInt32(check["company_id"]);
     inventorySnapshot = check;
     inventoryStatus.Text = "Bağlandı";
    }
   }catch(TaskCanceledException){
    inventoryStatus.Text = "Odoo zamanında yanıt vermedi. Bağlantıyı kontrol edip yeniden deneyin.";
   }catch(Exception error){
    inventoryStatus.Text = error.Message;
   }finally{
    loadingInventory = false;
    ShowConnection(inventoryCompany == 0);
    retryInventory.Visible = inventoryCompany == 0;
    SetInputs(true);
    UpdatePublish();
   }
  }
  void ShowConnection(bool visible) {
   connectionPanel.Visible = connectionLabel.Visible = visible;
   connectionTable.RowStyles[connectionRow].SizeType = visible ? SizeType.AutoSize : SizeType.Absolute;
   connectionTable.RowStyles[connectionRow].Height = 0;
  }
  void SetDriveReady(string summary, bool warning = false) {
   driveFiles.Text = (warning ? "⚠ " : "✓ ") + summary;
   driveFiles.ForeColor = warning ? Color.FromArgb(156,96,14) : Color.FromArgb(24,115,76);
  }
  void ReadModelProperties(){
   if(model.GetSaveFlag())throw new InvalidOperationException("Ağırlık ve hacmi aktarmadan önce modeldeki değişiklikleri kaydedin.");
   var properties=model.Extension.CreateMassProperty() as MassProperty;
   if(properties==null)throw new InvalidOperationException("SolidWorks modelin ağırlığını ve hacmini hesaplayamadı.");
   properties.UseSystemUnits=true;
   massKg=properties.Mass;
   volumeM3=properties.Volume;
   if(!(massKg>0&&massKg<=1e12&&volumeM3>0&&volumeM3<=1e12))
    throw new InvalidOperationException("Modelin ağırlığı veya hacmi hesaplanamadı. Katı gövdeleri ve modelin malzemesini kontrol edin.");
   dimensionsMm = model is IPartDoc part ? MeasurePart(part) : null;
  }
  static double[] MeasurePart(IPartDoc part) {
   var bodies = (part.GetBodies2((int)swBodyType_e.swSolidBody, false) as object[])?.OfType<IBody2>().ToArray();
   if (bodies == null || bodies.Length == 0)
    throw new InvalidOperationException("Ebatları hesaplamak için parçada katı gövde bulunmalıdır.");
   var dimensions = new double[3];
   for (int axis = 0; axis < dimensions.Length; axis++) {
    int x = axis == 0 ? 1 : 0, y = axis == 1 ? 1 : 0, z = axis == 2 ? 1 : 0;
    double low = double.PositiveInfinity, high = double.NegativeInfinity;
    foreach (var body in bodies) {
     if (!body.GetExtremePoint(x, y, z, out double maxX, out double maxY, out double maxZ) ||
         !body.GetExtremePoint(-x, -y, -z, out double minX, out double minY, out double minZ))
      throw new InvalidOperationException("SolidWorks parça ebatlarını hesaplayamadı.");
     high = Math.Max(high, axis == 0 ? maxX : axis == 1 ? maxY : maxZ);
     low = Math.Min(low, axis == 0 ? minX : axis == 1 ? minY : minZ);
    }
    dimensions[axis] = (high - low) * 1000;
    if (!(dimensions[axis] > 0 && dimensions[axis] <= 1e9))
     throw new InvalidOperationException("SolidWorks geçerli bir parça ebatı döndürmedi.");
   }
   return dimensions;
  }
  Dictionary<string,object> Inventory(Dictionary<string,object> check){
   var values=new Dictionary<string,object>();
   if(!check.ContainsKey("category_choices"))
    throw new OdooHatasi("Önce Odoo yayın modülünü güncelleyin.");
   string targetWeight=Convert.ToString(check["weight_unit"]), targetVolume=Convert.ToString(check["volume_unit"]);
   if(model!=null){
    switch(targetWeight){
     case "kg":values.Add("weight",massKg);break;
     case "lb":case "lbs":values.Add("weight",massKg/0.45359237);break;
     default:throw new OdooHatasi("Odoo ağırlık birimi tanınmıyor: "+targetWeight);
    }
    switch(targetVolume){
     case "m³":values.Add("volume",volumeM3);break;
     case "ft³":values.Add("volume",volumeM3/0.028316846592);break;
     default:throw new OdooHatasi("Odoo hacim birimi tanınmıyor: "+targetVolume);
    }
   }
   if(inventoryCompany!=0 && Convert.ToInt32(check["company_id"])!=inventoryCompany)
    throw new OdooHatasi("Odoo şirketi değişti. Yayın ekranını yeniden açın.");
   if (dimensionsMm != null) {
    if (!check.TryGetValue("dimensions_supported", out var supported) || !Convert.ToBoolean(supported))
     throw new OdooHatasi("Otomatik ebat aktarımı için Odoo yayın modülünü güncelleyin.");
    values.Add("dimensions_mm", dimensionsMm);
   }
   if(mto.Checked!=originalMto)values.Add("mto",mto.Checked);
   if(category.SelectedItem is CategoryChoice selected && selected.Id!=originalCategory)
    values.Add("category_id",selected.Id);
   return values;
  }
  async Task FetchFiles(Task inventoryReady){
   loadingFiles = true;
   fetchedPackage = null; projectTree = null; assemblyFiles = null; readFullDrivePackage = null;
   UpdatePublish();
   driveFiles.ForeColor = PronomTema.Muted;
   driveFiles.Text = "Eşleşen dosyalar aranıyor…";
   try {
    if (model == null) throw new InvalidOperationException("Yayınlamak için SolidWorks’te kayıtlı bir parça veya montaj açın.");
    if (model.GetSaveFlag()) throw new IOException("Modeli kaydedip tekrar Drive’a aktarın.");
    string source = model.GetPathName();
    string configuration = model.ConfigurationManager.ActiveConfiguration.Name;
    bool assembly = model.GetType() == 2;
    if (assembly) {
     assemblyCancellation = new CancellationTokenSource();
     var cancellation = assemblyCancellation.Token;
     stopAssembly.Visible = stopAssembly.Enabled = true;
     driveFiles.Text = "Montaj ve alt bileşenleri okunuyor…";
     var treeToPublish = await MontajYayini.CaptureForPublicationAsync(model, name,
      count => driveFiles.Text = $"Montaj okunuyor · {count} farklı ürün", cancellation);
     string swRevision = MontajDriveAktarimi.Profile(CopilotMenu.Application);
     string projectRoot = System.Environment.GetEnvironmentVariable("COPILOT_PROJECTS_ROOT");
     driveFiles.Text = $"Drive dosyaları kontrol ediliyor · {treeToPublish.Products.Count} ürün";
     var plan = await Task.Run(() => {
      string generatedRoot = null;
      try { generatedRoot = DriveAktarimi.Root(); }
      catch (IOException) { /* Project folders can also provide publication files. */ }
      return treeToPublish.PlanPublicationFiles(generatedRoot, projectRoot, swRevision, cancellation);
     }, cancellation);
     cancellation.ThrowIfCancellationRequested();
     assemblyFiles = plan;
     projectTree = treeToPublish;
     int ready = plan.Values.Count(files => new[] { "native", "step", "pdf", "edrawings" }.All(files.ContainsKey));
     SetDriveReady(ready == plan.Count ? $"Dosyalar hazır · {ready} ürün" :
      $"{ready} / {plan.Count} ürünün teknik dosyaları hazır · Yalnız hazır dosyalar aktarılır",
      ready != plan.Count || projectTree.Notices.Count != 0);
     return;
    }
    DriveAktarimi.AssemblyTree tree = null;
    driveFiles.Text = "Ürün görseli SolidWorks’ten alınıyor…";
    var modelImage = UrunGorseli.Prepare(CopilotMenu.Application, model, source, configuration, code);
    readFullDrivePackage = () => DriveAktarimi.Fetch(code, name, revision, assembly, source, configuration, tree, modelImage);
    await inventoryReady;
    Dictionary<string,object> published = null;
    if (inventorySnapshot != null && inventorySnapshot.TryGetValue("published_files", out var snapshot))
     published = snapshot as Dictionary<string,object>;
    var package = await Task.Run(() => DriveAktarimi.FetchUsingPublished(code, name, revision, assembly, source, configuration, tree, published, modelImage));
    var files = (Dictionary<string, object>)package["files"];
    SetDriveReady($"Dosyalar hazır · {files.Count} dosya alındı");
    fetchedPackage = package;
   } catch (OperationCanceledException) when (assemblyCancellation?.IsCancellationRequested == true) {
    SetDriveReady("Montaj hazırlığı durduruldu. Tekrar denemek için yayın ekranını yeniden açın.", true);
    status.Text = "Hazırlık durduruldu.";
   } catch (Exception error) {
    SetDriveFailure(error);
   } finally {
    FinishAssemblyOperation();
    loadingFiles = false;
    UpdatePublish();
   }
  }
  void FinishAssemblyOperation() {
   assemblyCancellation?.Dispose();
   assemblyCancellation = null;
   stopAssembly.Visible = false;
  }
  void SetDriveFailure(Exception error) {
   fetchedPackage = null; projectTree = null; assemblyFiles = null; readFullDrivePackage = null;
   SetDriveReady(error.Message, true);
  }
  async Task<Dictionary<string,object>> LoadFullPublication(Dictionary<string,object> publication) {
   var originalFiles = (Dictionary<string,object>)publication["files"];
   if (originalFiles.Values.Cast<Dictionary<string,object>>().All(file => file.ContainsKey("content")))
    return publication;
   var full = await Task.Run(readFullDrivePackage);
   var files = (Dictionary<string,object>)full["files"];
   if (files.Count != originalFiles.Count || originalFiles.Any(entry => {
    var expected = (Dictionary<string,object>)entry.Value;
    return !files.TryGetValue(entry.Key, out var actual) || !(actual is Dictionary<string,object> file) ||
     !Equals(file["filename"], expected["filename"]) || !Equals(file["sha256"], expected["sha256"]);
   }))
    throw new OdooHatasi("Drive dosyaları değişti. Yayın ekranını yeniden açın.");
   return new Dictionary<string,object>(publication) { ["files"] = files };
  }
  async Task<T> WithSession<T>(Func<Task<T>> call) {
   try { return await call(); }
   catch (OdooHatasi error) when (error.SessionExpired) {
    await session.Giris(database.Trim(), login.Trim(), password);
    return await call();
   }
  }
  async Task<Dictionary<string,object>> SendTreeRequest(Func<Task<Dictionary<string,object>>> send) {
   try { return await WithSession(send); }
   catch (HttpRequestException) { return await WithSession(send); }
   catch (TaskCanceledException) { return await WithSession(send); }
  }
  async Task<bool> PublishProjectTree(CancellationToken cancellation) {
   if (model.GetSaveFlag())
    throw new OdooHatasi("Montaj değişti. Kaydedip yayın ekranını yeniden açın.");
   if (pendingTree == null) {
    var check = await WithSession(() => session.Kontrol(code));
    if (!check.TryGetValue("project_tree_supported", out var supported) || !Convert.ToBoolean(supported))
     throw new OdooHatasi("Çok seviyeli montaj yayını için Odoo sunucu güncellemesini kurun.");
    if (assemblyFiles.Values.Any(files => files.Keys.Any(key => key.Contains(":") || key == "stl")) &&
        (!check.TryGetValue("technical_file_variants_supported", out var variants) || !Convert.ToBoolean(variants)))
     throw new OdooHatasi("Odoo sunucusunu birden çok teknik dosyayı destekleyen sürüme güncelleyin.");
    if (projectTree.UsesIndividualAssemblyFiles(assemblyFiles) &&
        (!check.TryGetValue("individual_assembly_files_supported", out var individual) || !Convert.ToBoolean(individual)))
     throw new OdooHatasi("SLDASM dosyalarını her montajın kendi ürün kartına yüklemek için Odoo sunucu güncellemesini kurun.");
    if (Convert.ToInt32(check["company_id"]) != inventoryCompany)
     throw new OdooHatasi("Odoo şirketi değişti. Yayın ekranını yeniden açın.");
    var inventory = new Dictionary<string,object>();
    if (category.SelectedItem is CategoryChoice selected && selected.Id != originalCategory)
     inventory["category_id"] = selected.Id;
    if (mto.Checked != originalMto)
     inventory["mto"] = mto.Checked;
    if (assemblyMass.Checked) {
     cancellation.ThrowIfCancellationRequested();
     status.Text = "Montajın ağırlığı ve hacmi hesaplanıyor…";
     await Task.Delay(1, cancellation);
     try {
      ReadModelProperties();
      foreach (var pair in Inventory(check))
       inventory[pair.Key] = pair.Value;
     }
     catch (InvalidOperationException) {
      projectTree.Notices.Add(code + " · Ağırlık ve hacim hesaplanamadı.");
     }
    }
    cancellation.ThrowIfCancellationRequested();
    pendingTree = new Dictionary<string,object> {
     ["root"] = code, ["request_id"] = Guid.NewGuid().ToString(), ["expected_write_date"] = check["write_date"],
     ["nodes"] = projectTree.Products.Values.Select(product => product.Payload).ToArray(),
     ["inventory"] = inventory, ["operation_workcenter_ids"] = centerRows.Select(row => (CategoryChoice)row.SelectedItem)
      .Where(choice => choice.Id > 0).Select(choice => choice.Id).ToArray()
    };
   }
   status.Text = "Ürünler ve reçeteler oluşturuluyor…";
   var result = await SendTreeRequest(() => session.MontajYayinla(pendingTree));
   pendingTree = null;
   var notices = new List<string>(projectTree.Notices);
   notices.AddRange(((IEnumerable)result["notices"]).Cast<string>());
   var known = (Dictionary<string,object>)result["published_files"];
   var order = ((IEnumerable)result["order"]).Cast<string>().ToArray();
   for (int index = 0; index < order.Length; index++) {
    string reference = order[index];
    var product = projectTree.Products[reference];
    if (cancellation.IsCancellationRequested) break;
    status.Text = $"{index + 1} / {order.Length} · {product.Code}";
    await Task.Delay(1);
    foreach (var file in assemblyFiles[reference]) {
     if (cancellation.IsCancellationRequested) break;
     status.Text = $"{index + 1} / {order.Length} · {Path.GetFileName(file.Value)}";
     try {
      string previousHash = null;
      if (known.TryGetValue(reference, out var snapshot) && snapshot is Dictionary<string,object> existing &&
          existing.TryGetValue(file.Key, out var record) && record is Dictionary<string,object> metadata &&
          Equals(metadata["filename"], Path.GetFileName(file.Value)))
       previousHash = (string)metadata["sha256"];
      var item = await Task.Run(() => MontajYayini.ReadFile(product, file.Value, previousHash));
      if (item == null)
       continue;
      var upload = new Dictionary<string,object> {
       ["reference"] = reference, ["name"] = product.Name, ["request_id"] = Guid.NewGuid().ToString(),
       ["document"] = product.Assembly ? "assembly" : "part",
       ["files"] = new Dictionary<string,object> { [file.Key] = item }
      };
      await SendTreeRequest(() => session.MontajDosyasiYayinla(upload));
     }
     catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                                  error is OdooHatasi || error is HttpRequestException || error is TaskCanceledException) {
      notices.Add($"{reference} · {Path.GetFileName(file.Value)}: {error.Message}");
     }
    }
   }
   bool stopped = cancellation.IsCancellationRequested;
   stopAssembly.Visible = false;
   using (var report = new Form { Text = "Montaj yayını sonucu", Width = 710, Height = 470, StartPosition = FormStartPosition.CenterParent }) {
    var summary = new TextBox { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical,
     Text = $"{result["product_count"]} ürün işlendi. Ürün reçeteleri oluşturuldu veya güncellendi.\r\n\r\n" +
      (stopped ? "Dosya aktarımı durduruldu. Tamamlanan kayıtlar Odoo'da duruyor. Yeniden yayınlayarak kalan dosyaları gönderebilirsiniz.\r\n\r\n" : "") +
      (notices.Count == 0 ? "Teknik dosya uyarısı yok." :
       "Eksik teknik dosyaları Drive’a aktardıktan sonra yeniden yayınlayabilir veya Odoo ürün kartından yükleyebilirsiniz.\r\n\r\n" +
       string.Join("\r\n", notices)) };
    var close = new Button { Text = "Kapat", Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
    report.Controls.Add(summary);
    report.Controls.Add(close);
    report.AcceptButton = close;
    report.ShowDialog(this);
   }
   status.Text = stopped ? "Dosya aktarımı durduruldu." : "Montaj yayını tamamlandı.";
   return !stopped;
  }
  async Task Publish(){
   if(running||loadingInventory||loadingFiles||done)return;running=true;publish.Enabled=false;
   try{
    if (projectTree != null) {
     SetInputs(false);
     assemblyCancellation = new CancellationTokenSource();
     stopAssembly.Visible = stopAssembly.Enabled = true;
     done = await PublishProjectTree(assemblyCancellation.Token);
     if (!done) SetInputs(true);
     return;
    }
    Uri destination = YayinKurallari.Sunucu(server.Trim());
    Dictionary<string,object> outgoing = pending;
    if (pending == null) {
     if (fetchedPackage == null) throw new InvalidOperationException("Yayın için doğrulanmış Drive dosyası bulunamadı.");
     var centers = centerRows.Select(row => (CategoryChoice)row.SelectedItem).Where(choice => choice.Id > 0)
      .Select(choice => choice.Id).ToArray();
     ReadModelProperties();
     SetInputs(false);
     var check = await WithSession(() => session.Kontrol(code));
     if (YayinKurallari.EksikYayinDosyasiVar(fetchedPackage, check))
      fetchedPackage = await LoadFullPublication(fetchedPackage);
     var files = (Dictionary<string,object>)fetchedPackage["files"];
     if (files.Keys.Any(key => key.Contains(":") || key == "stl") &&
         (!check.TryGetValue("technical_file_variants_supported", out var variants) || !Convert.ToBoolean(variants)))
      throw new OdooHatasi("Odoo sunucusunu birden çok teknik dosyayı destekleyen sürüme güncelleyin.");
     if (files.Values.Cast<Dictionary<string,object>>().Any(file => file.ContainsKey("encoding")) &&
         (!check.TryGetValue("assembly_gzip_supported", out var gzip) || !Convert.ToBoolean(gzip)))
      throw new OdooHatasi("Odoo sunucusu sıkıştırılmış montaj yayınını desteklemiyor. Paketteki Odoo sunucu güncellemesini yönetici olarak çalıştırın.");
     if (Convert.ToBoolean(check["open_orders"]))
      throw new OdooHatasi("Ürün açık üretim emirlerinde kullanılıyor.");
     pending = new Dictionary<string,object>(fetchedPackage) {
      ["inventory"] = Inventory(check),
      ["request_id"] = Guid.NewGuid().ToString(),
      ["expected_write_date"] = check["write_date"]
     };
     if (centers.Length > 0)
      pending["operation_workcenter_ids"] = centers;
     outgoing = YayinKurallari.YayinlananDosyalariKullan(pending, check);
    } else {
     session?.Dispose();
     session = new OdooIstemcisi(destination);
     await session.Giris(database.Trim(), login.Trim(), password);
    }
    status.Text="Ürün ve değişen dosyalar Odoo’ya aktarılıyor…";
    try { await WithSession(() => session.Yayinla(outgoing)); }
    catch (OdooHatasi error) when (error.Message == "PRONOM_REUSE_UNAVAILABLE") {
     status.Text="Önceki dosya bulunamadı. Tam paket aktarılıyor…";
     pending = await LoadFullPublication(pending);
     await WithSession(() => session.Yayinla(pending));
    }
    pending=null;done=true;
   }catch(OperationCanceledException) when (assemblyCancellation?.IsCancellationRequested == true){
    pendingTree=null;SetInputs(true);status.Text="Montaj yayını durduruldu.";
   }catch(OdooHatasi error){pending=null;pendingTree=null;SetInputs(true);status.Text=error.Message;}
   catch(Exception error){if(pendingTree!=null || (pending!=null&&pending.ContainsKey("request_id"))){SetInputs(false);publish.Text="Aynı yayını tekrar dene";status.Text="Sonuç doğrulanamadı. Aynı paket ve işlem kimliğiyle tekrar deneyin. "+error.Message;}else{pending=null;SetInputs(true);status.Text=error.Message;}}
   finally{FinishAssemblyOperation();running=false;UpdatePublish();if(done){DialogResult=DialogResult.OK;Close();}}
  }
 }
}
