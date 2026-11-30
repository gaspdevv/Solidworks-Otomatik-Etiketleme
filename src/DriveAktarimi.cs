using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Environment = System.Environment;

namespace Pronom.Copilot.Odoo
{
    internal sealed class DrivePaketUyusmazligi : IOException
    {
        internal DrivePaketUyusmazligi(string message) : base(message) { }
    }
    internal static class DriveAktarimi
    {
        const string ManifestName = "yayin.json";
        const string TreeName = "Montaj Agaci.txt";
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        static readonly (string Kind, string Name)[] SupplementalFormats = {
            ("dxf", "DXF"), ("parasolid", "Parasolid")
        };

        internal static string Root()
        {
            string path = Environment.GetEnvironmentVariable("COPILOT_DRIVE_ROOT");
            if (!Directory.Exists(path))
                throw new IOException("COPILOT_DRIVE_ROOT ile erişilebilir yayın klasörünü tanımlayın.");
            return Path.GetFullPath(path);
        }

        internal static string HashFile(string path)
        {
            using (var stream = OpenSavedFile(path))
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        internal static FileStream OpenSavedFile(string path) =>
            new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        internal static string CopyWithHash(string source, string destination)
        {
            using (var input = OpenSavedFile(source))
            using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1024 * 1024))
            using (var sha = SHA256.Create())
            {
                var buffer = new byte[1024 * 1024];
                int count;
                while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
                {
                    output.Write(buffer, 0, count);
                    sha.TransformBlock(buffer, 0, count, null, 0);
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                return BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
            }
        }

        static string DrawingHash(string path) => File.Exists(path) ? HashFile(path) : null;

        internal static string FindSupplemental(string code, string kind, string name, params string[] folders)
        {
            var matches = folders.SelectMany(folder => Directory.EnumerateFiles(folder))
                .Where(file => YayinKurallari.Tur(file) == kind && YayinKurallari.Eslesir(file, code))
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
            if (matches.Length > 1)
                throw new IOException("Aynı ürün referansına ait birden fazla " + name +
                    " var. Yalnızca yayınlanacak dosyayı bırakın.");
            return matches.SingleOrDefault();
        }

        static string[] Names(string code, bool assembly) => new[] {
            code + (assembly ? ".sldasm" : ".sldprt"), code + ".step",
            code + ".pdf", code + ".jpg", code + (assembly ? ".easm" : ".eprt")
        };

        internal sealed class AssemblyTree
        {
            readonly StringBuilder tree = new StringBuilder();
            readonly Dictionary<string, string> paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            readonly HashSet<string> linkedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            readonly string assemblyDirectory;
            readonly bool allowConfigurationChanges;

            internal AssemblyTree(ModelDoc2 model, bool allowConfigurationChanges = false)
            {
                this.allowConfigurationChanges = allowConfigurationChanges;
                var assembly = (AssemblyDoc)model;
                if (assembly.GetLightWeightComponentCount() > 0 &&
                    assembly.ResolveAllLightWeightComponents(false) != (int)swComponentResolveStatus_e.swResolveOk)
                    throw new IOException("SolidWorks montajın tüm hafif bileşenlerini çözümleyemedi.");
                var configuration = model.ConfigurationManager.ActiveConfiguration;
                var root = configuration.GetRootComponent3(true);
                if (root == null)
                    throw new IOException("Montaj ağacı okunamadı. Montajı SolidWorks’te çözümlenmiş olarak açın.");
                string source = model.GetPathName();
                assemblyDirectory = Path.GetDirectoryName(source);
                string filename = Path.GetFileName(source);
                paths.Add(filename, source);
                tree.AppendLine(filename + " [" + configuration.Name + "]");
                ReadChildren(root, 1);
                if (!allowConfigurationChanges && model.GetSaveFlag())
                    throw new IOException("Montajda kaydedilmemiş değişiklikler var. Kaydedip yeniden deneyin.");
            }

            void ReadChildren(Component2 parent, int level)
            {
                var children = parent.GetChildren() as object[] ?? Array.Empty<object>();
                foreach (var child in children.Cast<Component2>().OrderBy(component => component.Name2, StringComparer.Ordinal))
                {
                    string instance = child.Name2;
                    string name = instance.Substring(instance.LastIndexOf('/') + 1);
                    string path = child.GetPathName();
                    bool suppressed = child.IsSuppressed();
                    tree.Append(' ', level * 2).Append("- ").Append(name)
                        .Append(" | ").Append(Path.GetFileName(path))
                        .Append(" | ").Append(child.ReferencedConfiguration);
                    if (suppressed)
                    {
                        tree.AppendLine(" | Bastırılmış");
                        continue;
                    }
                    if (!(child.GetModelDoc2() is ModelDoc2 componentModel))
                        throw new IOException("Montaj bileşeni yüklenemedi: " + instance);
                    if (!allowConfigurationChanges && componentModel.GetSaveFlag())
                        throw new IOException("Montaj bileşenini kaydedin: " + instance);
                    string resolvedPath = componentModel.GetPathName();
                    string linked = FindLinkedStep(child.GetImportedPath(), resolvedPath, assemblyDirectory);
                    if (linked != null)
                    {
                        AddDependency(linked, instance);
                        linkedFiles.Add(Path.GetFileName(linked));
                        tree.AppendLine(" | Bağlı STEP: " + Path.GetFileName(linked));
                    }
                    else
                    {
                        tree.AppendLine(child.IsVirtual ? " | Montaja gömülü" : "");
                        if (!child.IsVirtual)
                            AddDependency(resolvedPath, instance);
                    }
                    ReadChildren(child, level + 1);
                }
            }

            void AddDependency(string source, string instance)
            {
                if (!File.Exists(source))
                    throw new IOException("Montaj bileşeninin dosyası bulunamadı: " + instance);
                string filename = Path.GetFileName(source);
                if (paths.TryGetValue(filename, out var existing) &&
                    !string.Equals(existing, source, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Montajda farklı konumlarda aynı adlı dosyalar var: " + filename);
                paths[filename] = source;
            }

            internal string Fingerprint(Dictionary<string, string> savedHashes = null)
            {
                using (var sha = SHA256.Create())
                {
                    var input = new StringBuilder(tree.ToString());
                    foreach (var file in paths.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase)) {
                        if (savedHashes == null || !savedHashes.TryGetValue(file.Value, out var hash)) {
                            hash = HashFile(file.Value);
                            if (savedHashes != null) savedHashes[file.Value] = hash;
                        }
                        input.AppendLine(file.Key + ": " + hash);
                    }
                    return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(input.ToString())));
                }
            }

            internal void AddToPackage(string folder, IReadOnlyDictionary<string, string> destinations)
            {
                foreach (var file in paths)
                {
                    if (linkedFiles.Contains(file.Key))
                        IncludeLinkedStep(folder, file.Value);
                    else
                        RequirePackedFile(folder, file.Value, destinations);
                }
                File.WriteAllText(Path.Combine(folder, TreeName), tree.ToString(), new UTF8Encoding(true));
            }

        }

        static bool IsStep(string path) => YayinKurallari.Tur(path ?? "") == "step";

        internal static string FindLinkedStep(string importedPath, string modelPath, string assemblyDirectory)
        {
            if (IsStep(importedPath))
            {
                if (!File.Exists(importedPath))
                    throw new IOException("Montaja bağlı STEP dosyası bulunamadı: " + Path.GetFileName(importedPath));
                return Path.GetFullPath(importedPath);
            }
            if (IsStep(modelPath))
                return modelPath;
            string extension = Path.GetExtension(modelPath);
            if (!string.Equals(extension, ".sldasm", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(extension, ".sldprt", StringComparison.OrdinalIgnoreCase))
                return null;
            string stem = Path.GetFileNameWithoutExtension(modelPath);
            if (!IsStep(stem))
                return null;
            // Older SolidWorks versions can expose the linked document as model.STEP.SLDASM.
            var local = Path.Combine(Path.GetDirectoryName(modelPath), stem);
            if (File.Exists(local))
                return Path.GetFullPath(local);
            var alongsideAssembly = Path.Combine(assemblyDirectory, stem);
            return File.Exists(alongsideAssembly) ? Path.GetFullPath(alongsideAssembly) : null;
        }

        internal static void IncludeLinkedStep(string folder, string source)
        {
            string target = Path.Combine(folder, Path.GetFileName(source));
            if (!File.Exists(target))
            {
                using (var stream = OpenSavedFile(source))
                using (var copy = new FileStream(target, FileMode.CreateNew))
                    stream.CopyTo(copy);
            }
            if (HashFile(target) != HashFile(source))
                throw new IOException("Montaj paketindeki STEP dosyası kaynakla eşleşmiyor: " + Path.GetFileName(source));
        }

        internal static string RequirePackedFile(string folder, string source, IReadOnlyDictionary<string, string> destinations)
        {
            var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string target = Path.Combine(root, Path.GetFileName(source));
            if (destinations.TryGetValue(source, out var mapped) && !string.IsNullOrWhiteSpace(mapped))
            {
                string full = Path.GetFullPath(Path.Combine(root, mapped));
                if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(full))
                    target = full;
            }
            var packed = new FileInfo(target);
            if (!packed.Exists || packed.Length == 0)
                throw new IOException("Montaj paketine alınamayan bileşen: " + Path.GetFileName(source));
            return packed.FullName;
        }

        static Dictionary<string, string> PackDestinations(PackAndGo pack)
        {
            var destinations = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (pack.GetDocumentNames(out object original) && pack.GetDocumentSaveToNames(out object targets, out _) &&
                original is Array names && targets is Array paths && names.Length == paths.Length)
            {
                foreach (var pair in names.Cast<string>().Zip(paths.Cast<string>(), (name, path) => (name, path)))
                    if (!string.IsNullOrEmpty(pair.name))
                        destinations[pair.name] = pair.path;
            }
            return destinations;
        }

        internal static DirectoryInfo LatestGeneration(DirectoryInfo folder) => folder.Exists
            ? File.Exists(Path.Combine(folder.FullName, ManifestName)) ? folder : folder.EnumerateDirectories()
                .Where(item => System.Text.RegularExpressions.Regex.IsMatch(item.Name, @"\A[0-9]{21}-[a-f0-9]{32}\z") &&
                    File.Exists(Path.Combine(item.FullName, ManifestName)))
                .OrderByDescending(item => item.Name, StringComparer.Ordinal).FirstOrDefault()
            : null;

        // A stable product directory is shared by single-model and tree export.
        // Finish CAD exports locally first; keep a local rollback copy until the manifest commits.
        internal static string Commit(string root, string code, string stage, Dictionary<string, object> manifest)
        {
            string parent = Path.Combine(root, YayinKurallari.Kod(code));
            Directory.CreateDirectory(parent);
            using (var gate = new FileStream(Path.Combine(parent, ".pronom-transfer.lock"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                string destination = LatestGeneration(new DirectoryInfo(parent))?.FullName ?? parent;
                string manifestPath = Path.Combine(destination, ManifestName);
                var previous = File.Exists(manifestPath)
                    ? Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(manifestPath)) : null;
                var oldFiles = previous == null ? new string[0]
                    : ((Dictionary<string, object>)previous["files"]).Keys.ToArray();
                if (oldFiles.Any(name => name != Path.GetFileName(name)))
                    throw new IOException("Drive manifest contains an invalid filename.");
                var staged = Directory.GetFiles(stage);
                var hashes = staged.ToDictionary(Path.GetFileName, path => (object)HashFile(path));
                string backup = Path.Combine(Path.GetTempPath(), "pronom-rollback-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(backup);
                var touched = oldFiles.Concat(hashes.Keys).Append(ManifestName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                string token = ".pronom-" + Guid.NewGuid().ToString("N") + ".tmp";
                bool changesStarted = false;
                bool keepBackup = false;
                var attemptedChanges = new List<string>();
                try {
                    foreach (string name in touched)
                        if (File.Exists(Path.Combine(destination, name)))
                            File.Copy(Path.Combine(destination, name), Path.Combine(backup, name));
                    changesStarted = true;
                    foreach (var source in staged) {
                        string name = Path.GetFileName(source);
                        string temporary = Path.Combine(destination, name + token);
                        if (!Equals(hashes[name], CopyWithHash(source, temporary)))
                            throw new IOException("File changed while copying: " + name);
                        string target = Path.Combine(destination, name);
                        attemptedChanges.Add(name);
                        if (File.Exists(target)) File.Replace(temporary, target, target + token + ".bak");
                        else File.Move(temporary, target);
                    }
                    // Only files belonging to the previous manifest may be removed.
                    foreach (string name in oldFiles.Except(hashes.Keys, StringComparer.OrdinalIgnoreCase)) {
                        attemptedChanges.Add(name);
                        File.Delete(Path.Combine(destination, name));
                    }
                    manifest["files"] = hashes;
                    string tempManifest = manifestPath + token;
                    File.WriteAllText(tempManifest, Json.Serialize(manifest), new UTF8Encoding(false));
                    attemptedChanges.Add(ManifestName);
                    if (File.Exists(manifestPath)) File.Replace(tempManifest, manifestPath, manifestPath + token + ".bak");
                    else File.Move(tempManifest, manifestPath);
                    return destination;
                }
                catch (Exception transferError) {
                    var rollbackErrors = new List<Exception>();
                    if (changesStarted) foreach (string name in attemptedChanges.AsEnumerable().Reverse().Distinct(StringComparer.OrdinalIgnoreCase)) {
                        try {
                            string saved = Path.Combine(backup, name), target = Path.Combine(destination, name);
                            if (File.Exists(saved)) {
                                // A rejected replacement may leave its old file untouched.
                                // Do not rewrite an identical read-only/locked original.
                                if (File.Exists(target) && HashFile(saved) == HashFile(target)) continue;
                                File.Copy(saved, target, true);
                            }
                            else File.Delete(target);
                        }
                        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) {
                            rollbackErrors.Add(error);
                        }
                    }
                    if (rollbackErrors.Count != 0) {
                        keepBackup = true;
                        throw new IOException("Aktarım tamamlanamadı. Geri alınamayan dosyaların yedeği korundu: " + backup,
                            new AggregateException(new[] { transferError }.Concat(rollbackErrors)));
                    }
                    throw;
                }
                finally {
                    foreach (string name in touched) {
                        foreach (string suffix in new[] { token, token + ".bak" }) {
                            try { File.Delete(Path.Combine(destination, name + suffix)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                        }
                    }
                    if (!keepBackup) try {
                        foreach (string saved in Directory.GetFiles(backup))
                            File.SetAttributes(saved, File.GetAttributes(saved) & ~FileAttributes.ReadOnly);
                        Directory.Delete(backup, true);
                    } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }
        }

        static string StepProfile(ISldWorks app, ModelDoc2 model, bool faceEdgePropertiesEnabled)
        {
            const int option = (int)swUserPreferenceOption_e.swDetailingNoOptionSpecified;
            if (model.Extension.GetUserPreferenceToggle((int)swUserPreferenceToggle_e.swStepExportConfigurationData, option))
                return null;
            return Json.Serialize(new object[] {
                app.RevisionNumber(),
                app.GetUserPreferenceIntegerValue((int)swUserPreferenceIntegerValue_e.swStepAP),
                app.GetUserPreferenceIntegerValue((int)swUserPreferenceIntegerValue_e.swStepExportPreference),
                faceEdgePropertiesEnabled,
                app.GetUserPreferenceToggle((int)swUserPreferenceToggle_e.swStepExportSplitPeriodic),
                app.GetUserPreferenceToggle((int)swUserPreferenceToggle_e.swStepExport3DCurveFeatures),
                model.Extension.GetUserPreferenceString((int)swUserPreferenceStringValue_e.swFileSaveAsCoordinateSystem, option)
            });
        }

        internal static string ExportAssemblyStep(ISldWorks app, ModelDoc2 model, string folder, string destination,
            string sourceHash, string configuration, string assemblyFingerprint, Action<string> progress)
        {
            const int faceEdgeProperties = (int)swUserPreferenceToggle_e.swStepExportFaceEdgeProps;
            bool originalSetting = app.GetUserPreferenceToggle(faceEdgeProperties);
            bool restoreSetting = originalSetting;
            try
            {
                // Exporting face and edge attributes slows STEP translation. Leave geometry options as configured.
                bool effectiveSetting = originalSetting;
                if (originalSetting)
                {
                    app.SetUserPreferenceToggle(faceEdgeProperties, false);
                    effectiveSetting = app.GetUserPreferenceToggle(faceEdgeProperties);
                    restoreSetting = !effectiveSetting;
                }
                string profile = StepProfile(app, model, effectiveSetting);
                progress("Önceki STEP kontrol ediliyor…");
                if (!ReuseStep(folder, destination, sourceHash, configuration, assemblyFingerprint, profile))
                {
                    progress("SolidWorks STEP oluşturuyor…");
                    SaveAs(model, destination, null);
                }
                return profile;
            }
            finally
            {
                if (restoreSetting)
                {
                    app.SetUserPreferenceToggle(faceEdgeProperties, true);
                    if (!app.GetUserPreferenceToggle(faceEdgeProperties))
                        throw new IOException("SolidWorks yüz ve kenar özelliklerinin dışa aktarma ayarını geri yükleyemedi.");
                }
            }
        }

        internal static bool ReuseStep(string folder, string destination, string sourceHash,
            string configuration, string assemblyFingerprint, string profile)
        {
            if (profile == null)
                return false;
            try
            {
                var previous = LatestGeneration(new DirectoryInfo(folder));
                if (previous == null)
                    return false;
                var manifest = Json.Deserialize<Dictionary<string, object>>(
                    File.ReadAllText(Path.Combine(previous.FullName, ManifestName)));
                if (!manifest.TryGetValue("step_profile", out var previousProfile) || !Equals(previousProfile, profile) ||
                    !Equals(manifest["source"], sourceHash) || !Equals(manifest["configuration"], configuration) ||
                    !Equals(manifest["assembly_tree"], assemblyFingerprint))
                    return false;
                var hashes = (Dictionary<string, object>)manifest["files"];
                string filename = Path.GetFileName(destination);
                if (!hashes.TryGetValue(filename, out var hash))
                    return false;
                if (Equals(hash, CopyWithHash(Path.Combine(previous.FullName, filename), destination)))
                    return true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (KeyNotFoundException) { }
            if (File.Exists(destination))
                File.Delete(destination);
            return false;
        }

        internal static string Export(ISldWorks app, ModelDoc2 model, Action<string> progress)
        {

            {
            string source = model.GetPathName();
            bool assembly = model.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY;
            if ((!assembly && model.GetType() != (int)swDocumentTypes_e.swDocPART) || !File.Exists(source) || model.GetSaveFlag())
                throw new InvalidOperationException("Önce açık parçayı veya montajı kaydedin.");
            string code = YayinKurallari.DosyaKodu(source);
            string root = Root();
            string drawingPath = Path.ChangeExtension(source, ".slddrw");
            if (!(app.ActiveDoc is ModelDoc2 active) ||
                app.IsSame(active, model) != (int)swObjectEquality.swObjectSame)
                throw new InvalidOperationException("Drive’a aktarmak için SolidWorks’te ilgili modeli etkinleştirin.");
            var configuration = model.ConfigurationManager.ActiveConfiguration.Name;
            var assemblyTree = assembly ? new AssemblyTree(model) : null;
            var assemblyFingerprint = assemblyTree?.Fingerprint();
            var sourceHash = HashFile(source);
            var drawingHash = DrawingHash(drawingPath);
            string stepProfile = null;
            string stage = Path.Combine(Path.GetTempPath(), "pronom-" + Guid.NewGuid().ToString("N"));
            var names = Names(code, assembly);
            Task archiveTask = null;
            Directory.CreateDirectory(stage);
            try
            {
                model.ClearSelection2(true);
                if (assembly)
                {
                    progress("Montaj paketleniyor…");
                    string components = Path.Combine(stage, "Montaj");
                    Directory.CreateDirectory(components);
                    var pack = model.Extension.GetPackAndGo();
                    pack.IncludeDrawings = false;
                    pack.IncludeToolboxComponents = true;
                    pack.IncludeSuppressed = true;
                    pack.FlattenToSingleFolder = true;
                    if (!pack.SetSaveToName(true, components))
                        throw new IOException("Montajın Pack and Go hedefi ayarlanamadı.");
                    var destinations = PackDestinations(pack);
                    var statuses = model.Extension.SavePackAndGo(pack) as int[];
                    if (statuses == null || statuses.Length == 0 || statuses.Any(status => status != 0))
                        throw new IOException("Montaj ve bağlı bileşenleri kopyalanamadı. Eksik bağlantıları kontrol edin.");
                    string packedAssembly = RequirePackedFile(components, source, destinations);
                    if (!string.Equals(packedAssembly, Path.Combine(components, Path.GetFileName(source)), StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Pack and Go ana montajı arşiv kökünde beklenen adla oluşturamadı.");
                    assemblyTree.AddToPackage(components, destinations);
                    string archivePath = Path.Combine(stage, code + ".zip");
                    // Compress the immutable Pack and Go output while SolidWorks exports the other formats.
                    archiveTask = Task.Run(() => ZipFile.CreateFromDirectory(components, archivePath));
                }
                else
                {
                    string copy = Path.Combine(stage, names[0]);
                    using (var input = OpenSavedFile(source))
                    using (var output = new FileStream(copy, FileMode.CreateNew))
                        input.CopyTo(output);
                    if (HashFile(copy) != sourceHash)
                        throw new IOException("Parça kopyalanırken değişti. Kaydedip yeniden deneyin.");
                }
                stepProfile = ExportProductFormats(app, model, root, stage, code, sourceHash, configuration,
                    assemblyFingerprint, drawingHash == null ? null : drawingPath, progress,
                    (label, kind, output, write) => write(), () => { });
                if (model.GetSaveFlag() || HashFile(source) != sourceHash || DrawingHash(drawingPath) != drawingHash ||
                    assemblyTree?.Fingerprint() != assemblyFingerprint)
                    throw new IOException("Dışa aktarma sırasında model değişti. Kaydedip yeniden deneyin.");
                archiveTask?.GetAwaiter().GetResult();
                var staged = Directory.GetFiles(stage);
                YayinKurallari.BoyutlariDogrula(staged);
                progress("Drive’a yazılıyor…");
                return Commit(root, code, stage, new Dictionary<string, object> {
                    ["source"] = sourceHash, ["drawing"] = drawingHash, ["configuration"] = configuration,
                    ["assembly_tree"] = assemblyFingerprint, ["step_profile"] = stepProfile,
                    ["image_profile"] = UrunGorseli.Profile
                });
            }
            finally
            {
                // On CAD failure, let the local ZIP writer finish before removing its inputs.
                try { archiveTask?.GetAwaiter().GetResult(); }
                catch (Exception) { }
                try { Directory.Delete(stage, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            }
        }

        // Both menu commands use the same format writers. Only native-file handling differs.
        internal static string ExportProductFormats(ISldWorks app, ModelDoc2 model, string root, string stage,
            string code, string sourceHash, string configuration, string fingerprint, string drawing,
            Action<string> progress, Action<string, string, string, Action> save, Action checkpoint,
            string drawingConfiguration = null)
        {
            bool assembly = model.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY;
            var names = Names(code, assembly);
            string profile = null;
            checkpoint();
            progress("STEP hazırlanıyor…");
            save("STEP", "step", Path.Combine(stage, names[1]), () => {
                if (assembly) profile = ExportAssemblyStep(app, model, Path.Combine(root, code),
                    Path.Combine(stage, names[1]), sourceHash, configuration, fingerprint, progress);
                else SaveAs(model, Path.Combine(stage, names[1]), null);
            });
            checkpoint();
            progress("eDrawings hazırlanıyor…");
            save("eDrawings", "edrawings", Path.Combine(stage, names[4]),
                () => SaveAs(model, Path.Combine(stage, names[4]), null));
            checkpoint();
            progress("Ürün görseli hazırlanıyor…");
            save("JPG", "jpg", Path.Combine(stage, names[3]), () => {
                string image = UrunGorseli.Prepare(app, model, model.GetPathName(), configuration,
                    code, fingerprint ?? "", renderFirst: true);
                File.Copy(image, Path.Combine(stage, names[3]), true);
            });
            checkpoint();
            progress("PDF hazırlanıyor…");
            save("PDF", "pdf", Path.Combine(stage, names[2]),
                () => ExportDrawing(app, model, drawing, Path.Combine(stage, names[2]), drawingConfiguration));
            foreach (var format in SupplementalFormats) {
                checkpoint();
                // Use a matching local export, exactly as the single-document command does.
                string file;
                try { file = FindSupplemental(code, format.Kind, format.Name, Path.GetDirectoryName(model.GetPathName())); }
                catch (IOException error) {
                    save(format.Name, format.Kind, Path.Combine(stage, code + ".missing"), () => { throw error; });
                    continue;
                }
                if (file != null) save(format.Name, format.Kind, Path.Combine(stage, Path.GetFileName(file)),
                    () => File.Copy(file, Path.Combine(stage, Path.GetFileName(file))));
            }
            return profile;
        }

        internal static void ExportDrawing(ISldWorks app, ModelDoc2 model, string path, string output, string configuration = null)
        {
            bool generated = path == null;
            var drawing = generated ? null : app.GetOpenDocumentByName(path) as ModelDoc2;
            bool opened = drawing == null;
            int errors = 0, warnings = 0;
            if (generated)
            {
                string template = SolidWorksTemplates.FindDrawing(app);
                if (string.IsNullOrWhiteSpace(template) || !File.Exists(template))
                    throw new IOException("Otomatik PDF için SolidWorks varsayılan teknik resim şablonunu ayarlayın.");
                drawing = app.NewDocument(template, (int)swDwgPaperSizes_e.swDwgPaperA4size, 0, 0) as ModelDoc2;
            }
            else if (opened)
                drawing = app.OpenDoc6(path, (int)swDocumentTypes_e.swDocDRAWING,
                    (int)(swOpenDocOptions_e.swOpenDocOptions_Silent | swOpenDocOptions_e.swOpenDocOptions_ReadOnly),
                    "", ref errors, ref warnings);
            if (drawing == null)
                throw new IOException("SolidWorks teknik resim dosyasını açamadı. Hata: " + errors);
            try
            {
                var drawingDoc = (DrawingDoc)drawing;
                int activationError = 0;
                if (!(app.ActivateDoc3(drawing.GetTitle(), false,
                    (int)swRebuildOnActivation_e.swDontRebuildActiveDoc, ref activationError) is ModelDoc2))
                    throw new IOException("Teknik resim etkinleştirilemedi. Hata: " + activationError);
                if (generated && !drawingDoc.Create1stAngleViews2(model.GetPathName()))
                    throw new IOException("SolidWorks, modelden otomatik teknik resim görünümlerini oluşturamadı.");
                if (generated && configuration != null) {
                    var sheets = drawingDoc.GetViews() as object[] ?? Array.Empty<object>();
                    foreach (var view in sheets.OfType<object[]>().SelectMany(views => views)
                        .OfType<SolidWorks.Interop.sldworks.View>().Where(view => view.ReferencedDocument != null))
                        view.ReferencedConfiguration = configuration;
                    drawing.EditRebuild3();
                }
                if (!generated && drawing.GetSaveFlag())
                    throw new IOException("Teknik resimde kaydedilmemiş değişiklikler var. Önce teknik resmi kaydedin.");
                if (generated) drawing.ForceRebuild3(false);
                // A successful SaveAs alone does not prove the PDF contains this model.
                // Check newly created assembly drawings as well as existing drawings.
                var drawingSheets = drawingDoc.GetViews() as object[] ?? Array.Empty<object>();
                bool matches = drawingSheets.OfType<object[]>().SelectMany(views => views)
                        .OfType<SolidWorks.Interop.sldworks.View>().Any(view =>
                            view.ReferencedDocument is ModelDoc2 referenced &&
                            string.Equals(referenced.GetPathName(), model.GetPathName(), StringComparison.OrdinalIgnoreCase) &&
                            (configuration == null || view.ReferencedConfiguration == configuration));
                if (!matches)
                    throw new IOException("Teknik resmin açık parçaya veya montaja bağlı bir görünümü bulunamadı.");
                ExportPdf(app, drawing, drawingDoc, output);
            }
            finally
            {
                if (opened) app.CloseDoc(drawing.GetTitle());
                app.ActivateDoc3(model.GetTitle(), false, (int)swRebuildOnActivation_e.swDontRebuildActiveDoc, ref errors);
            }
        }

        static void ExportPdf(ISldWorks app, ModelDoc2 drawing, DrawingDoc drawingDoc, string output)
        {
            int activationError = 0;
            if (!(app.ActivateDoc3(drawing.GetTitle(), false,
                (int)swRebuildOnActivation_e.swDontRebuildActiveDoc, ref activationError) is ModelDoc2 active) ||
                active.GetType() != (int)swDocumentTypes_e.swDocDRAWING)
                throw new IOException("PDF için teknik resim etkinleştirilemedi. SolidWorks hata kodu: " + activationError);

            var names = drawingDoc.GetSheetNames() as string[];
            if (names == null || names.Length == 0)
                throw new IOException("Teknik resimde PDF’ye aktarılacak sayfa bulunamadı.");
            string originalSheet = (drawingDoc.GetCurrentSheet() as Sheet)?.GetName();
            try
            {
                var sheets = new DispatchWrapper[names.Length];
                for (int index = 0; index < names.Length; index++)
                {
                    if (!drawingDoc.ActivateSheet(names[index]) || !(drawingDoc.GetCurrentSheet() is Sheet sheet))
                        throw new IOException("PDF için teknik resim sayfası açılamadı: " + names[index]);
                    sheets[index] = new DispatchWrapper(sheet);
                }
                var pdf = app.GetExportFileData((int)swExportDataFileType_e.swExportPdfData) as ExportPdfData;
                if (pdf == null || !pdf.SetSheets((int)swExportDataSheetsToExport_e.swExportData_ExportSpecifiedSheets, sheets))
                    throw new IOException("SolidWorks, PDF için " + names.Length + " teknik resim sayfasını seçemedi.");
                pdf.ViewPdfAfterSaving = false;
                SaveAs(drawing, output, pdf);
            }
            finally
            {
                if (!string.IsNullOrEmpty(originalSheet))
                    drawingDoc.ActivateSheet(originalSheet);
            }
        }

        internal static void SaveAs(ModelDoc2 model, string path, object exportData)
        {
            int errors = 0, warnings = 0;
            int options = (int)(swSaveAsOptions_e.swSaveAsOptions_Silent | swSaveAsOptions_e.swSaveAsOptions_Copy);
            if (!model.Extension.SaveAs(path, 0, options, exportData, ref errors, ref warnings) ||
                errors != 0 || !File.Exists(path) || new FileInfo(path).Length == 0)
                throw new IOException(Path.GetExtension(path).ToUpperInvariant() + " dışa aktarılamadı. SolidWorks hata kodu: " + errors);
        }

        internal static Dictionary<string, object> Fetch(string code, string name, string revision, bool assembly,
            string source, string configuration, AssemblyTree tree, string modelImage = null)
            => FetchFromCore(Root(), code, name, revision, assembly, source, configuration, tree?.Fingerprint(), null, modelImage);

        internal static Dictionary<string, object> FetchUsingPublished(string code, string name, string revision, bool assembly,
            string source, string configuration, AssemblyTree tree, Dictionary<string, object> published, string modelImage = null)
            => FetchFromCore(Root(), code, name, revision, assembly, source, configuration, tree?.Fingerprint(), published, modelImage);

        internal static Dictionary<string, object> FetchFrom(string root, string code, string name, string revision, bool assembly,
            string source, string configuration, string treeFingerprint)
            => FetchFromCore(root, code, name, revision, assembly, source, configuration, treeFingerprint, published: null);

        static Dictionary<string, object> FetchFromCore(string root, string code, string name, string revision, bool assembly,
            string source, string configuration, string treeFingerprint, Dictionary<string, object> published,
            string modelImage = null)
        {
            var folder = new DirectoryInfo(Path.Combine(root, YayinKurallari.Kod(code)));
            if (!folder.Exists) throw new IOException("Bu kod için önce Drive’a aktarım yapın.");
            var newest = LatestGeneration(folder);
            if (newest == null) throw new IOException("Drive’da tamamlanmış aktarım bulunamadı.");
            var manifest = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(newest.FullName, ManifestName)));
            VerifySnapshot(manifest, source, configuration);
            var hashes = (Dictionary<string, object>)manifest["files"];
            var candidates = hashes.Keys.Where(file => file == Path.GetFileName(file) && YayinKurallari.Eslesir(file, code)).ToArray();
            if (assembly) {
                if (string.IsNullOrEmpty(treeFingerprint) || !manifest.TryGetValue("assembly_tree", out var fingerprint) ||
                    !Equals(fingerprint, treeFingerprint))
                    throw new IOException("Montaj ağacı veya bileşenleri Drive’daki paketten farklı. Montajı yeniden Drive’a aktarın.");
            }
            var selected = candidates.Select(file => new YayinDosyasi {
                Tur = YayinKurallari.Tur(file), Yol = Path.Combine(newest.FullName, file)
            }).Where(file => file.Tur != null && (modelImage == null || file.Tur != "jpg")).ToList();
            selected = selected.OrderByDescending(file => YayinKurallari.DosyaKodu(file.Yol) == code)
                .ThenBy(file => file.Yol, StringComparer.OrdinalIgnoreCase).ToList();
            if (new[] { "native", "step", "pdf", "edrawings" }.Concat(modelImage == null ? new[] { "jpg" } : Array.Empty<string>())
                .Except(selected.Select(file => file.Tur)).Any())
                throw new IOException("Drive paketinde gerekli dosya türlerinden biri eksik.");
            string nativePath = selected.First(file => file.Tur == "native").Yol;
            if (assembly != string.Equals(Path.GetExtension(nativePath), ".zip", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Drive’daki yerel dosya türü açık modelle eşleşmiyor.");
            if (assembly)
            {
                if (!File.Exists(nativePath))
                    throw new IOException("Montaj ZIP’i Drive’da henüz hazır değil. Eşitleme tamamlanınca tekrar deneyin.");
                using (var archive = ZipFile.OpenRead(nativePath))
                {
                    if (archive.GetEntry(TreeName) == null)
                        throw new IOException("Drive paketinde montaj ağacı yok. Montajı yeniden Drive’a aktarın.");
                }
            }
            var supplementalNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var filenames = new HashSet<string>(selected.Select(file => Path.GetFileName(file.Yol)), StringComparer.OrdinalIgnoreCase);
            AddTechnicalVariants(newest.FullName, code, assembly, selected, filenames, supplementalNames);
            AddTechnicalVariants(folder.FullName, code, assembly, selected, filenames, supplementalNames);
            foreach (var format in SupplementalFormats)
                if (!selected.Any(file => file.Tur == format.Kind))
                    AddTechnicalVariants(root, code, assembly, selected, filenames, supplementalNames, format.Kind);
            if (modelImage != null)
                selected.Add(new YayinDosyasi { Tur = "jpg", Yol = modelImage });
            var package = YayinKurallari.Paket(code, name, revision, selected, verifiedDrive: true,
                publishedFiles: assembly ? published : null);
            var files = (Dictionary<string, object>)package["files"];
            foreach (var data in files.Values.Cast<Dictionary<string, object>>())
            {
                string file = (string)data["filename"];
                if (supplementalNames.Contains(file) || (modelImage != null && file == Path.GetFileName(modelImage)))
                    continue;
                if (!hashes.TryGetValue(file, out var hash) || !Equals(hash, data["sha256"]))
                    throw new IOException("Drive eşitlemesi tamamlanmamış veya dosya değişmiş: " + file);
            }
            return package;
        }

        internal static void AddTechnicalVariants(string folder, string code, bool assembly,
            List<YayinDosyasi> selected, HashSet<string> filenames, HashSet<string> supplementalNames,
            string onlyKind = null, IEnumerable<string> folderFiles = null)
        {
            var candidates = (folderFiles ?? Directory.EnumerateFiles(folder))
                .Where(path => YayinKurallari.Eslesir(path, code))
                .OrderByDescending(path => YayinKurallari.DosyaKodu(path) == code)
                .ThenBy(path => path, StringComparer.OrdinalIgnoreCase);
            foreach (string path in candidates)
            {
                string kind = YayinKurallari.Tur(path);
                string extension = Path.GetExtension(path).ToLowerInvariant();
                if (kind == null || kind == "jpg" || (onlyKind != null && kind != onlyKind))
                    continue;
                if ((kind == "native" && (assembly ? extension != ".sldasm" && extension != ".zip" : extension != ".sldprt")) ||
                    (kind == "edrawings" && extension != (assembly ? ".easm" : ".eprt")))
                    continue;
                string filename = Path.GetFileName(path);
                if (!filenames.Add(filename))
                    continue;
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Ek dosya Drive’da henüz hazır değil: " + filename);
                selected.Add(new YayinDosyasi { Tur = kind, Yol = path });
                supplementalNames.Add(filename);
            }
        }

        internal static void VerifySnapshot(Dictionary<string, object> manifest, string source, string configuration)
        {
            var differences = new List<string>();
            if (!manifest.TryGetValue("source", out var savedSource) || !Equals(savedSource, HashFile(source)))
                differences.Add("Model dosyasının kaydı son Drive aktarımından farklı.");
            if (!manifest.TryGetValue("drawing", out var savedDrawing) ||
                !Equals(savedDrawing, DrawingHash(Path.ChangeExtension(source, ".slddrw")) ))
                differences.Add("Teknik resim son Drive aktarımından sonra değişmiş, eklenmiş veya kaldırılmış.");
            if (!manifest.TryGetValue("configuration", out var savedConfiguration) || !Equals(savedConfiguration, configuration))
                differences.Add("Drive yapılandırması: " + (savedConfiguration ?? "belirsiz") + "; açık yapılandırma: " + configuration + ".");
            if (differences.Count != 0)
                throw new DrivePaketUyusmazligi(string.Join(" ", differences) +
                    " Parçayı kaydedin, Co-Pilot menüsündeki Drive’a aktar işlemini yeniden çalıştırın ve yayın ekranını tekrar açın.");
        }
    }
}
