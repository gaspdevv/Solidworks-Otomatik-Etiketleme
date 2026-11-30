using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Pronom.Copilot.Odoo;
class YayinTestleri {
 static void CheckStableDrive(string root) {
  var flags=BindingFlags.Static|BindingFlags.NonPublic;
  var type=typeof(YayinKurallari).Assembly.GetType("Pronom.Copilot.Odoo.DriveAktarimi",true);
  var commit=type.GetMethod("Commit",flags);
  string folder=Directory.CreateDirectory(Path.Combine(root,"stable-check")).FullName;
  string stage=Directory.CreateDirectory(Path.Combine(root,"stable-stage")).FullName;
  var json=new System.Web.Script.Serialization.JavaScriptSerializer();
  Func<string,string> Save=code=>(string)commit.Invoke(null,new object[]{folder,code,stage,new Dictionary<string,object>()});
  File.WriteAllText(Path.Combine(stage,"ITEM.pdf"),"PDF revision 1");
  string first=Save("ITEM");
  Check(first==Path.Combine(folder,"ITEM"),"first export uses a stable product folder");
  File.WriteAllText(Path.Combine(first,"manual.txt"),"keep this unrelated file");
  File.WriteAllText(Path.Combine(stage,"ITEM.pdf"),"PDF revision 2");
  File.WriteAllText(Path.Combine(stage,"ITEM.step"),"STEP revision 2");
  string second=Save("ITEM");
  Check(first==second && Directory.GetDirectories(second).Length==0,"repeat export creates no version directories");
  Check(File.ReadAllText(Path.Combine(second,"ITEM.pdf"))=="PDF revision 2","repeat export replaces old PDF");
  Check(File.Exists(Path.Combine(second,"manual.txt")),"unrelated files remain untouched");
  string before=File.ReadAllText(Path.Combine(second,"yayin.json"));
  File.WriteAllText(Path.Combine(stage,"ITEM.pdf"),"PDF revision 3");
  using(var locked=new FileStream(Path.Combine(second,"ITEM.step"),FileMode.Open,FileAccess.ReadWrite,FileShare.None))
   Reject(()=>Save("ITEM"),"locked destination rejects update");
  Check(File.ReadAllText(Path.Combine(second,"ITEM.pdf"))=="PDF revision 2" && File.ReadAllText(Path.Combine(second,"yayin.json"))==before,
   "failed transfer preserves previous data and manifest");
  File.Delete(Path.Combine(stage,"ITEM.step"));
  Save("ITEM");
  Check(!File.Exists(Path.Combine(second,"ITEM.step")),"obsolete managed exports do not remain as stale files");
  string legacy=Directory.CreateDirectory(Path.Combine(folder,"LEGACY","202611170830000000000-"+Guid.NewGuid().ToString("N"))).FullName;
  File.WriteAllText(Path.Combine(legacy,"yayin.json"),json.Serialize(new Dictionary<string,object>{["files"]=new Dictionary<string,object>()}));
  Check(Save("LEGACY")==legacy && Directory.GetDirectories(Path.Combine(folder,"LEGACY")).Length==1,
   "legacy existing product directory is reused without another generation");
 }
 static void CheckLateTransferRollback(string root) {
  var commit=typeof(YayinKurallari).Assembly.GetType("Pronom.Copilot.Odoo.DriveAktarimi").GetMethod("Commit",BindingFlags.Static|BindingFlags.NonPublic);
  string folder=Directory.CreateDirectory(Path.Combine(root,"late-failure-root")).FullName;
  string firstStage=Directory.CreateDirectory(Path.Combine(root,"late-failure-first")).FullName;
  File.WriteAllText(Path.Combine(firstStage,"ITEM.step"),"original STEP");
  string destination=(string)commit.Invoke(null,new object[]{folder,"ITEM",firstStage,new Dictionary<string,object>()});
  string manifest=File.ReadAllText(Path.Combine(destination,"yayin.json"));
  string updated=Directory.CreateDirectory(Path.Combine(root,"late-failure-update")).FullName;
  File.WriteAllText(Path.Combine(updated,"ITEM.pdf"),"new PDF must be rolled back on failure");
  File.WriteAllText(Path.Combine(updated,"ITEM.step"),"new STEP");
  string target=Path.Combine(destination,"ITEM.step");
  File.SetAttributes(target,File.GetAttributes(target)|FileAttributes.ReadOnly);
  try {
   Reject(()=>commit.Invoke(null,new object[]{folder,"ITEM",updated,new Dictionary<string,object>()}),"read-only destination rejects transfer after another file is staged");
   Check(File.ReadAllText(target)=="original STEP","late transfer failure preserves original STEP");
   Check(!File.Exists(Path.Combine(destination,"ITEM.pdf")),"late transfer failure removes newly introduced files during rollback");
   Check(File.ReadAllText(Path.Combine(destination,"yayin.json"))==manifest,"late transfer failure preserves previous manifest");
  } finally {File.SetAttributes(target,FileAttributes.Normal);}
  Check((string)commit.Invoke(null,new object[]{folder,"ITEM",updated,new Dictionary<string,object>()})==destination,"retry after late failure reuses the same directory");
  Check(File.ReadAllText(target)=="new STEP"&&File.ReadAllText(Path.Combine(destination,"ITEM.pdf"))=="new PDF must be rolled back on failure","successful retry replaces all intended files");
  Check(Directory.GetDirectories(Path.Combine(folder,"ITEM")).Length==0,"failed and successful retries create no generation folders");
 }
 static void CheckAllFormatOverwrite(string root) {
  var flags=BindingFlags.Static|BindingFlags.NonPublic;
  var single=typeof(YayinKurallari).Assembly.GetType("Pronom.Copilot.Odoo.DriveAktarimi").GetMethod("Commit",flags);
  var tree=typeof(YayinKurallari).Assembly.GetType("Pronom.Copilot.Odoo.MontajDriveAktarimi").GetMethod("Commit",flags);
  string folder=Directory.CreateDirectory(Path.Combine(root,"all-format-overwrite")).FullName;
  string stage=Directory.CreateDirectory(Path.Combine(root,"all-format-stage")).FullName;
  string[] extensions={".pdf",".step",".dxf",".x_t",".sldprt",".eprt",".jpg"};
  Action<int> revise=revision=>{foreach(string ext in extensions)File.WriteAllText(Path.Combine(stage,"REPEAT"+ext),ext+" revision "+revision);};
  Func<MethodInfo,string> commit=method=>(string)method.Invoke(null,new object[]{folder,"REPEAT",stage,new Dictionary<string,object>()});
  revise(1);string original=commit(single);revise(2);
  Check(commit(single)==original,"normal export updates same existing product directory");
  foreach(string ext in extensions)Check(File.ReadAllText(Path.Combine(original,"REPEAT"+ext))==ext+" revision 2","normal export overwrites existing "+ext);
  revise(3);Check(commit(tree)==original,"tree export shares normal export directory");
  foreach(string ext in extensions)Check(File.ReadAllText(Path.Combine(original,"REPEAT"+ext))==ext+" revision 3","tree export overwrites existing "+ext);
  Check(Directory.GetDirectories(folder).Length==1 && Directory.GetDirectories(original).Length==0,"all revisions leave exactly one product folder and no generation folder");
 }
 static void CheckSupplementalCacheUpdates(string root) {
  var flags=BindingFlags.Static|BindingFlags.NonPublic;
  var type=typeof(YayinKurallari).Assembly.GetType("Pronom.Copilot.Odoo.MontajDriveAktarimi");
  var method=type.GetMethod("SupplementalSourcesUnchanged",flags);
  string local=Directory.CreateDirectory(Path.Combine(root,"sidecar-source")).FullName;
  string drive=Directory.CreateDirectory(Path.Combine(root,"sidecar-drive")).FullName;
  string source=Path.Combine(local,"SIDE.sldprt");File.WriteAllText(source,"saved model");
  string dxf=Path.Combine(local,"SIDE.dxf"),para=Path.Combine(local,"SIDE.x_t");
  string oldDxf=Path.Combine(drive,"SIDE.dxf"),oldPara=Path.Combine(drive,"SIDE.x_t");
  File.WriteAllText(dxf,"DXF1");File.WriteAllText(oldDxf,"DXF1");File.WriteAllText(para,"PARA1");File.WriteAllText(oldPara,"PARA1");
  Func<Dictionary<string,string>> previous=()=>new Dictionary<string,string>{{"dxf",oldDxf},{"parasolid",oldPara},{"step","unchanged STEP cache"}};
  Func<Dictionary<string,string>,bool> reusable=files=>(bool)method.Invoke(null,new object[]{"SIDE",source,files});
  var files=previous();Check(reusable(files),"unchanged DXF and Parasolid preserve fast tree reuse");
  var timestamp=File.GetLastWriteTimeUtc(dxf);File.WriteAllText(dxf,"DXF2");File.SetLastWriteTimeUtc(dxf,timestamp);
  files=previous();Check(!reusable(files)&&!files.ContainsKey("dxf")&&files.ContainsKey("step"),"DXF-only edit invalidates sidecar cache without regenerating core formats");
  string updated=Path.Combine(root,"sidecar-updated.dxf");bool copied=false;
  type.GetMethod("PrepareFormat",flags).Invoke(null,new object[]{"DXF","dxf",updated,files,(Action)(()=>{File.Copy(dxf,updated);copied=true;}),new List<string>()});
  Check(copied&&File.ReadAllText(updated)=="DXF2","changed DXF is copied from current source instead of old Drive cache");
  File.WriteAllText(dxf,"DXF1");File.WriteAllText(para,"PARA2");files=previous();
  Check(!reusable(files)&&!files.ContainsKey("parasolid")&&files.ContainsKey("dxf"),"Parasolid-only edit invalidates its cached output");
  File.WriteAllText(para,"PARA1");files=previous();files.Remove("dxf");
  Check(!reusable(files),"new DXF cannot be skipped just because five main formats already exist");
  File.Delete(dxf);files=previous();Check(!reusable(files)&&!files.ContainsKey("dxf"),"removed local supplemental export is not kept as current managed output");
  File.WriteAllText(Path.Combine(local,"SIDE_A.dxf"),"A");File.WriteAllText(Path.Combine(local,"SIDE_B.dxf"),"B");files=previous();
  Check(!reusable(files)&&!files.ContainsKey("dxf"),"ambiguous local DXF cannot silently reuse old exported file");
  File.Delete(Path.Combine(local,"SIDE_A.dxf"));File.Delete(Path.Combine(local,"SIDE_B.dxf"));File.Delete(para);
  Check(reusable(new Dictionary<string,string>()),"products without supplemental formats keep normal fast reuse");
 }
 static void CheckSilentCompletion() {
  var flags=BindingFlags.Instance|BindingFlags.NonPublic;
  var type=typeof(YayinKurallari).Assembly.GetType("Pronom.Copilot.Odoo.MontajDriveAktarimi+Result",true);
  object result=Activator.CreateInstance(type,true);
  bool Silent()=>(bool)type.GetProperty("CompletedSilently",flags).GetValue(result);
  type.GetField("Completed",flags).SetValue(result,3);
  Check(Silent(),"successful tree export closes without a notification");
  type.GetField("Reused",flags).SetValue(result,3);
  type.GetField("Completed",flags).SetValue(result,0);
  Check(Silent(),"unchanged reused products also complete silently");
  type.GetField("Incomplete",flags).SetValue(result,1);
  Check(!Silent(),"incomplete exports must show a warning");
  type.GetField("Incomplete",flags).SetValue(result,0);
  type.GetField("Cancelled",flags).SetValue(result,true);
  Check(!Silent(),"cancelled exports do not look successful");
  type.GetField("Cancelled",flags).SetValue(result,false);
  type.GetField("HasWarnings",flags).SetValue(result,true);
  Check(!Silent(),"restoration or report errors must not disappear silently");
 }
 static void CheckPublishStatus() {
  var flags=BindingFlags.Instance|BindingFlags.NonPublic;
  using(var form=new YayinPenceresi("PREVIEW","Preview","")) {
   var type=typeof(YayinPenceresi);
   type.GetMethod("SetDriveReady",flags).Invoke(form,new object[]{"Dosyalar hazır · 3 ürün",false});
   var label=(Label)type.GetField("driveFiles",flags).GetValue(form);
   Check(label.Text.StartsWith("✓ ") && label.ForeColor.G>label.ForeColor.R,"ready files have green confirmation");
   type.GetMethod("SetDriveReady",flags).Invoke(form,new object[]{"Eksik dosyalar var",true});
   Check(label.Text.StartsWith("⚠ ") && label.ForeColor.R>label.ForeColor.G,"incomplete files have warning status");
   type.GetMethod("ShowConnection",flags).Invoke(form,new object[]{false});
   var table=(TableLayoutPanel)type.GetField("connectionTable",flags).GetValue(form);
   int row=(int)type.GetField("connectionRow",flags).GetValue(form);
   Check(table.RowStyles[row].SizeType==SizeType.Absolute && table.RowStyles[row].Height==0,"connected row collapses without empty space");
   type.GetMethod("ShowConnection",flags).Invoke(form,new object[]{true});
   Check(table.RowStyles[row].SizeType==SizeType.AutoSize,"connection errors can show recovery controls again");
   var category=(ComboBox)type.GetField("category",flags).GetValue(form);
   Check(category.FlatStyle==FlatStyle.Standard && category.BackColor!=System.Drawing.Color.White,
    "category input has a visible border and contrasting background");
  }
 }
 static int count;
 static void Check(bool value,string message){if(!value)throw new Exception(message);count++;}
 static void Reject(Action action,string message){try{action();}catch(Exception){count++;return;}throw new Exception(message);}
 static IEnumerable<Control> Children(Control root){foreach(Control c in root.Controls){yield return c;foreach(var child in Children(c))yield return child;}}
 static void CheckDrivePackage(string root) {
  const string code = "MİL GÖVDESİ.2_REVA";
  const string pdfName = "MİL gövdesİ.2_revA_TEKNİK.PDF";
  var folder = Path.Combine(root, code, "202611100830000000000-" + Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(folder);
  string source = Path.Combine(root, code + ".sldprt");
  string drawing = Path.ChangeExtension(source, ".slddrw");
  var model = Encoding.UTF8.GetBytes("model revision A");
  var sheet = Encoding.UTF8.GetBytes("drawing revision A");
  File.WriteAllBytes(source, model);
  File.WriteAllBytes(drawing, sheet);
  var hashes = new Dictionary<string, object>();
  foreach (var ext in new[] { ".sldprt", ".step", ".pdf", ".jpg", ".eprt" }) {
   var file = ext == ".pdf" ? pdfName : code + "_V2" + ext;
   var data = Encoding.UTF8.GetBytes(file);
   File.WriteAllBytes(Path.Combine(folder, file), data);
   hashes[file] = YayinKurallari.Hash(data);
  }
  var manifest = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(
   new Dictionary<string, object> { ["source"] = YayinKurallari.Hash(model),
    ["drawing"] = YayinKurallari.Hash(sheet), ["configuration"] = "Default", ["files"] = hashes });
  File.WriteAllText(Path.Combine(folder, "yayin.json"), manifest);
  var method = typeof(YayinKurallari).Assembly.GetType("Pronom.Copilot.Odoo.DriveAktarimi")
   .GetMethod("FetchFrom", BindingFlags.Static | BindingFlags.NonPublic);
  object[] parameters = { root, code, "Test part", "A", false, source, "Default", null };
  Dictionary<string,object> result;
  using (var openModel = new FileStream(source, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
   result = (Dictionary<string,object>)method.Invoke(null, parameters);
  var files = (Dictionary<string,object>)result["files"];
  Check(new HashSet<string>(files.Keys).SetEquals(new[] { "native", "step", "pdf", "jpg", "edrawings" }),
   "five suffixed files fetched from the correct manifest");
  Check((string)((Dictionary<string,object>)files["pdf"])["filename"] == pdfName, "suffixed PDF preserves original name");
  string dxfName = code + "_10adet.DXF";
  string dxfPath = Path.Combine(root, dxfName);
  var dxfBytes = Encoding.ASCII.GetBytes("0\nSECTION\n2\nENTITIES\n0\nENDSEC\n0\nEOF\n");
  File.WriteAllBytes(dxfPath, dxfBytes);
  result = (Dictionary<string,object>)method.Invoke(null, parameters);
  files = (Dictionary<string,object>)result["files"];
  var dxf = (Dictionary<string,object>)files["dxf"];
  Check((string)dxf["filename"] == dxfName &&
   Convert.FromBase64String((string)dxf["content"]).SequenceEqual(dxfBytes), "matching optional Drive DXF");
  File.Move(dxfPath, Path.Combine(folder, dxfName));
  dxfPath = Path.Combine(folder, dxfName);
  string duplicateDxf = Path.Combine(folder, code + "_OTHER.dxf");
  File.WriteAllBytes(duplicateDxf, dxfBytes);
  File.WriteAllText(Path.Combine(folder, code + "0_OTHER.dxf"), "another reference");
  File.WriteAllText(Path.Combine(Path.GetDirectoryName(folder), code + "_model.STL"), "stl");
  File.WriteAllText(Path.Combine(Path.GetDirectoryName(folder), code + "_alternate.eprt"), "eDrawings");
  files = (Dictionary<string,object>)((Dictionary<string,object>)method.Invoke(null, parameters))["files"];
  Check(files.ContainsKey("dxf:" + Path.GetFileName(duplicateDxf)) && files.ContainsKey("stl") &&
   files.ContainsKey("edrawings:" + code + "_alternate.eprt") &&
   files.Keys.Count(k => k == "dxf" || k.StartsWith("dxf:")) == 2,
   "matching variants from one Drive product folder share a publication");
  File.Delete(duplicateDxf);
  hashes[dxfName] = YayinKurallari.Hash(dxfBytes);
  var packagedManifest = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(
   new Dictionary<string, object> { ["source"] = YayinKurallari.Hash(model),
    ["drawing"] = YayinKurallari.Hash(sheet), ["configuration"] = "Default", ["files"] = hashes });
  File.WriteAllText(Path.Combine(folder, "yayin.json"), packagedManifest);
  Check(((Dictionary<string, object>)((Dictionary<string, object>)method.Invoke(null, parameters))["files"]).ContainsKey("dxf"),
   "manifest DXF included");
  File.AppendAllText(Path.Combine(folder, dxfName), "changed");
  Reject(() => method.Invoke(null, parameters), "changed manifest DXF rejected");
  File.Delete(Path.Combine(folder, dxfName));
  File.WriteAllText(Path.Combine(folder, "yayin.json"), manifest);
  string textParasolidName = code + "_R0.X_T";
  string textParasolid = Path.Combine(root, textParasolidName);
  string binaryParasolid = Path.Combine(Path.GetDirectoryName(folder), code + "_FINAL.x_b");
  var parasolidBytes = Encoding.ASCII.GetBytes("test Parasolid content");
  File.WriteAllBytes(Path.Combine(root, code + "OTHER_revA.x_t"), parasolidBytes);
  files = (Dictionary<string,object>)((Dictionary<string,object>)method.Invoke(null, parameters))["files"];
  Check(!files.ContainsKey("parasolid"), "Parasolid with a different full reference ignored");
  File.WriteAllBytes(textParasolid, parasolidBytes);
  files = (Dictionary<string,object>)((Dictionary<string,object>)method.Invoke(null, parameters))["files"];
  var parasolid = (Dictionary<string,object>)files["parasolid"];
  Check((string)parasolid["filename"] == textParasolidName &&
   Convert.FromBase64String((string)parasolid["content"]).SequenceEqual(parasolidBytes), "text Parasolid fetched from Drive root");
  File.WriteAllBytes(binaryParasolid, parasolidBytes);
  files = (Dictionary<string,object>)((Dictionary<string,object>)method.Invoke(null, parameters))["files"];
  Check((string)((Dictionary<string,object>)files["parasolid"])["filename"] == Path.GetFileName(binaryParasolid),
   "product folder wins over the shared root fallback");
  File.Delete(textParasolid);
  files = (Dictionary<string,object>)((Dictionary<string,object>)method.Invoke(null, parameters))["files"];
  Check((string)((Dictionary<string,object>)files["parasolid"])["filename"] == Path.GetFileName(binaryParasolid),
   "binary Parasolid fetched from the product folder");
  string unadorned = Path.Combine(root, code + ".x_t");
  File.Move(binaryParasolid, unadorned);
  files = (Dictionary<string,object>)((Dictionary<string,object>)method.Invoke(null, parameters))["files"];
  Check((string)((Dictionary<string,object>)files["parasolid"])["filename"] == Path.GetFileName(unadorned),
   "Parasolid without a suffix remains supported");
  File.Move(unadorned, binaryParasolid);
  string manifestParasolid = Path.Combine(folder, Path.GetFileName(binaryParasolid));
  File.Move(binaryParasolid, manifestParasolid);
  hashes.Remove(dxfName);
  hashes[Path.GetFileName(manifestParasolid)] = YayinKurallari.Hash(parasolidBytes);
  File.WriteAllText(Path.Combine(folder, "yayin.json"), new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(
   new Dictionary<string, object> { ["source"] = YayinKurallari.Hash(model),
    ["drawing"] = YayinKurallari.Hash(sheet), ["configuration"] = "Default", ["files"] = hashes }));
  files = (Dictionary<string,object>)((Dictionary<string,object>)method.Invoke(null, parameters))["files"];
  Check(files.ContainsKey("parasolid"), "manifest Parasolid included");
  File.AppendAllText(manifestParasolid, "changed");
  Reject(() => method.Invoke(null, parameters), "changed manifest Parasolid rejected");
  File.Delete(manifestParasolid);
  File.WriteAllText(Path.Combine(folder, "yayin.json"), manifest);
  File.WriteAllText(Path.Combine(folder, pdfName), "partially synchronized");
  Reject(() => method.Invoke(null, parameters), "changed Drive content rejected");
  File.WriteAllBytes(Path.Combine(folder, pdfName), Encoding.UTF8.GetBytes(pdfName));
  File.WriteAllText(drawing, "new drawing");
  Reject(() => method.Invoke(null, parameters), "stale drawing revision rejected");
  File.Delete(drawing);
  File.WriteAllText(Path.Combine(folder, "yayin.json"), manifest.Replace("\"" + YayinKurallari.Hash(sheet) + "\"", "null"));
  Check(method.Invoke(null, parameters) != null, "automatic PDF package works without a saved drawing");
  string modelImage = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "model-image")).FullName, code + ".jpg");
  var imageBytes = Encoding.UTF8.GetBytes("generated image, independent of Drive JPG");
  File.WriteAllBytes(modelImage, imageBytes);
  foreach (var path in Directory.GetFiles(folder).Where(path => Path.GetExtension(path) == ".jpg"))
   File.Delete(path);
  var core = typeof(YayinKurallari).Assembly.GetType("Pronom.Copilot.Odoo.DriveAktarimi")
   .GetMethod("FetchFromCore", BindingFlags.Static | BindingFlags.NonPublic);
  result = (Dictionary<string,object>)core.Invoke(null, new object[] {
   root, code, "Test part", "A", false, source, "Default", null, null, modelImage
  });
  var imageFile = (Dictionary<string,object>)((Dictionary<string,object>)result["files"])["jpg"];
  Check(Convert.FromBase64String((string)imageFile["content"]).SequenceEqual(imageBytes),
   "part publication uses generated image when Drive JPG is absent");
 }
 static void CheckAssemblyPackage(string root) {
  const string code = "TEST_MONTAJ";
  const string tree = "TEST_MONTAJ.SLDASM [Default]\n  - Alt-1\n    - Parça-1\n    - Parça-2\n";
  var folder = Path.Combine(root, code, "202611170830000000000-" + Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(folder);
  string source = Path.Combine(root, code + ".sldasm");
  File.WriteAllText(source, "master assembly");
  string archivePath = Path.Combine(folder, code + ".zip");
  var hashes = new Dictionary<string, object>();
  foreach (var extension in new[] { ".step", ".pdf", ".jpg", ".easm" }) {
   string file = code + extension;
   string path = Path.Combine(folder, file);
   File.WriteAllText(path, file);
   hashes.Add(file, YayinKurallari.Hash(File.ReadAllBytes(path)));
  }
  var manifest = new Dictionary<string, object> {
   ["source"] = YayinKurallari.Hash(File.ReadAllBytes(source)), ["drawing"] = null,
   ["configuration"] = "Default", ["assembly_tree"] = "tree-fingerprint", ["files"] = hashes
  };
  var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
  var method = typeof(YayinKurallari).Assembly.GetType("Pronom.Copilot.Odoo.DriveAktarimi")
   .GetMethod("FetchFrom", BindingFlags.Static | BindingFlags.NonPublic);
  object[] parameters = { root, code, "Test assembly", "A", true, source, "Default", "tree-fingerprint" };
  using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create)) {
   archive.CreateEntryFromFile(source, code + ".sldasm");
   archive.CreateEntryFromFile(source, "Alt.sldasm");
   archive.CreateEntryFromFile(source, "Parça.sldprt");
  }
  hashes[code + ".zip"] = YayinKurallari.Hash(File.ReadAllBytes(archivePath));
  File.WriteAllText(Path.Combine(folder, "yayin.json"), serializer.Serialize(manifest));
  Reject(() => method.Invoke(null, parameters), "assembly without readable tree rejected");
  using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Update))
  using (var writer = new StreamWriter(archive.CreateEntry("Montaj Agaci.txt").Open()))
   writer.Write(tree);
  hashes[code + ".zip"] = YayinKurallari.Hash(File.ReadAllBytes(archivePath));
  File.WriteAllText(Path.Combine(folder, "yayin.json"), serializer.Serialize(manifest));
  var package = (Dictionary<string, object>)method.Invoke(null, parameters);
  var files = (Dictionary<string, object>)package["files"];
  var native = (Dictionary<string, object>)files["native"];
  using (var archive = new ZipArchive(new MemoryStream(Convert.FromBase64String((string)native["content"]))))
  using (var reader = new StreamReader(archive.GetEntry("Montaj Agaci.txt").Open()))
   Check(reader.ReadToEnd() == tree && archive.GetEntry("Alt.sldasm") != null &&
    archive.GetEntry("Parça.sldprt") != null, "tree and all CAD files reach the sole native attachment");
  parameters[7] = "changed-component-fingerprint";
  Reject(() => method.Invoke(null, parameters), "changed assembly component snapshot rejected");
 }
 static void CheckDriveSnapshotRecovery(string root) {
  var type=typeof(YayinKurallari).Assembly.GetType("Pronom.Copilot.Odoo.DriveAktarimi",true);
  var verify=type.GetMethod("VerifySnapshot",BindingFlags.NonPublic|BindingFlags.Static);
  string source=Path.Combine(root,"RECOVERY.sldprt");File.WriteAllText(source,"revision A");
  var manifest=new Dictionary<string,object>{["source"]=YayinKurallari.Hash(File.ReadAllBytes(source)),["drawing"]=null,["configuration"]="Default"};
  verify.Invoke(null,new object[]{manifest,source,"Default"});Check(true,"matching source drawing and configuration still accepted");
  Func<string,Exception> mismatch=configuration=>{try{verify.Invoke(null,new object[]{manifest,source,configuration});}catch(TargetInvocationException e){return e.InnerException;}throw new Exception("Expected stale package");};
  File.WriteAllText(source,"revision B");var error=mismatch("Default");
  Check(error.GetType().Name=="DrivePaketUyusmazligi"&&error.Message.Contains("Model"),"changed source has actionable recovery error");
  manifest["source"]=YayinKurallari.Hash(File.ReadAllBytes(source));
  verify.Invoke(null,new object[]{manifest,source,"Default"});Check(true,"freshly exported revision clears source mismatch");
  string drawing=Path.ChangeExtension(source,".slddrw");File.WriteAllText(drawing,"new drawing");error=mismatch("Default");
  Check(error.Message.Contains("Teknik resim"),"drawing change identified separately");
  File.Delete(drawing);error=mismatch("Other");
  Check(error.Message.Contains("Default")&&error.Message.Contains("Other"),"configuration error identifies exported and active names");
  manifest.Remove("configuration");Check(mismatch("Default").GetType().Name=="DrivePaketUyusmazligi","incomplete metadata is recoverable without key lookup crash");
  using(var form=new YayinPenceresi("RECOVERY","Recovery test","")) {
   var flags=BindingFlags.NonPublic|BindingFlags.Instance;
   var fetched=typeof(YayinPenceresi).GetField("fetchedPackage",flags);
   var failure=typeof(YayinPenceresi).GetMethod("SetDriveFailure",flags);
   fetched.SetValue(form,new Dictionary<string,object>());
   failure.Invoke(form,new object[]{error});
   Check(fetched.GetValue(form)==null,"failed refresh cannot leave previous publication payload enabled");
   Check(!Children(form).OfType<Button>().Any(button=>button.Text.Contains("paketini güncelle")),"publication has no separate Drive update button");
   Check(form.Text.Contains(typeof(YayinPenceresi).Assembly.GetName().Version.ToString()),"publication title identifies actual loaded helper version");
  }
 }
 static void CheckPublicationLimits(string root) {
  string zip = Path.Combine(root, "large.zip");
  string step = Path.Combine(root, "large.step");
  string part = Path.Combine(root, "large.sldprt");
  const int mib = 1024 * 1024;
  using (var file = File.Create(zip)) file.SetLength(44 * mib);
  using (var file = File.Create(step)) file.SetLength(45 * mib);
  using (var file = File.Create(part)) file.SetLength(44 * mib);
  var other = new[] { ".pdf", ".jpg", ".easm" }.Select(extension => Path.Combine(root, "large" + extension)).ToArray();
  foreach (var path in other) File.WriteAllText(path, "fixture");
  var assembly = new[] { zip, step }.Concat(other).ToArray();
  var validate = typeof(YayinKurallari).GetMethod("BoyutlariDogrula", BindingFlags.Static | BindingFlags.NonPublic);
  validate.Invoke(null, new object[] { assembly });
  Check(true, "89 MiB assembly accepted before copying to Drive");
  Reject(() => validate.Invoke(null, new object[] { new[] { part, step } }), "non-assembly remains limited to 60 MiB");
  using (var file = File.OpenWrite(zip)) file.SetLength(176 * mib);
  using (var file = File.OpenWrite(step)) file.SetLength(81 * mib);
  Reject(() => validate.Invoke(null, new object[] { assembly }), "assembly exceeding 256 MiB rejected before copying");
 }
 static void CheckCompressedAssembly(string root) {
  const string name = "BIG-MONTAJ";
  const int mib = 1024 * 1024;
  var paths = new Dictionary<string,string> {
   ["native"] = ".zip", ["step"] = ".step", ["jpg"] = ".jpg", ["edrawings"] = ".easm", ["pdf"] = ".pdf"
  }.ToDictionary(pair => pair.Key, pair => Path.Combine(root, name + pair.Value));
  foreach (string path in paths.Values)
   File.WriteAllText(path, "fixture");
  var package = paths.Select(pair => new YayinDosyasi { Tur = pair.Key, Yol = pair.Value }).ToArray();
  using (var file = File.OpenWrite(paths["native"])) file.SetLength(42 * mib);
  using (var file = File.OpenWrite(paths["step"])) file.SetLength(89 * mib);
  var payload = YayinKurallari.Paket(name, name, "", package);
  var files = (Dictionary<string,object>)payload["files"];
  var step = (Dictionary<string,object>)files["step"];
  Check((string)step["encoding"] == "gzip", "131 MiB assembly uses compressed transport");
  using (var gzip = new GZipStream(new MemoryStream(Convert.FromBase64String((string)step["content"])), CompressionMode.Decompress))
  using (var sha = System.Security.Cryptography.SHA256.Create())
   Check(BitConverter.ToString(sha.ComputeHash(gzip)).Replace("-", "").ToLowerInvariant() == (string)step["sha256"],
    "transport preserves original STEP bytes");
  var native = (Dictionary<string,object>)files["native"];
  Check(!native.ContainsKey("encoding"), "native ZIP stays byte-identical");
  var published = new Dictionary<string,object> {
   ["step"] = new Dictionary<string,object> { ["filename"] = step["filename"], ["sha256"] = step["sha256"] }
  };
  var buildPackage = typeof(YayinKurallari).GetMethod("Paket", BindingFlags.Static | BindingFlags.NonPublic);
  var compact = (Dictionary<string,object>)buildPackage.Invoke(null, new object[] { name, name, "", package, true, published });
  var compactFiles = (Dictionary<string,object>)compact["files"];
  var compactStep = (Dictionary<string,object>)compactFiles["step"];
  Check(Equals(compactStep["sha256"], step["sha256"]) && !compactStep.ContainsKey("encoding") &&
   !compactStep.ContainsKey("content") && (bool)compactStep["reuse"], "verified previous STEP avoids compression and Base64");
  var missing = typeof(YayinKurallari).GetMethod("EksikYayinDosyasiVar", BindingFlags.Static | BindingFlags.NonPublic);
  Check(!(bool)missing.Invoke(null, new object[] { compact, new Dictionary<string,object> { ["published_files"] = published } }),
   "fresh Odoo snapshot covers compact package");
  Check((bool)missing.Invoke(null, new object[] { compact, new Dictionary<string,object>() }),
   "missing Odoo snapshot triggers loading the same original bytes");
  using (var file = File.OpenWrite(paths["native"])) file.SetLength(95 * mib);
  Reject(() => YayinKurallari.Paket(name, name, "", package), "oversized wire payload is rejected");
 }
 static void CheckStepReuse(string root) {
  string folder = Directory.CreateDirectory(Path.Combine(root, "reuse")).FullName;
  string generation = Directory.CreateDirectory(Path.Combine(folder, "202611170830000000000-" + Guid.NewGuid().ToString("N"))).FullName;
  const string filename = "PRESS FINAL.step";
  string source = Path.Combine(generation, filename);
  string destination = Path.Combine(root, filename);
  var data = Encoding.ASCII.GetBytes("ISO-10303-21; saved STEP");
  File.WriteAllBytes(source, data);
  var manifest = new Dictionary<string,object> {
   ["source"] = "source", ["configuration"] = "Default", ["assembly_tree"] = "tree",
   ["step_profile"] = "profile", ["files"] = new Dictionary<string,object> { [filename] = YayinKurallari.Hash(data) }
  };
  var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
  File.WriteAllText(Path.Combine(generation, "yayin.json"), serializer.Serialize(manifest));
  var type = typeof(YayinKurallari).Assembly.GetType("Pronom.Copilot.Odoo.DriveAktarimi");
  var method = type.GetMethod("ReuseStep", BindingFlags.Static | BindingFlags.NonPublic);
  object[] arguments = { folder, destination, "source", "Default", "tree", "profile" };
  Check((bool)method.Invoke(null, arguments) && File.ReadAllBytes(destination).SequenceEqual(data),
   "unchanged montage reuses previous byte-identical STEP");
  File.Delete(destination);
  for (int i = 2; i < arguments.Length; i++) {
   object original = arguments[i];
   arguments[i] = "changed";
   Check(!(bool)method.Invoke(null, arguments) && !File.Exists(destination), "changed STEP inputs force a fresh export");
   arguments[i] = original;
  }
  File.AppendAllText(source, "corrupt");
  Check(!(bool)method.Invoke(null, arguments) && !File.Exists(destination), "corrupt previous STEP discarded");
 }
 static void CheckOdooReuse() {
  var step = new Dictionary<string,object> {
   ["filename"] = "PRESS FINAL.step", ["sha256"] = "step-hash", ["content"] = "current data", ["encoding"] = "gzip"
  };
  var files = new Dictionary<string,object> {
   ["native"] = new Dictionary<string,object> { ["filename"] = "PRESS FINAL.zip", ["sha256"] = "new-zip", ["content"] = "new cad" },
   ["step"] = step
  };
  var payload = new Dictionary<string,object> { ["files"] = files, ["request_id"] = "same-request" };
  var advertised = new Dictionary<string,object> {
   ["published_files"] = new Dictionary<string,object> {
    ["step"] = new Dictionary<string,object> { ["filename"] = step["filename"], ["sha256"] = step["sha256"] },
    ["native"] = new Dictionary<string,object> { ["filename"] = "PRESS FINAL.zip", ["sha256"] = "old-zip" }
   }
  };
  var method = typeof(YayinKurallari).GetMethod("YayinlananDosyalariKullan", BindingFlags.Static | BindingFlags.NonPublic);
  var outgoing = (Dictionary<string,object>)method.Invoke(null, new object[] { payload, advertised });
  var sentFiles = (Dictionary<string,object>)outgoing["files"];
  var sentStep = (Dictionary<string,object>)sentFiles["step"];
  Check((bool)sentStep["reuse"] && !sentStep.ContainsKey("content") && !sentStep.ContainsKey("encoding"),
   "unchanged STEP sends only identity");
  Check(sentFiles["native"] == files["native"], "changed files remain attached");
  Check(step.ContainsKey("content") && (string)outgoing["request_id"] == "same-request",
   "full payload and request ID survive fallback");
  Check(method.Invoke(null, new object[] { payload, new Dictionary<string,object>() }) == payload,
   "old Odoo server receives the original payload");
 }
 static void CheckLargePublicationPlan(string root) {
  var type = typeof(YayinKurallari).Assembly.GetType("Pronom.Copilot.Odoo.MontajYayini");
  var nodeType = type.GetNestedType("Urun", BindingFlags.NonPublic);
  const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
  var tree = Activator.CreateInstance(type, true);
  var products = (System.Collections.IDictionary)type.GetField("Products", flags).GetValue(tree);
  string project = Directory.CreateDirectory(Path.Combine(root, "large")).FullName;
  string folder = Directory.CreateDirectory(Path.Combine(project, "main")).FullName;
  string other = Directory.CreateDirectory(Path.Combine(project, "other")).FullName;
  const int productCount = 160;
  for (int index = 0; index < productCount; index++) {
   string code = "L" + index.ToString("D4");
   var node = Activator.CreateInstance(nodeType, true);
   nodeType.GetField("Code", flags).SetValue(node, code);
   nodeType.GetField("Configuration", flags).SetValue(node, "Default");
   nodeType.GetField("Source", flags).SetValue(node, Path.Combine(folder, code + ".sldprt"));
   foreach (var extension in new[] { ".sldprt", ".eprt", ".step", ".pdf" })
    File.WriteAllText(Path.Combine(folder, code + extension), code);
   products.Add(code, node);
  }
  File.WriteAllText(Path.Combine(other, "L0000.dxf"), "outside the product folder");
  File.WriteAllText(Path.Combine(folder, "L0000_yeni.step"), "another STEP");
  var plan = type.GetMethod("PlanPublicationFiles", flags);
  using (var stopped = new CancellationTokenSource()) {
   stopped.Cancel();
   try {
    plan.Invoke(tree, new object[] { null, project, "fixture", stopped.Token });
    throw new Exception("Cancel must stop preparation before processing files");
   }
   catch (TargetInvocationException error) when (error.InnerException is OperationCanceledException) { count++; }
  }
  var planned = (Dictionary<string, Dictionary<string, string>>)plan.Invoke(tree,
   new object[] { null, project, "fixture", CancellationToken.None });
  Check(planned.Count == productCount && planned.Values.All(files => files.Count >= 4), "large publication keeps all products");
  Check(planned["L0000"].ContainsKey("step:L0000_yeni.step"), "large publication keeps technical variants");
  Check(!planned["L0000"].ContainsKey("dxf"), "complete local files skip unrelated project scan");
  var read = type.GetMethod("ReadFile", BindingFlags.Static | BindingFlags.NonPublic);
  string source = planned["L0000"]["step"];
  string publishedHash = YayinKurallari.Hash(File.ReadAllBytes(source));
  Check(read.Invoke(null, new object[] { products["L0000"], source, publishedHash }) == null,
   "unchanged files are skipped on retry");
  File.AppendAllText(source, "updated");
  var changed = (Dictionary<string, object>)read.Invoke(null, new object[] { products["L0000"], source, publishedHash });
  Check((string)changed["sha256"] == YayinKurallari.Hash(File.ReadAllBytes(source)), "changed files still transfer");
 }
 static void CheckProjectFileMatching(string root) {
  var type = typeof(YayinKurallari).Assembly.GetType("Pronom.Copilot.Odoo.MontajYayini");
  var nodeType = type.GetNestedType("Urun", BindingFlags.NonPublic);
  const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
  var tree = Activator.CreateInstance(type, true);
  var node = Activator.CreateInstance(nodeType, true);
  string project = Directory.CreateDirectory(Path.Combine(root, "projects")).FullName;
  string current = Directory.CreateDirectory(Path.Combine(project, "Selected")).FullName;
  string other = Directory.CreateDirectory(Path.Combine(project, "Other")).FullName;
  nodeType.GetField("Code", flags).SetValue(node, "P130_120");
  nodeType.GetField("Source", flags).SetValue(node, Path.Combine(current, "P130_120.SLDPRT"));
  ((System.Collections.IDictionary)type.GetField("Products", flags).GetValue(tree)).Add("P130_120", node);
  string expectedStep = Path.Combine(current, "P130_120_revA.step");
  File.WriteAllText(expectedStep, "fixture");
  File.WriteAllText(Path.Combine(other, "P130_120.step"), "wrong project");
  File.WriteAllText(Path.Combine(current, "P130_120_A.pdf"), "A");
  File.WriteAllText(Path.Combine(current, "P130_120_B.pdf"), "B");
  File.WriteAllText(Path.Combine(current, "P130.zip"), "wrong reference");
  type.GetMethod("IndexDrive", flags).Invoke(tree, new object[] { project });
  var notices = new List<string>();
  var files = (Dictionary<string,string>)type.GetMethod("FindFiles", flags).Invoke(tree, new[] { node, notices });
  Check(files["step"] == expectedStep, "model project choice wins over a different project's exact filename");
  Check(Path.GetFileName(files["pdf"]) == "P130_120_A.pdf", "first PDF selected deterministically from the matching folder");
  var publicationFiles = (Dictionary<string,string>)type.GetMethod("FindPublicationFiles", flags).Invoke(tree, new[] { node, notices });
  Check(publicationFiles.ContainsKey("pdf:P130_120_B.pdf"), "both PDFs included in assembly publication");
  Check(!files.ContainsKey("native") && notices.Any(note => note.Contains("SLDPRT") && note.Contains("bulunamadı")),
   "missing required format reported without stopping other files");
  Check(!files.ContainsKey("jpg") && !notices.Any(note => note.Contains("JPG")),
   "assembly technical file search does not look for JPG images");
  var catalog = type.GetNestedType("DriveCatalog", BindingFlags.NonPublic);
  var load = catalog.GetMethod("Load", BindingFlags.Static | BindingFlags.NonPublic);
  var args = new object[] { project };
  var first = load.Invoke(null, args);
  Check(ReferenceEquals(first, load.Invoke(null, args)), "repeat scan uses the watched Drive catalog");
  File.WriteAllText(Path.Combine(other, "P130_120.DXF"), "new Drive file");
  object refreshed = null;
  Check(SpinWait.SpinUntil(() => {
   refreshed = load.Invoke(null, args);
   return !ReferenceEquals(first, refreshed);
  }, TimeSpan.FromSeconds(3)), "new filename invalidates Drive catalog");
  var find = catalog.GetMethod("Find", flags);
  Check(((IEnumerable<string>)find.Invoke(refreshed, new object[] { "P130_120" })).Any(
   path => path.EndsWith("P130_120.DXF", StringComparison.OrdinalIgnoreCase)), "new Drive file appears after refresh");
 }
 static void CheckProductPreviews(string root) {
  var type = typeof(YayinKurallari).Assembly.GetType("Pronom.Copilot.Odoo.UrunGorseli");
  var method = type.GetMethod("GetOrCreate", BindingFlags.Static | BindingFlags.NonPublic);
  string source = Path.Combine(root, "preview-model.SLDPRT");
  File.WriteAllText(source, "saved CAD fixture");
  string cache = Path.Combine(root, "image-cache");
  int previews = 0, renders = 0;
  Func<string,bool> preview = path => {
   previews++;
   using (var image = new System.Drawing.Bitmap(1600, 800)) {
    using (var graphics = System.Drawing.Graphics.FromImage(image)) {
     graphics.Clear(System.Drawing.Color.White);
     graphics.FillRectangle(System.Drawing.Brushes.Red, 320, 160, 960, 480);
    }
    image.Save(path, System.Drawing.Imaging.ImageFormat.Bmp);
   }
   return true;
  };
  Func<string,bool> render = path => { renders++; return preview(path); };
  Func<string,Func<string,bool>,Func<string,bool>,string> create = (configuration, first, fallback) =>
   (string)method.Invoke(null, new object[] { cache, source, configuration, "PREVIEW", first, fallback, "" });
  string firstImage = create("Default", preview, render);
  using (var image = System.Drawing.Image.FromFile(firstImage)) {
   Check(image.RawFormat.Guid == System.Drawing.Imaging.ImageFormat.Jpeg.Guid && image.Width == 768 && image.Height == 384,
    "CAD preview becomes a bounded JPEG while preserving aspect ratio");
  }
  Check(create("Default", preview, render) == firstImage && previews == 1 && renders == 0,
   "unchanged source reuses local image without any SolidWorks callback");
  Check(create("Other", preview, render) != firstImage && previews == 2,
   "different CAD configuration has its own cached preview");
  string dependencyImage = (string)method.Invoke(null, new object[] {
   cache, source, "Default", "PREVIEW", preview, render, "changed child revision"
  });
  Check(dependencyImage != firstImage && previews == 3, "changed assembly dependencies invalidate its cached image");
  File.AppendAllText(source, " revision B");
  string revised = create("Default", preview, render);
  Check(revised != firstImage && previews == 4, "changed CAD source regenerates its preview");
  File.WriteAllText(revised, "broken cached JPEG");
  Check(create("Default", preview, render) == revised && previews == 5, "corrupt cached image is regenerated");
  Func<string,bool> missing = path => false;
  Check(File.Exists(create("NoPreview", missing, render)) && renders == 1,
   "missing embedded preview falls back to rendering");
  Func<string,bool> invalid = path => { File.WriteAllText(path, "not a bitmap"); return true; };
  Check(File.Exists(create("InvalidPreview", invalid, render)) && renders == 2,
   "invalid embedded preview falls back to rendering");
  Func<string,bool> comFailure = path => { throw new System.Runtime.InteropServices.COMException("preview unavailable"); };
  Check(File.Exists(create("ComFailure", comFailure, render)) && renders == 3,
   "SolidWorks preview failure falls back to rendering");
  Func<string,bool> redViewport = path => {
   using (var image = new System.Drawing.Bitmap(768, 384)) {
    using (var graphics = System.Drawing.Graphics.FromImage(image)) {
     graphics.Clear(System.Drawing.Color.Red);
     graphics.DrawRectangle(System.Drawing.Pens.White, 180, 80, 380, 200);
    }
    image.Save(path, System.Drawing.Imaging.ImageFormat.Bmp);
   }
   return true;
  };
  Check(File.Exists(create("RedViewport", redViewport, render)) && renders == 4,
   "red corrupted viewport triggers a fresh render");
  Func<string,bool> tinyPart = path => {
   using (var image = new System.Drawing.Bitmap(768, 768)) {
    using (var graphics = System.Drawing.Graphics.FromImage(image)) {
     graphics.Clear(System.Drawing.Color.White);
     graphics.FillRectangle(System.Drawing.Brushes.Gray, 350, 373, 67, 22);
    }
    image.Save(path, System.Drawing.Imaging.ImageFormat.Bmp);
   }
   return true;
  };
  Check(File.Exists(create("TinyPart", tinyPart, render)) && renders == 5,
   "tiny part in a large viewport triggers a fresh fitted render");
  Reject(() => create("Unavailable", missing, missing), "unavailable image reports failure instead of uploading a placeholder");
  Func<string,bool> changing = path => { File.AppendAllText(source, " changed during preview"); return preview(path); };
  Reject(() => create("Changing", changing, render), "model mutation during preview is rejected");
  Check(!Directory.GetFiles(cache, "*.bmp", SearchOption.AllDirectories).Any(),
   "temporary CAD bitmaps are cleaned after success and failure");
  var treeType = typeof(YayinKurallari).Assembly.GetType("Pronom.Copilot.Odoo.MontajYayini");
  var nodeType = treeType.GetNestedType("Urun", BindingFlags.NonPublic);
  const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
  var tree = Activator.CreateInstance(treeType, true);
  var products = (System.Collections.IDictionary)treeType.GetField("Products", fields).GetValue(tree);
  string assemblySource = Path.Combine(root, "preview-parent.SLDASM");
  File.WriteAllText(assemblySource, "assembly fixture");
  foreach (var code in new[] { "ASSEMBLY", "PART" }) {
   var node = Activator.CreateInstance(nodeType, true);
   nodeType.GetField("Code", fields).SetValue(node, code);
   nodeType.GetField("Source", fields).SetValue(node, code == "PART" ? source : assemblySource);
   nodeType.GetField("Configuration", fields).SetValue(node, "Default");
   if (code == "ASSEMBLY")
    ((Dictionary<string,int>)nodeType.GetField("Children", fields).GetValue(node))["PART"] = 2;
   products.Add(code, node);
  }
  var versionMethod = treeType.GetMethod("ImageVersions", fields);
  var before = (Dictionary<string,(string Revision,DateTime LatestWrite)>)versionMethod.Invoke(tree, null);
  File.AppendAllText(source, " changed component geometry");
  var after = (Dictionary<string,(string Revision,DateTime LatestWrite)>)versionMethod.Invoke(tree, null);
  Check(before["ASSEMBLY"].Revision != after["ASSEMBLY"].Revision,
   "component file change invalidates parent assembly image even when assembly file stays unchanged");
 }
 static void CheckLinkedStep(string root) {
  string sourceFolder = Directory.CreateDirectory(Path.Combine(root, "linked-source")).FullName;
  string packFolder = Directory.CreateDirectory(Path.Combine(root, "linked-pack")).FullName;
  string linked = Path.Combine(sourceFolder, "PRESS FINAL.STEP");
  string placeholder = Path.Combine(sourceFolder, "PRESS FINAL.STEP.SLDASM");
  File.WriteAllText(linked, "ISO-10303-21;");
  var type = typeof(YayinKurallari).Assembly.GetType("Pronom.Copilot.Odoo.DriveAktarimi");
  const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
  var find = type.GetMethod("FindLinkedStep", flags);
  var include = type.GetMethod("IncludeLinkedStep", flags);
  var require = type.GetMethod("RequirePackedFile", flags);
  Check((string)find.Invoke(null, new object[] { "", placeholder, sourceFolder }) == linked,
   "STEP-backed SolidWorks placeholder resolves to the real STEP");
  Check((string)find.Invoke(null, new object[] { linked, "DifferentName.SLDASM", sourceFolder }) == linked,
   "SolidWorks import reference takes precedence over the native display name");
  include.Invoke(null, new object[] { packFolder, linked });
  string packagedStep = Path.Combine(packFolder, "PRESS FINAL.STEP");
  Check(File.ReadAllBytes(packagedStep).SequenceEqual(File.ReadAllBytes(linked)),
   "original source STEP is copied without requiring the placeholder to appear in Pack and Go");
  include.Invoke(null, new object[] { packFolder, linked });
  File.WriteAllText(packagedStep, "other STEP");
  Reject(() => include.Invoke(null, new object[] { packFolder, linked }), "conflicting STEP cannot overwrite a Pack and Go file");
  string native = Path.Combine(sourceFolder, "Native.SLDPRT");
  var targets = new Dictionary<string, string> { [native] = "Renamed.SLDPRT" };
  Reject(() => require.Invoke(null, new object[] { packFolder, native, targets }), "missing native component still rejected");
  string renamed = Path.Combine(packFolder, "Renamed.SLDPRT");
  File.WriteAllText(renamed, "native part");
  Check((string)require.Invoke(null, new object[] { packFolder, native, targets }) == renamed,
   "Pack and Go destination accepted for a native component");
  targets[native] = linked;
  Reject(() => require.Invoke(null, new object[] { packFolder, native, targets }), "external destination does not satisfy native check");
 }
 sealed class LostResponse:DelegatingHandler {
  bool lost;
  public LostResponse():base(new HttpClientHandler{CookieContainer=new CookieContainer(),AllowAutoRedirect=false}){}
  protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){var response=await base.SendAsync(request,token);if(!lost&&request.RequestUri.AbsolutePath.EndsWith("pronom_copilot_publish")){lost=true;response.Dispose();throw new HttpRequestException("Synthetic response loss after server reply");}return response;}
 }
 static void CheckBatchDrive(string root) {
  const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;
  var assembly = typeof(YayinKurallari).Assembly;
  var treeType = assembly.GetType("Pronom.Copilot.Odoo.MontajYayini", true);
  var nodeType = treeType.GetNestedType("Urun", BindingFlags.NonPublic);
  var tree = Activator.CreateInstance(treeType, true);
  var products = (System.Collections.IDictionary)treeType.GetField("Products", flags).GetValue(tree);
  string folder = Directory.CreateDirectory(Path.Combine(root, "batch-drive")).FullName;
  object Add(string code, bool isAssembly) {
   var node = Activator.CreateInstance(nodeType, true);
   string source = Path.Combine(folder, code + (isAssembly ? ".sldasm" : ".sldprt"));
   File.WriteAllText(source, code);
   nodeType.GetField("Code", flags).SetValue(node, code);
   nodeType.GetField("Source", flags).SetValue(node, source);
   nodeType.GetField("Configuration", flags).SetValue(node, "Default");
   nodeType.GetField("Assembly", flags).SetValue(node, isAssembly);
   products.Add(code, node);
   return node;
  }
  var main = Add("MAIN", true); var sub = Add("SUB", true); var part = Add("PART", false);
  Dictionary<string,int> ChildrenOf(object node) => (Dictionary<string,int>)nodeType.GetField("Children", flags).GetValue(node);
  ChildrenOf(main).Add("SUB", 3); ChildrenOf(main).Add("PART", 5); ChildrenOf(sub).Add("PART", 2);
  var batchType = assembly.GetType("Pronom.Copilot.Odoo.MontajDriveAktarimi", true);
  var planMethod = batchType.GetMethod("Plan", flags);
  var plan = (System.Collections.IList)planMethod.Invoke(null, new[] { tree });
  Check(plan.Count == 3, "batch exports a repeated component once, including nested children");
  Check(ReferenceEquals(plan[0],part) && ReferenceEquals(plan[1],sub) && ReferenceEquals(plan[2],main),
   "batch exports dependencies before subassembly and root");
  ChildrenOf(sub).Add("MAIN", 1);
  Reject(() => planMethod.Invoke(null,new[] {tree}), "batch cycles rejected before files are created");
  ChildrenOf(sub).Remove("MAIN"); ChildrenOf(sub).Add("MISSING", 1);
  Reject(() => planMethod.Invoke(null,new[] {tree}), "batch unresolved child rejected");
  ChildrenOf(sub).Remove("MISSING");
  var issues = new List<string>(); var format = batchType.GetMethod("ExportFormat", flags);
  string failed = Path.Combine(folder,"failed.step");
  Action fail = () => { File.WriteAllText(failed,"partial"); throw new IOException("translator failure"); };
  format.Invoke(null,new object[] {"STEP",failed,fail,issues});
  Check(!File.Exists(failed) && issues.Count==1 && issues[0].Contains("translator failure"),
   "failed export removes partial data and reports the affected format");
  string successful = Path.Combine(folder,"ok.pdf");
  format.Invoke(null,new object[] {"PDF",successful,(Action)(()=>File.WriteAllText(successful,"%PDF")),issues});
  Check(File.Exists(successful) && issues.Count==1,"a failed STEP does not prevent PDF export");
  format.Invoke(null,new object[] {"PDF",failed,(Action)(()=>{}),issues});
  Check(issues.Count==2,"missing output is reported even if CAD returns without an exception");
  Reject(()=>format.Invoke(null,new object[] {"PDF",failed,(Action)(()=>{throw new OperationCanceledException();}),issues}),
   "cancellation propagates instead of being reported as a broken format");
  string stage=Directory.CreateDirectory(Path.Combine(folder,"stage")).FullName;
  foreach(string ext in new[] {".sldprt",".step",".pdf",".jpg",".eprt"}) File.WriteAllText(Path.Combine(stage,"PART"+ext),ext);
  string version=((Dictionary<string,(string Revision,DateTime LatestWrite)>)treeType.GetMethod("ImageVersions",flags).Invoke(tree,null))["PART"].Revision;
  string revision=(string)batchType.GetMethod("Revision",flags).Invoke(null,new object[]{part,version,"SW2020"});
  var manifest=new Dictionary<string,object>{["batch_revision"]=revision,["source"]=YayinKurallari.Hash(File.ReadAllBytes(Path.Combine(folder,"PART.sldprt"))),
   ["configuration"]="Default",["drawing"]=null,["assembly_tree"]=null,["step_profile"]="default",["image_profile"]="neutral-preview-v4"};
  var commit=batchType.GetMethod("Commit",flags);
  string destination=(string)commit.Invoke(null,new object[]{folder,"PART",stage,manifest});
  Check(File.Exists(Path.Combine(destination,"yayin.json")),"completed batch generation is discoverable only after manifest commit");
  var generated=batchType.GetMethod("GeneratedFiles",flags);
  Dictionary<string,string> Read(bool complete,string profile="SW2020") =>
   (Dictionary<string,string>)generated.Invoke(null,new object[]{folder,part,version,profile,complete});
  Check(Read(true).Count==5,"all five generated formats reusable without SolidWorks translation");
  string imageManifestPath=Path.Combine(destination,"yayin.json");
  string currentImageManifest=File.ReadAllText(imageManifestPath);
  File.WriteAllText(imageManifestPath,currentImageManifest.Replace("neutral-preview-v4","legacy-preview"));
  Check(Read(false).Count==4 && !Read(false).ContainsKey("jpg") && Read(false).ContainsKey("step"),
   "legacy image profile regenerates only JPG while preserving expensive STEP export");
  Check(Read(true).Count==0,"legacy image cannot qualify as a complete current batch");
  File.WriteAllText(imageManifestPath,currentImageManifest);
  Check(Read(true,"SW2023").Count==0,"changed translator/export profile invalidates cached outputs");
  var planned=(Dictionary<string,Dictionary<string,string>>)treeType.GetMethod("PlanPublicationFiles",flags)
   .Invoke(tree,new object[]{folder,Path.Combine(folder,"unavailable-projects"),"SW2020",CancellationToken.None});
  var found=planned["PART"];
  Check(found.Count==5 && found["step"]==Path.Combine(destination,"PART.step") &&
   found["jpg"]==Path.Combine(destination,"PART.jpg"),"publication uses verified Drive files and image without loading CAD");
  File.WriteAllText(Path.Combine(destination,"PART.step"),"corrupted");
  Check(Read(true).Count==0,"corrupt output forces regeneration on next batch");
  Check(Read(false).Count==4 && !Read(false).ContainsKey("step"),"partial publication keeps valid formats and rejects corrupted STEP");
  string reusedPdf=Path.Combine(folder,"reused.pdf"); bool translated=false;
  batchType.GetMethod("PrepareFormat",flags).Invoke(null,new object[]{"PDF","pdf",reusedPdf,Read(false),
   (Action)(()=>{translated=true;}),new List<string>()});
  Check(!translated && File.ReadAllBytes(reusedPdf).SequenceEqual(File.ReadAllBytes(Path.Combine(destination,"PART.pdf"))),
   "retry of a partial batch copies valid PDF without repeating CAD translation");
  File.WriteAllText(Path.Combine(folder,"PART.slddrw"),"new drawing");
  Check(Read(false).Count==0,"new or changed source drawing invalidates prior generated PDF/package");
  File.Delete(Path.Combine(folder,"PART.slddrw"));
  var hashes=(Dictionary<string,object>)manifest["files"];
  hashes["../escape.pdf"]="bad";
  File.WriteAllText(Path.Combine(destination,"yayin.json"),new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(manifest));
  Check(Read(false).Count==0,"manifest path traversal cannot select files outside generated folder");
  var versions=(Dictionary<string,(string Revision,DateTime LatestWrite)>)treeType.GetMethod("ImageVersions",flags).Invoke(tree,null);
  foreach(var item in new[] {main,sub}) {
   string code=(string)nodeType.GetField("Code",flags).GetValue(item);
   string assemblyStage=Directory.CreateDirectory(Path.Combine(folder,code+"-files")).FullName;
   foreach(string ext in new[]{".sldasm",".step",".pdf",".jpg",".easm"}) File.WriteAllText(Path.Combine(assemblyStage,code+ext),code+ext);
   string itemRevision=(string)batchType.GetMethod("Revision",flags).Invoke(null,new object[]{item,versions[code].Revision,"SW2020"});
   var itemManifest=new Dictionary<string,object>{["batch_revision"]=itemRevision,["configuration"]="Default",["image_profile"]="neutral-preview-v3"};
   string saved=(string)commit.Invoke(null,new object[]{folder,code,assemblyStage,itemManifest});
   Check(!Directory.GetFiles(saved).Any(file=>Path.GetExtension(file).Equals(".zip",StringComparison.OrdinalIgnoreCase)),code+" exports loose files without ZIP");
  }
  var assemblyPlan=(Dictionary<string,Dictionary<string,string>>)treeType.GetMethod("PlanPublicationFiles",flags)
   .Invoke(tree,new object[]{folder,Path.Combine(folder,"unavailable-projects"),"SW2020",CancellationToken.None});
  foreach(var item in new[]{main,sub}) {
   string code=(string)nodeType.GetField("Code",flags).GetValue(item);
   var own=assemblyPlan[code];
   Check(own.Count==4 && Path.GetFileName(own["native"])==code+".sldasm" &&
    own.Values.All(path=>Path.GetFileNameWithoutExtension(path)==code),code+" publication keeps its own direct native, STEP, PDF and eDrawings");
  }
  Check((bool)treeType.GetMethod("UsesIndividualAssemblyFiles",flags).Invoke(tree,new object[]{assemblyPlan}),"direct assembly publication requires the matching server capability before creating products");
  using(var launcher=new FlowLayoutPanel()) {
   launcher.Controls.Add(new Label{Text="CoPilot"});launcher.Controls.Add(new Button{Text="Ürün kartı"});
   CopilotMenu.Attach(launcher,null);
   Check(launcher.Controls.ContainsKey("PronomDriveAktar") && launcher.Controls.ContainsKey("PronomMontajDriveAktar"),
    "menu exposes separate single-document and whole-tree export buttons");
   Check(launcher.Controls.IndexOf(launcher.Controls["PronomMontajDriveAktar"])==launcher.Controls.IndexOf(launcher.Controls["PronomDriveAktar"])+1,
    "batch export appears beside the existing export in menu order");
   CopilotMenu.Attach(launcher,null);
   Check(launcher.Controls.Cast<Control>().Count(control=>control.Name=="PronomMontajDriveAktar")==1,"menu attachment is idempotent");
  }
 }
 static void CheckPlatePilot() {
  var type = typeof(YayinKurallari).Assembly.GetType("Pronom.Copilot.Odoo.PlakaPlani", true);
  const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
  var parse = type.GetMethod("Parse", BindingFlags.Static | BindingFlags.NonPublic);
  object Plan(string request) => parse.Invoke(null, new object[] { request });
  var plate = Plan("120 × 80 × 6 mm plaka oluştur. Dört köşeye, merkezleri iki kenardan da 10 mm içeride olacak şekilde Ø8 mm delik aç.");
  Check(plate != null, "full natural language plate command routes to local plan");
  var centers = ((double X,double Y)[]) type.GetProperty("Centers", instance).GetValue(plate);
  Check(centers.SequenceEqual(new[] { (-50d,-30d), (50d,-30d), (50d,30d), (-50d,30d) }), "four hole centers use specified edge offset");
  double volume = (double)type.GetProperty("VolumeM3", instance).GetValue(plate);
  Check(Math.Abs(volume - (120 * 80 - 4 * Math.PI * 4 * 4) * 6e-9) < 1e-14, "part acceptance uses known expected volume");
  var decimalPlate = Plan("Delikli plaka: 120x80x6,5 mm, 4 delik, Ø8,2 mm, kenar payı 10 mm");
  Check((double)type.GetField("Thickness", instance).GetValue(decimalPlate) == 6.5, "decimal comma is interpreted in millimetres");
  Reject(() => Plan("Delikli plaka: 120x80x6 mm, 4 delik, Ø20 mm, kenar payı 10 mm"), "holes tangent to outer edge fail");
  Reject(() => Plan("Delikli plaka: 20x80x6 mm, 4 delik, Ø8 mm, kenar payı 9 mm"), "intersecting holes fail");
  Check(Plan("Delikli plaka: 120x80x6 mm, 4 delik, Ø8 mm, kenar payı 10 mm ve köşeleri yuvarla") == null,
   "additional instructions are left to the existing planner");
  Check(Plan("İki parçalı montaj oluştur") == null, "assembly prompt stays on existing path");
 }
 [STAThread]static int Main(string[] args){try{
  if(args.Contains("--show")){Application.EnableVisualStyles();Application.Run(new YayinPenceresi("P00123","Örnek işlenmiş parça","A"));return 0;}
  string root=Path.Combine(System.Environment.GetEnvironmentVariable("COPILOT_TEST_ROOT")??Path.GetTempPath(),"t-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
  try{
   Check(YayinKurallari.Kod("p00123")=="P00123","case normalization");
   Check(YayinKurallari.DosyaKodu("P130_120.dxf")=="P130_120","extension-only reference");
   Check(YayinKurallari.DosyaKodu("P130.4_120.dxf")=="P130.4_120","interior dot preserved");
   Reject(()=>YayinKurallari.Kod("../P00123"),"path reference");
   var pdf=Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj<</Type/Catalog>>endobj\n%%EOF\n");var step=Encoding.ASCII.GetBytes("ISO-10303-21;\nHEADER;ENDSEC;\nDATA;ENDSEC;\nEND-ISO-10303-21;");
   File.WriteAllText(Path.Combine(root,"P00123.STL"),"retired format");File.WriteAllBytes(Path.Combine(root,"P00123.PDF"),pdf);File.WriteAllBytes(Path.Combine(root,"P00123.STP"),step);File.WriteAllText(Path.Combine(root,"P001230.pdf"),"not same reference");File.WriteAllText(Path.Combine(root,"P00123.edrw"),"drawing export not included");
   File.WriteAllText(Path.Combine(root,"P00123_120.dxf"),"different product");
   var files=YayinKurallari.Tara(root,"P00123");Check(files.Count==4,"exact stems and underscore suffixes for supported formats");Check(files.Single(f=>f.Tur=="step").Yol.EndsWith(".STP"),"STP accepted");
   Check(YayinKurallari.Tara(root,"P00123_120").Single().Tur=="dxf","underscore product found separately");
   var package=YayinKurallari.Paket("P00123","Parça adı","A",files);var data=(Dictionary<string,object>)package["files"];Check(data.Count==4,"package formats");Check(Convert.FromBase64String((string)((Dictionary<string,object>)data["pdf"])["content"]).SequenceEqual(pdf),"exact byte snapshot");
   Reject(()=>YayinKurallari.Paket("P00123","","",files),"empty name");Check(((Dictionary<string,object>)YayinKurallari.Paket("P00123","x","",Array.Empty<YayinDosyasi>())["files"]).Count==0,"publication without technical files");Reject(()=>YayinKurallari.Paket("P00123","x","",files.Concat(files.Take(1))),"duplicate format");
   using(var locked=new FileStream(Path.Combine(root,"P00123.PDF"),FileMode.Open,FileAccess.ReadWrite,FileShare.None))Reject(()=>YayinKurallari.Paket("P00123","x","",files),"locked file");
   File.WriteAllBytes(Path.Combine(root,"P00123.step"),step);Check(YayinKurallari.Tara(root,"P00123").Count(f=>f.Tur=="step")==2,"ambiguity preserved for explicit selection");
   Check(YayinKurallari.Sunucu("http://192.168.0.10:8069").Port==8069,"LAN URL");Reject(()=>YayinKurallari.Sunucu("http://example.com"),"remote HTTP");Reject(()=>YayinKurallari.Sunucu("http://u:p@127.0.0.1:8069"),"embedded credentials");
   CheckDriveSnapshotRecovery(root);
   CheckPublishStatus();
   CheckSilentCompletion();
   CheckStableDrive(root);
   CheckLateTransferRollback(root);
   CheckAllFormatOverwrite(root);
   CheckSupplementalCacheUpdates(root);
   CheckDrivePackage(root);
   CheckAssemblyPackage(root);
   CheckPublicationLimits(root);
   CheckCompressedAssembly(root);
   CheckStepReuse(root);
   CheckOdooReuse();
   CheckPlatePilot();
   CheckLargePublicationPlan(root);
   CheckProjectFileMatching(root);
   CheckProductPreviews(root);
   CheckLinkedStep(root);
   CheckBatchDrive(root);
   if (!args.Contains("--publication-only")) {
   var old=Assembly.LoadFrom(args[0]);var type=old.GetType("SolidWorksCopilot.ProductCardForm",true);using(var card=(Form)Activator.CreateInstance(type,new object[]{null})){var button=Children(card).OfType<Button>().Single(b=>b.Name=="PronomOdooYayin");Check(!button.Enabled,"preview card cannot publish without CAD");Check(Children(card).OfType<Button>().Any(b=>b.Text=="Özel özelliklere uygula"),"original apply remains");}
   }
   Console.WriteLine("GECTI: "+count+" local Co-Pilot checks.");
   if(args.Contains("--http")){SynchronizationContext.SetSynchronizationContext(null);Http(files,package).GetAwaiter().GetResult();}
  }finally{Directory.Delete(root,true);}return 0;
 }catch(Exception error){Console.Error.WriteLine(error);return 1;}}
 static string TestSetting(string name) => System.Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException(name + " tanımlanmalı.");
 static async Task Http(List<YayinDosyasi> files,Dictionary<string,object> package){
  var destination=new Uri("http://127.0.0.1:8071");using(var session=new OdooIstemcisi(destination,new LostResponse())){
   await session.Giris(TestSetting("COPILOT_TEST_DB"), TestSetting("COPILOT_TEST_USER"), TestSetting("COPILOT_TEST_PASSWORD"));
   var check=await session.Kontrol("P00123");Check(!Convert.ToBoolean(check["exists"]),"fresh test reference");package["request_id"]=Guid.NewGuid().ToString();package["expected_write_date"]=false;
   bool lost=false;try{await session.Yayinla(package);}catch(HttpRequestException){lost=true;}Check(lost,"server response loss exercised");var result=await session.Yayinla(package);Check(Convert.ToBoolean(result["replayed"]),"idempotent replay over real HTTP");
   var updated=await session.Kontrol("P00123");Check(Convert.ToBoolean(updated["exists"])&&Convert.ToString(updated["name"])=="Parça adı","product persisted through real API");
   package["request_id"]=Guid.NewGuid().ToString();package["expected_write_date"]=updated["write_date"];package["name"]="Güncel parça";var newer=await session.Yayinla(package);Check(Convert.ToInt32(newer["product_id"])==Convert.ToInt32(result["product_id"]),"update preserves product id");
   Console.WriteLine("GECTI: real HTTP login, preflight, lost-response retry, atomic publication and update. Total "+count+" checks.");
  }
 }
}
