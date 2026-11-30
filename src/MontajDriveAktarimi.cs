using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace Pronom.Copilot.Odoo
{
    internal static class MontajDriveAktarimi
    {
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        const string Schema = "assembly-drive-individual-v2";

        internal static string Profile(ISldWorks app)
        {
            return Json.Serialize(new object[] {
                app.RevisionNumber(),
                app.GetUserPreferenceIntegerValue((int)swUserPreferenceIntegerValue_e.swStepAP),
                app.GetUserPreferenceIntegerValue((int)swUserPreferenceIntegerValue_e.swStepExportPreference),
                app.GetUserPreferenceToggle((int)swUserPreferenceToggle_e.swStepExportSplitPeriodic),
                app.GetUserPreferenceToggle((int)swUserPreferenceToggle_e.swStepExport3DCurveFeatures),
                TemplateRevision(app)
            });
        }

        static string TemplateRevision(ISldWorks app)
        {
            string template = SolidWorksTemplates.FindDrawing(app);
            if (!File.Exists(template)) return "no-template";
            var file = new FileInfo(template);
            return file.FullName + ":" + file.Length + ":" + file.LastWriteTimeUtc.Ticks;
        }

        internal sealed class Result
        {
            internal int Completed, Reused, Incomplete;
            internal bool Cancelled, HasWarnings;
            internal bool CompletedSilently => !Cancelled && Incomplete == 0 && !HasWarnings;
            internal string ReportPath;
            internal readonly List<string> Lines = new List<string>();
            internal string Text => $"{Completed} ürün aktarıldı · {Reused} güncel ürün yeniden kullanılabilir · {Incomplete} eksik ürün" +
                (Cancelled ? "\r\nİşlem kullanıcı tarafından durduruldu." : "") + "\r\n\r\n" + string.Join("\r\n", Lines) +
                (ReportPath == null ? "" : "\r\n\r\nRapor: " + ReportPath);
        }

        internal static List<MontajYayini.Urun> Plan(MontajYayini tree)
        {
            var result = new List<MontajYayini.Urun>();
            var visited = new HashSet<string>();
            var visiting = new HashSet<string>();
            void Visit(string code) {
                if (visited.Contains(code)) return;
                if (!visiting.Add(code)) throw new IOException("Montaj ağacı döngü içeriyor: " + code);
                if (!tree.Products.TryGetValue(code, out var product))
                    throw new IOException("Montaj bileşeni bulunamadı: " + code);
                foreach (string child in product.Children.Keys.OrderBy(key => key, StringComparer.Ordinal)) Visit(child);
                visiting.Remove(code);
                visited.Add(code);
                result.Add(product);
            }
            foreach (string code in tree.Products.Keys.OrderBy(key => key, StringComparer.Ordinal)) Visit(code);
            return result;
        }

        static string Revision(MontajYayini.Urun product, string treeRevision, string solidworks)
        {
            string drawing = Path.ChangeExtension(product.Source, ".slddrw");
            return YayinKurallari.Hash(Encoding.UTF8.GetBytes(Schema + "\n" + solidworks + "\n" + treeRevision + "\n" +
                (File.Exists(drawing) ? DriveAktarimi.HashFile(drawing) : "auto-pdf")));
        }

        internal static Dictionary<string, string> GeneratedFiles(string root, MontajYayini.Urun product,
            string treeRevision, string solidworks, bool requireComplete)
        {
            var found = new Dictionary<string, string>();
            var latest = DriveAktarimi.LatestGeneration(new DirectoryInfo(Path.Combine(root, product.Code)));
            if (latest == null) return found;
            try {
                var manifest = Json.Deserialize<Dictionary<string, object>>(
                    File.ReadAllText(Path.Combine(latest.FullName, "yayin.json")));
                if (!manifest.TryGetValue("batch_revision", out var version) ||
                    !Equals(version, Revision(product, treeRevision, solidworks)) ||
                    !manifest.TryGetValue("configuration", out var configuration) || !Equals(configuration, product.Configuration))
                    return found;
                var hashes = (Dictionary<string, object>)manifest["files"];
                foreach (var pair in hashes) {
                    if (pair.Key != Path.GetFileName(pair.Key) || !YayinKurallari.Eslesir(pair.Key, product.Code))
                        return new Dictionary<string, string>();
                    string kind = YayinKurallari.Tur(pair.Key);
                    if (kind == null) continue;
                    if (kind == "jpg" && (!manifest.TryGetValue("image_profile", out var imageProfile) ||
                        !Equals(imageProfile, UrunGorseli.Profile))) continue;
                    string path = Path.Combine(latest.FullName, pair.Key);
                    if (!File.Exists(path) || !Equals(pair.Value, DriveAktarimi.HashFile(path)))
                        continue;
                    if (!found.ContainsKey(kind)) found.Add(kind, path);
                }
                if (requireComplete && !Complete(product, found))
                    return new Dictionary<string, string>();
                return found;
            }
            catch (IOException) { return new Dictionary<string, string>(); }
            catch (UnauthorizedAccessException) { return new Dictionary<string, string>(); }
            catch (ArgumentException) { return new Dictionary<string, string>(); }
            catch (InvalidOperationException) { return new Dictionary<string, string>(); }
            catch (KeyNotFoundException) { return new Dictionary<string, string>(); }
            catch (InvalidCastException) { return new Dictionary<string, string>(); }
        }

        static bool Complete(MontajYayini.Urun product, Dictionary<string, string> files) =>
            !new[] { "native", "step", "pdf", "jpg", "edrawings" }.Except(files.Keys).Any();

        // The CAD revision does not include separately saved DXF/Parasolid files.
        // Do not skip a product just because its five core formats are unchanged.
        internal static bool SupplementalSourcesUnchanged(string code, string source, Dictionary<string, string> previous)
        {
            bool unchanged = true;
            foreach (string kind in new[] { "dxf", "parasolid" }) {
                try {
                    string current = DriveAktarimi.FindSupplemental(code, kind,
                        kind == "dxf" ? "DXF" : "Parasolid", Path.GetDirectoryName(source));
                    if (current == null) {
                        if (previous.Remove(kind)) unchanged = false;
                        continue;
                    }
                    if (!previous.TryGetValue(kind, out var cached) ||
                        Path.GetFileName(current) != Path.GetFileName(cached) ||
                        DriveAktarimi.HashFile(current) != DriveAktarimi.HashFile(cached)) {
                        previous.Remove(kind);
                        unchanged = false;
                    }
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) {
                    previous.Remove(kind);
                    unchanged = false; // The existing per-format export reports the actual error.
                }
            }
            return unchanged;
        }

        internal static void PrepareFormat(string label, string kind, string output, Dictionary<string, string> previous,
            Action export, List<string> issues)
        {
            ExportFormat(label, output, () => {
                if (previous.TryGetValue(kind, out var cached)) DriveAktarimi.CopyWithHash(cached, output);
                else export();
            }, issues);
        }

        internal static string Commit(string root, string code, string stage, Dictionary<string, object> manifest)
            => DriveAktarimi.Commit(root, code, stage, manifest);

        internal static void ExportFormat(string label, string output, Action export, List<string> issues)
        {
            try {
                export();
                if (!File.Exists(output) || new FileInfo(output).Length == 0)
                    throw new IOException("Dosya oluşturulamadı.");
            }
            catch (Exception error) when (!(error is OperationCanceledException)) {
                if (File.Exists(output)) File.Delete(output);
                lock (issues) issues.Add(label + ": " + error.Message);
            }
        }

        internal static Result Export(ISldWorks app, ModelDoc2 model, Action<string, int, int> progress, Func<bool> cancelled)
        {

            {
            if (model.GetType() != (int)swDocumentTypes_e.swDocASSEMBLY)
                throw new InvalidOperationException("Montaj ağacını aktarmak için ana montajı açın.");
            string root = DriveAktarimi.Root();
            var tree = MontajYayini.Capture(model, model.GetTitle());
            var plan = Plan(tree);
            foreach (var product in plan) {
                if (!File.Exists(product.Source) || product.Document.GetSaveFlag())
                    throw new IOException("Önce tüm bileşenleri ayrı dosya olarak kaydedin: " + product.Code);
                string expected = product.Assembly ? ".sldasm" : ".sldprt";
                if (!Path.GetExtension(product.Source).Equals(expected, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Yerel SolidWorks dosyası gerekli: " + product.Code + " (" + expected + ")");
            }
            var versions = tree.ImageVersions();
            var originals = plan.ToDictionary(product => product.Source,
                product => product.Document.ConfigurationManager.ActiveConfiguration.Name, StringComparer.OrdinalIgnoreCase);
            var originalVisibility = plan.ToDictionary(product => product.Source, product => product.Document.Visible,
                StringComparer.OrdinalIgnoreCase);
            string solidworks = Profile(app);
            string workspace = Path.Combine(Path.GetTempPath(), "pronom-batch-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(workspace);
            var result = new Result();
            var timer = Stopwatch.StartNew();
            try {
                for (int index = 0; index < plan.Count; index++) {
                    if (cancelled()) { result.Cancelled = true; break; }
                    var product = plan[index];
                    progress(product.Code + " · Önceki aktarım kontrol ediliyor…", index, plan.Count);
                    var previous = GeneratedFiles(root, product, versions[product.Code].Revision, solidworks, false);
                    if (SupplementalSourcesUnchanged(product.Code, product.Source, previous) && Complete(product, previous)) {
                        result.Reused++;
                        result.Lines.Add(product.Code + " · Güncel dosyalar korundu.");
                        continue;
                    }
                    var issues = new List<string>();
                    string stage = Path.Combine(workspace, "urun-" + index);
                    Directory.CreateDirectory(stage);
                    try {
                        Activate(app, product.Document, product.Configuration);
                        var selection = product.Document.SelectionManager as SelectionMgr;
                        bool suspended = false;
                        try {
                            if (selection != null) { selection.SuspendSelectionList(); suspended = true; }
                            product.Document.ClearSelection2(true);
                            string fingerprint = product.Assembly ? versions[product.Code].Revision : null;
                            string sourceHash = DriveAktarimi.HashFile(product.Source);
                            string drawing = Path.ChangeExtension(product.Source, ".slddrw");
                            string drawingHash = File.Exists(drawing) ? DriveAktarimi.HashFile(drawing) : null;
                            string revision = Revision(product, versions[product.Code].Revision, solidworks);
                            string native = Path.Combine(stage, product.Code + (product.Assembly ? ".sldasm" : ".sldprt"));
                            PrepareFormat(product.Assembly ? "SLDASM" : "SLDPRT", "native", native, previous,
                                () => DriveAktarimi.CopyWithHash(product.Source, native), issues);
                            string profile = DriveAktarimi.ExportProductFormats(app, product.Document, root, stage, product.Code,
                                sourceHash, product.Configuration, fingerprint, drawingHash == null ? null : drawing,
                                message => progress(product.Code + " · " + message, index, plan.Count),
                                (label, kind, output, write) => PrepareFormat(label, kind, output, previous, write, issues),
                                () => CheckCancellation(cancelled), product.Configuration);
                            CheckCancellation(cancelled);
                            // Configuration switching can dirty a document in memory; source bytes must stay unchanged.
                            if (sourceHash != DriveAktarimi.HashFile(product.Source) ||
                                versions[product.Code].Revision != tree.ImageVersionsFor(product.Code)[product.Code].Revision ||
                                revision != Revision(product, versions[product.Code].Revision, solidworks))
                                throw new IOException("Kaynak dosya aktarım sırasında değişti. Yeniden deneyin.");
                            progress(product.Code + " · Drive’a yazılıyor…", index, plan.Count);
                            if (Directory.GetFiles(stage).Length == 0) throw new IOException("Hiçbir dosya oluşturulamadı.");
                            string destination = Commit(root, product.Code, stage, new Dictionary<string, object> {
                                ["source"] = sourceHash, ["drawing"] = drawingHash, ["configuration"] = product.Configuration,
                                ["assembly_tree"] = fingerprint, ["step_profile"] = profile, ["batch_revision"] = revision,
                                ["image_profile"] = UrunGorseli.Profile
                            });
                            if (issues.Count == 0) result.Completed++; else result.Incomplete++;
                            result.Lines.Add(product.Code + " · " + destination);
                            foreach (string issue in issues) result.Lines.Add("  Eksik · " + issue);
                        }
                        finally { if (suspended) selection.ResumeSelectionList2(false); }
                    }
                    catch (OperationCanceledException) { result.Cancelled = true; break; }
                    catch (Exception error) {
                        result.Incomplete++;
                        result.Lines.Add(product.Code + " · Aktarılamadı: " + error.Message);
                    }
                    progress(product.Code, index + 1, plan.Count);
                }
            }
            finally {
                foreach (var product in plan) {
                    try {
                        string previous = originals[product.Source];
                        if (product.Document.ConfigurationManager.ActiveConfiguration.Name != previous && !product.Document.ShowConfiguration2(previous))
                            throw new IOException("Önceki yapılandırma geri yüklenemedi.");
                        product.Document.Visible = originalVisibility[product.Source];
                    }
                    catch (Exception error) { result.HasWarnings = true; result.Lines.Add(product.Code + " · Geri yükleme uyarısı: " + error.Message); }
                }
                try { Activate(app, model, originals[model.GetPathName()]); }
                catch (Exception error) { result.HasWarnings = true; result.Lines.Add("Ana montaj etkinleştirilemedi: " + error.Message); }
                try { Directory.Delete(workspace, true); }
                catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            result.Lines.Add("Toplam süre: " + timer.Elapsed.ToString(@"hh\:mm\:ss"));
            string reports = Path.Combine(root, "AktarimRaporlari");
            try {
                Directory.CreateDirectory(reports);
                result.ReportPath = Path.Combine(reports, "Montaj-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".txt");
                File.WriteAllText(result.ReportPath, result.Text, new UTF8Encoding(true));
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) {
                result.HasWarnings = true;
                result.ReportPath = null;
                result.Lines.Add("Rapor Drive’a kaydedilemedi: " + error.Message);
            }
            return result;

            }
        }

        static void CheckCancellation(Func<bool> cancelled) { if (cancelled()) throw new OperationCanceledException(); }

        static void Activate(ISldWorks app, ModelDoc2 model, string configuration)
        {
            model.Visible = true;
            int errors = 0;
            var active = app.ActivateDoc3(model.GetPathName(), false,
                (int)swRebuildOnActivation_e.swDontRebuildActiveDoc, ref errors) as ModelDoc2;
            if (active == null || app.IsSame(active, model) != (int)swObjectEquality.swObjectSame)
                throw new IOException("Model etkinleştirilemedi: " + model.GetTitle() + " (" + errors + ")");
            if (model.ConfigurationManager.ActiveConfiguration.Name != configuration && !model.ShowConfiguration2(configuration))
                throw new IOException("Yapılandırma açılamadı: " + configuration);
        }
    }
}
