using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace Pronom.Copilot.Odoo
{
    internal sealed class MontajYayini
    {
        internal sealed class Urun
        {
            internal string Code, Name, Source, Configuration;
            internal bool Assembly;
            internal ModelDoc2 Document;
            internal readonly Dictionary<string, int> Children = new Dictionary<string, int>();

            internal object Payload => new Dictionary<string, object> {
                ["code"] = Code, ["name"] = Name, ["assembly"] = Assembly, ["children"] = Children
            };
        }

        internal readonly Dictionary<string, Urun> Products = new Dictionary<string, Urun>();
        internal readonly List<string> Notices = new List<string>();
        readonly Dictionary<string, List<string>> matches = new Dictionary<string, List<string>>();
        readonly Dictionary<string, Dictionary<string, string>> generated = new Dictionary<string, Dictionary<string, string>>();
        static readonly string[] RequiredKinds = { "native", "step", "pdf", "edrawings" };
        static readonly string[] FileKinds = RequiredKinds.Concat(new[] { "dxf", "parasolid", "stl" }).ToArray();
        string generatedRoot;

        sealed class DriveCatalog
        {
            static readonly object Gate = new object();
            static DriveCatalog current;
            readonly string root;
            readonly FileSystemWatcher watcher;
            readonly Dictionary<string, List<string>> files = new Dictionary<string, List<string>>();
            readonly DateTime indexedAt;
            int changes;
            int unavailable;
            internal int Unreadable { get; private set; }

            DriveCatalog(string root, CancellationToken cancellation)
            {
                this.root = root;
                try {
                    watcher = new FileSystemWatcher(root) {
                        IncludeSubdirectories = true,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                        InternalBufferSize = 32 * 1024
                    };
                    watcher.Created += (_, args) => Interlocked.Increment(ref changes);
                    watcher.Deleted += (_, args) => Interlocked.Increment(ref changes);
                    watcher.Renamed += (_, args) => Interlocked.Increment(ref changes);
                    watcher.Error += (_, args) => Interlocked.Exchange(ref unavailable, 1);
                    watcher.EnableRaisingEvents = true;
                }
                catch (IOException) { unavailable = 1; }
                catch (UnauthorizedAccessException) { unavailable = 1; }
                catch (PlatformNotSupportedException) { unavailable = 1; }
                catch (ArgumentException) { unavailable = 1; }
                catch (Win32Exception) { unavailable = 1; }

                try { Scan(cancellation); }
                catch {
                    watcher?.Dispose();
                    throw;
                }
                indexedAt = DateTime.UtcNow;
            }

            void Scan(CancellationToken cancellation)
            {
                cancellation.ThrowIfCancellationRequested();
                int unreadable = 0;
                var branches = new List<DirectoryInfo>();
                ScanDirectory(new DirectoryInfo(root), Register, branches, ref unreadable);
                var results = new List<(List<(string Code, string Path)> Files, int Unreadable)>();
                Parallel.ForEach(branches, new ParallelOptions {
                    MaxDegreeOfParallelism = 4, CancellationToken = cancellation
                }, branch => {
                    var paths = new List<(string Code, string Path)>();
                    int failures = 0;
                    var queue = new Stack<(DirectoryInfo Directory, int Depth)>();
                    queue.Push((branch, 1));
                    while (queue.Count > 0) {
                        cancellation.ThrowIfCancellationRequested();
                        var folder = queue.Pop();
                        var children = new List<DirectoryInfo>();
                        ScanDirectory(folder.Directory, (code, path) => paths.Add((code, path)), children, ref failures);
                        if (folder.Depth >= 40) {
                            failures += children.Count;
                            continue;
                        }
                        foreach (var child in children)
                            queue.Push((child, folder.Depth + 1));
                    }
                    lock (results)
                        results.Add((paths, failures));
                });
                foreach (var branch in results) {
                    unreadable += branch.Unreadable;
                    foreach (var item in branch.Files)
                        Register(item.Code, item.Path);
                }
                Unreadable = unreadable;
            }

            void Register(string code, string path)
            {
                foreach (var key in References(code)) {
                    if (!files.TryGetValue(key, out var paths))
                        files.Add(key, paths = new List<string>());
                    paths.Add(path);
                }
            }

            internal IEnumerable<string> Find(string code) => files.TryGetValue(code, out var paths)
                ? paths.OrderBy(path => path, StringComparer.OrdinalIgnoreCase) : Enumerable.Empty<string>();

            internal static DriveCatalog Load(string root) => LoadForPublication(root, CancellationToken.None);

            internal static DriveCatalog LoadForPublication(string root, CancellationToken cancellation)
            {
                lock (Gate) {
                    cancellation.ThrowIfCancellationRequested();
                    if (current != null && string.Equals(current.root, root, StringComparison.OrdinalIgnoreCase) &&
                        Volatile.Read(ref current.unavailable) == 0 && Volatile.Read(ref current.changes) == 0 &&
                        current.Unreadable == 0 && DateTime.UtcNow - current.indexedAt < TimeSpan.FromSeconds(60))
                        return current;
                    var next = new DriveCatalog(root, cancellation);
                    current?.watcher?.Dispose();
                    current = next;
                    return current;
                }
            }
        }

        static IEnumerable<string> References(string code)
        {
            yield return code;
            for (int position = code.IndexOf('_'); position >= 0; position = code.IndexOf('_', position + 1))
                if (position != 0 && position + 1 < code.Length)
                    yield return code.Substring(0, position);
        }

        static void ScanDirectory(DirectoryInfo directory, Action<string, string> onFile,
            List<DirectoryInfo> children, ref int unreadable)
        {
            try {
                foreach (var entry in directory.EnumerateFileSystemInfos()) {
                    if (entry is DirectoryInfo subdirectory) {
                        if (children != null && (entry.Attributes & FileAttributes.ReparsePoint) == 0)
                            children.Add(subdirectory);
                        continue;
                    }
                    string kind = YayinKurallari.Tur(entry.Name);
                    if (kind == null || kind == "jpg")
                        continue;
                    string code;
                    try { code = YayinKurallari.DosyaKodu(entry.Name); }
                    catch (InvalidOperationException) { continue; }
                    onFile(code, entry.FullName);
                }
            }
            catch (UnauthorizedAccessException) { unreadable++; }
            catch (IOException) { unreadable++; }
        }

        internal static MontajYayini Capture(ModelDoc2 model, string name)
        {
            var assembly = (AssemblyDoc)model;
            if (assembly.GetLightWeightComponentCount() > 0 &&
                assembly.ResolveAllLightWeightComponents(false) != (int)swComponentResolveStatus_e.swResolveOk)
                throw new IOException("Montajdaki hafif bileşenler çözümlenemedi.");
            var publication = new MontajYayini();
            foreach (int step in publication.ReadComponents(model, name, loadComponents: true)) { }
            return publication;
        }

        internal static async Task<MontajYayini> CaptureForPublicationAsync(ModelDoc2 model, string name,
            Action<int> progress, CancellationToken cancellation)
        {
            // SolidWorks calls must stay in the original UI apartment.
            await Task.Delay(1, cancellation);
            if (model.IsOpenedViewOnly())
                throw new IOException("Montajı görüntüleme modu yerine normal veya hafif modda açın.");
            var publication = new MontajYayini();
            var interval = Stopwatch.StartNew();
            foreach (int step in publication.ReadComponents(model, name, loadComponents: false)) {
                if (interval.ElapsedMilliseconds < 24)
                    continue;
                progress(publication.Products.Count);
                await Task.Delay(1, cancellation);
                interval.Restart();
            }
            cancellation.ThrowIfCancellationRequested();
            if (model.GetSaveFlag())
                throw new IOException("Montaj okuma sırasında değişti. Kaydedip yayın ekranını yeniden açın.");
            return publication;
        }

        IEnumerable<int> ReadComponents(ModelDoc2 model, string name, bool loadComponents)
        {
            var configuration = model.ConfigurationManager.ActiveConfiguration;
            var root = configuration.GetRootComponent3(loadComponents);
            if (root == null)
                throw new IOException("Montaj bileşenleri okunamadı.");
            return Visit(root, model, model.GetPathName(), configuration.Name, name, null, 0, loadComponents);
        }

        IEnumerable<int> Visit(Component2 component, ModelDoc2 model, string source, string configuration,
            string name, Urun parent, int depth, bool loadComponents)
        {
            if (depth >= 100)
                throw new IOException("Montaj çok derin veya kaydedilmemiş bileşen içeriyor: " + name);
            string code = YayinKurallari.DosyaKodu(source);
            if (parent != null) {
                parent.Children.TryGetValue(code, out int quantity);
                parent.Children[code] = quantity + 1;
            }
            if (Products.TryGetValue(code, out var existing)) {
                if (!string.Equals(existing.Source, source, StringComparison.OrdinalIgnoreCase) ||
                    existing.Configuration != configuration)
                    throw new IOException("Aynı referans için farklı kaynak veya yapılandırma kullanılıyor: " + code);
                if (existing.Document == null && model != null) {
                    if (model.GetSaveFlag())
                        throw new IOException("Kaydedilmemiş bileşen var: " + name);
                    existing.Document = model;
                }
                yield return depth;
                yield break;
            }
            if (model != null && model.GetSaveFlag())
                throw new IOException("Kaydedilmemiş bileşen var: " + name);
            string extension = Path.GetExtension(source);
            if (model == null && !extension.Equals(".sldasm", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".sldprt", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Hafif bileşenin kaydedilmiş SolidWorks dosyası belirlenemedi: " + name);
            bool assembly = model != null
                ? model.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY
                : extension.Equals(".sldasm", StringComparison.OrdinalIgnoreCase);
            var product = new Urun { Code = code, Name = name, Source = source, Configuration = configuration,
                Assembly = assembly, Document = model };
            Products.Add(code, product);
            yield return depth;
            if (assembly) {
                if (!loadComponents && component.GetHiddenUnloadedChildrenCount() > 0)
                    throw new IOException("Montajda yüklenmemiş gizli bileşenler var: " + code +
                        ". Montajı bu bileşenler yüklenmiş olarak açıp yeniden deneyin.");
                var children = component.GetChildren() as object[];
                if (children == null && model == null)
                    throw new IOException("Hafif alt montajın bileşenleri okunamadı: " + code +
                        ". Yalnızca bu alt montajı çözümleyip yeniden deneyin.");
                foreach (var child in (children ?? Array.Empty<object>()).Cast<Component2>()) {
                    if (child.GetSuppression() == (int)swComponentSuppressionState_e.swComponentSuppressed) {
                        yield return depth;
                        continue;
                    }
                    var document = child.GetModelDoc2() as ModelDoc2;
                    if (loadComponents && document == null)
                        throw new IOException("Montaj bileşeni çözümlenemedi: " + child.Name2);
                    string path = document?.GetPathName();
                    if (string.IsNullOrWhiteSpace(path))
                        path = child.GetPathName();
                    if (string.IsNullOrWhiteSpace(path))
                        throw new IOException("Bileşen için kararlı bir dosya adı bulunamadı: " + child.Name2);
                    foreach (int step in Visit(child, document, path, child.ReferencedConfiguration,
                        Path.GetFileNameWithoutExtension(path), product, depth + 1, loadComponents))
                        yield return step;
                }
            }
        }

        internal void IndexDrive(string root) => IndexDriveCore(root, false, CancellationToken.None);

        void IndexDriveCore(string root, bool preferPrepared, CancellationToken cancellation)
        {
            if (!Directory.Exists(root)) {
                Notices.Add("00. Projeler klasörüne erişilemedi. Teknik dosyalar Drive’dan alınamadı.");
                return;
            }
            root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
            string prefix = root + Path.DirectorySeparatorChar;
            int unreadable = 0;
            var localFolders = Products.Values.Select(product => Path.GetDirectoryName(product.Source))
                .Where(path => path != null && (path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
                    path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var folder in localFolders) {
                cancellation.ThrowIfCancellationRequested();
                ScanDirectory(new DirectoryInfo(folder), (code, path) => {
                    foreach (var key in References(code)) AddMatch(key, path);
                }, null, ref unreadable);
            }
            if (unreadable == 0 && Products.Values.All(product => LocalFilesComplete(product, preferPrepared)))
                return;

            var catalog = DriveCatalog.LoadForPublication(root, cancellation);
            foreach (string code in Products.Keys)
                foreach (string path in catalog.Find(code))
                    AddMatch(code, path);
            if (catalog.Unreadable != 0)
                Notices.Add($"{catalog.Unreadable} Drive klasörü taranamadı. Eksik dosyaları kontrol edin.");
        }

        bool LocalFilesComplete(Urun product, bool preferPrepared)
        {
            var kinds = preferPrepared ? RequiredKinds : FileKinds;
            return kinds.All(kind =>
                (preferPrepared && generated.TryGetValue(product.Code, out var ready) && ready.ContainsKey(kind)) ||
                (matches.TryGetValue(product.Code, out var paths) && paths.Any(path =>
                    YayinKurallari.Tur(path) == kind && CorrectDocument(product, kind, path) &&
                    string.Equals(Path.GetDirectoryName(path), Path.GetDirectoryName(product.Source),
                        StringComparison.OrdinalIgnoreCase))));
        }

        void AddMatch(string code, string path)
        {
            if (!Products.ContainsKey(code))
                return;
            if (!matches.TryGetValue(code, out var files)) {
                files = new List<string>();
                matches.Add(code, files);
            }
            files.Add(path);
        }

        internal Dictionary<string, string> FindFiles(Urun product, List<string> notices)
        {
            var found = new Dictionary<string, string>();
            if (!matches.TryGetValue(product.Code, out var candidates))
                candidates = new List<string>();
            string folder = Path.GetDirectoryName(product.Source);
            foreach (var kind in FileKinds) {
                if (generated.TryGetValue(product.Code, out var prepared) && prepared.TryGetValue(kind, out var generatedPath)) {
                    found.Add(kind, generatedPath);
                    continue;
                }
                var paths = candidates.Where(path => YayinKurallari.Tur(path) == kind && CorrectDocument(product, kind, path)).ToArray();
                foreach (var group in new[] {
                    paths.Where(path => string.Equals(Path.GetDirectoryName(path), folder, StringComparison.OrdinalIgnoreCase)),
                    paths.Where(path => !string.IsNullOrEmpty(folder) && path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)),
                    paths.AsEnumerable()
                }) {
                    var candidatesInGroup = group.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    if (candidatesInGroup.Length == 0)
                        continue;
                    var exact = candidatesInGroup.Where(path => YayinKurallari.DosyaKodu(path) == product.Code).ToArray();
                    var finalists = exact.Length > 0 ? exact : candidatesInGroup;
                    if (finalists.Length == 1)
                        found.Add(kind, finalists[0]);
                    else if (finalists.Select(Path.GetDirectoryName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1)
                        found.Add(kind, finalists.OrderBy(path => path, StringComparer.OrdinalIgnoreCase).First());
                    else
                        notices.Add($"{product.Code} · {Label(product, kind)}: birden fazla aday\r\n  {string.Join("\r\n  ", finalists.Take(5))}");
                    break;
                }
                if (paths.Length == 0 && RequiredKinds.Contains(kind))
                    notices.Add($"{product.Code} · {Label(product, kind)}: Drive’da bulunamadı.");
            }
            return found;
        }

        internal Dictionary<string, string> FindPublicationFiles(Urun product, List<string> notices) =>
            FindPublicationFilesCore(product, notices,
                new Dictionary<string, Dictionary<string, List<string>>>(StringComparer.OrdinalIgnoreCase));

        Dictionary<string, string> FindPublicationFilesCore(Urun product, List<string> notices,
            Dictionary<string, Dictionary<string, List<string>>> directories)
        {
            var files = FindFiles(product, notices);
            var selected = files.Select(file => new YayinDosyasi { Tur = file.Key, Yol = file.Value }).ToList();
            var names = new HashSet<string>(selected.Select(file => Path.GetFileName(file.Yol)), StringComparer.OrdinalIgnoreCase);
            var supplemental = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var folders = (generated.TryGetValue(product.Code, out var staged) ? staged.Values : Enumerable.Empty<string>())
                .Concat(files.Values).Select(Path.GetDirectoryName).ToList();
            folders.Add(Path.GetDirectoryName(product.Source));
            if (generatedRoot != null)
                folders.Add(Path.Combine(generatedRoot, product.Code));
            foreach (string folder in folders.Where(folder => !string.IsNullOrEmpty(folder)).Distinct(StringComparer.OrdinalIgnoreCase)) {
                if (!directories.TryGetValue(folder, out var index)) {
                    index = new Dictionary<string, List<string>>();
                    if (Directory.Exists(folder)) {
                        int unreadable = 0;
                        ScanDirectory(new DirectoryInfo(folder), (code, path) => {
                            foreach (string reference in References(code)) {
                                if (!index.TryGetValue(reference, out var matchesForReference))
                                    index.Add(reference, matchesForReference = new List<string>());
                                matchesForReference.Add(path);
                            }
                        }, null, ref unreadable);
                        if (unreadable != 0)
                            notices.Add("Teknik dosya klasörü okunamadı: " + folder);
                    }
                    directories.Add(folder, index);
                }
                if (!index.TryGetValue(product.Code, out var paths))
                    continue;
                DriveAktarimi.AddTechnicalVariants(folder, product.Code, product.Assembly, selected, names,
                    supplemental, folderFiles: paths);
            }
            foreach (var file in selected.Where(file => supplemental.Contains(Path.GetFileName(file.Yol))))
            {
                string key = files.ContainsKey(file.Tur) ? file.Tur + ":" + Path.GetFileName(file.Yol) : file.Tur;
                files.Add(key, file.Yol);
            }
            return files;
        }

        static bool CorrectDocument(Urun product, string kind, string path)
        {
            string extension = Path.GetExtension(path).ToLowerInvariant();
            return kind == "native" ? (product.Assembly ? extension == ".sldasm" || extension == ".zip" : extension == ".sldprt")
                 : kind == "edrawings" ? extension == (product.Assembly ? ".easm" : ".eprt") : true;
        }

        static string Label(Urun product, string kind) => kind == "native" ? (product.Assembly ? "SLDASM" : "SLDPRT")
            : kind == "edrawings" ? (product.Assembly ? "EASM" : "EPRT") : kind.ToUpperInvariant();

        void IndexGenerated(string root, string solidworks,
            Dictionary<string, (string Revision, DateTime LatestWrite)> versions, CancellationToken cancellation)
        {
            generatedRoot = root;
            foreach (var product in Products.Values) {
                cancellation.ThrowIfCancellationRequested();
                try {
                    generated[product.Code] = MontajDriveAktarimi.GeneratedFiles(root, product,
                        versions[product.Code].Revision, solidworks, false);
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) {
                    Notices.Add(product.Code + " · Hazır aktarım okunamadı: " + error.Message);
                }
            }
        }

        internal Dictionary<string, Dictionary<string, string>> PlanPublicationFiles(
            string driveRoot, string projectsRoot, string solidworks, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            var versions = ImageVersions();
            if (driveRoot != null)
                IndexGenerated(driveRoot, solidworks, versions, cancellation);
            cancellation.ThrowIfCancellationRequested();
            if (Products.Values.Any(product => !LocalFilesComplete(product, true)))
                IndexDriveCore(projectsRoot, true, cancellation);
            var plan = new Dictionary<string, Dictionary<string, string>>();
            var directoryFiles = new Dictionary<string, Dictionary<string, List<string>>>(StringComparer.OrdinalIgnoreCase);
            foreach (var product in Products.Values) {
                cancellation.ThrowIfCancellationRequested();
                Dictionary<string, string> files;
                try {
                    files = FindPublicationFilesCore(product, Notices, directoryFiles);
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) {
                    Notices.Add(product.Code + " · " + error.Message);
                    files = FindFiles(product, Notices);
                }
                try {
                    string image = generated.TryGetValue(product.Code, out var prepared) && prepared.TryGetValue("jpg", out var jpg)
                        ? jpg : UrunGorseli.Cached(product.Source, product.Configuration, product.Code, versions[product.Code].Revision);
                    if (image != null)
                        files["jpg"] = image;
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) {
                    Notices.Add(product.Code + " · Hazır görsel okunamadı: " + error.Message);
                }
                plan.Add(product.Code, files);
            }
            return plan;
        }

        internal bool UsesIndividualAssemblyFiles(Dictionary<string, Dictionary<string, string>> plan) =>
            Products.Values.Any(product => product.Assembly &&
                plan[product.Code].TryGetValue("native", out var native) &&
                Path.GetExtension(native).Equals(".sldasm", StringComparison.OrdinalIgnoreCase));

        internal Dictionary<string, (string Revision, DateTime LatestWrite)> ImageVersions() => ImageVersionsFor(null);

        internal Dictionary<string, (string Revision, DateTime LatestWrite)> ImageVersionsFor(string onlyCode)
        {
            var versions = new Dictionary<string, (string Revision, DateTime LatestWrite)>();
            (string Revision, DateTime LatestWrite) Read(string code)
            {
                if (versions.TryGetValue(code, out var saved))
                    return saved;
                var product = Products[code];
                var source = new FileInfo(product.Source);
                var parts = new List<string> {
                    source.FullName.ToUpperInvariant(), product.Configuration,
                    source.Length.ToString(CultureInfo.InvariantCulture),
                    source.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture)
                };
                DateTime latest = source.LastWriteTimeUtc;
                foreach (var child in product.Children.OrderBy(pair => pair.Key, StringComparer.Ordinal)) {
                    var version = Read(child.Key);
                    parts.Add(child.Key + ":" + child.Value.ToString(CultureInfo.InvariantCulture) + ":" + version.Revision);
                    if (version.LatestWrite > latest) latest = version.LatestWrite;
                }
                var result = (YayinKurallari.Hash(Encoding.UTF8.GetBytes(string.Join("\n", parts))), latest);
                versions.Add(code, result);
                return result;
            }
            if (onlyCode == null) foreach (string code in Products.Keys) Read(code);
            else Read(onlyCode);
            return versions;
        }

        internal static Dictionary<string, object> ReadFile(Urun product, string path, string previousHash)
        {
            var info = new FileInfo(path);
            int limit = (product.Assembly ? 180 : 50) * 1024 * 1024;
            byte[] raw;
            string checksum = null;
            using (var stream = info.Open(FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var reader = new BinaryReader(stream)) {
                if (stream.Length <= 0 || stream.Length > limit)
                    throw new IOException("Dosya boyutu aktarım sınırını aşıyor.");
                if (!string.IsNullOrEmpty(previousHash)) {
                    using (var hash = SHA256.Create())
                        checksum = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                    if (checksum == previousHash)
                        return null;
                    stream.Position = 0;
                }
                int length = (int)stream.Length;
                raw = reader.ReadBytes(length);
                if (raw.Length != length)
                    throw new IOException("Dosya okuma sırasında değişti.");
            }
            if (checksum == null)
                checksum = YayinKurallari.Hash(raw);
            byte[] data = raw;
            if (product.Assembly && raw.Length >= 64 * 1024 &&
                YayinKurallari.Tur(path) != "native" && YayinKurallari.Tur(path) != "jpg") {
                using (var output = new MemoryStream()) {
                    using (var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
                        gzip.Write(raw, 0, raw.Length);
                    if (output.Length < raw.Length)
                        data = output.ToArray();
                }
            }
            if (data.Length > 94 * 1024 * 1024)
                throw new IOException("Dosya sıkıştırmadan sonra Odoo aktarım sınırını aşıyor.");
            var item = new Dictionary<string, object> {
                ["filename"] = info.Name, ["sha256"] = checksum, ["content"] = Convert.ToBase64String(data)
            };
            if (data != raw)
                item["encoding"] = "gzip";
            return item;
        }
    }
}
