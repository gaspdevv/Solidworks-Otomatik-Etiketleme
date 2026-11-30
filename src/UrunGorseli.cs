using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Environment = System.Environment;

namespace Pronom.Copilot.Odoo
{
    internal static class UrunGorseli
    {
        internal const string Profile = "neutral-preview-v4";
        static string CachePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Pronom", "CoPilot", "ProductImages", Profile);

        internal static string Cached(string source, string configuration, string code, string dependencies)
        {
            string path = Path.Combine(CachePath, SourceStamp(source, configuration, dependencies),
                YayinKurallari.Kod(code) + ".jpg");
            return ValidImage(path) ? path : null;
        }

        internal static string Prepare(ISldWorks app, ModelDoc2 document, string source,
            string configuration, string code, string dependencies = "", bool renderFirst = false)
        {
            if (app == null)
                throw new IOException("SolidWorks bağlantısı ürün görseli için hazır değil.");
            Func<string, bool> render = path => Render(app, document, source, configuration, path);
            return GetOrCreate(CachePath, source, configuration, code,
                renderFirst ? render : path => app.GetPreviewBitmapFile(source, configuration, path),
                renderFirst ? path => false : render, dependencies);
        }

        static string SourceStamp(string source, string configuration, string dependencies)
        {
            var file = new FileInfo(source);
            if (!file.Exists)
                throw new IOException("Ürün görseli için model dosyası bulunamadı.");
            string stamp = file.FullName.ToUpperInvariant() + "\n" + configuration + "\n" +
                file.Length.ToString(CultureInfo.InvariantCulture) + "\n" +
                file.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture) + "\n" + dependencies;
            return YayinKurallari.Hash(Encoding.UTF8.GetBytes(stamp));
        }

        internal static string GetOrCreate(string cache, string source, string configuration, string code,
            Func<string, bool> preview, Func<string, bool> render, string dependencies = "")
        {
            string stamp = SourceStamp(source, configuration, dependencies);
            string folder = Path.Combine(cache, stamp);
            string destination = Path.Combine(folder, YayinKurallari.Kod(code) + ".jpg");
            if (ValidImage(destination))
                return destination;
            Directory.CreateDirectory(folder);
            string temporaryBitmap = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".bmp");
            string temporaryJpeg = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".jpg");
            try {
                if (!TryImage(preview, temporaryBitmap, temporaryJpeg, checkPreview: true) &&
                    !TryImage(render, temporaryBitmap, temporaryJpeg, checkPreview: false))
                    throw new IOException("Kayıtlı önizleme okunamadı ve ürün görseli oluşturulamadı.");
                if (SourceStamp(source, configuration, dependencies) != stamp)
                    throw new IOException("Görsel hazırlanırken model dosyası değişti. Kaydedip yeniden yayınlayın.");
                if (File.Exists(destination)) {
                    if (ValidImage(destination))
                        return destination;
                    File.Delete(destination);
                }
                try { File.Move(temporaryJpeg, destination); }
                catch (IOException) when (ValidImage(destination)) { }
                return destination;
            }
            finally {
                if (File.Exists(temporaryBitmap)) File.Delete(temporaryBitmap);
                if (File.Exists(temporaryJpeg)) File.Delete(temporaryJpeg);
            }
        }

        static bool ValidImage(string path)
        {
            if (!File.Exists(path))
                return false;
            try {
                using (var image = Image.FromFile(path))
                    return image.RawFormat.Guid == ImageFormat.Jpeg.Guid && UsablePreview(image, requireFraming: false);
            }
            catch (ArgumentException) { return false; }
            catch (ExternalException) { return false; }
            catch (OutOfMemoryException) { return false; }
            catch (IOException) { return false; }
        }

        internal static bool UsablePreview(Image image, bool requireFraming = true)
        {
            int width = Math.Min(image.Width, 160);
            int height = Math.Min(image.Height, 160);
            if (width < 16 || height < 16)
                return false;
            using (var probe = new Bitmap(image, width, height)) {
                int margin = Math.Max(2, Math.Min(width, height) / 20);
                if (HasGreenBackground(probe, margin))
                    return false;
                int left = width, top = height, right = -1, bottom = -1;
                for (int y = margin; y < height - margin; y++) {
                    Color first = probe.GetPixel(margin, y);
                    Color last = probe.GetPixel(width - margin - 1, y);
                    // Similar, saturated borders on both sides indicate a colored viewport.
                    if (y == height / 2 && Saturated(first) && Saturated(last) && SimilarColor(first, last))
                        return false;
                    for (int x = margin + 1; x < width - margin - 1; x++) {
                        double fraction = (double)(x - margin) / (width - 2 * margin - 1);
                        Color pixel = probe.GetPixel(x, y);
                        double red = first.R + (last.R - first.R) * fraction;
                        double green = first.G + (last.G - first.G) * fraction;
                        double blue = first.B + (last.B - first.B) * fraction;
                        if (Math.Max(Math.Abs(pixel.R - red), Math.Max(Math.Abs(pixel.G - green), Math.Abs(pixel.B - blue))) < 32)
                            continue;
                        left = Math.Min(left, x); right = Math.Max(right, x);
                        top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                    }
                }
                return right >= left && bottom >= top &&
                    (!requireFraming ||
                     (double)(right - left + 1) * (bottom - top + 1) / (width * height) >= 0.08);
            }
        }

        static bool HasGreenBackground(Bitmap probe, int margin)
        {
            int right = probe.Width - margin - 1, bottom = probe.Height - margin - 1;
            int topCount = 0, bottomCount = 0, leftCount = 0, rightCount = 0;
            for (int x = margin; x <= right; x++) {
                if (GreenDominates(probe.GetPixel(x, margin))) topCount++;
                if (GreenDominates(probe.GetPixel(x, bottom))) bottomCount++;
            }
            for (int y = margin; y <= bottom; y++) {
                if (GreenDominates(probe.GetPixel(margin, y))) leftCount++;
                if (GreenDominates(probe.GetPixel(right, y))) rightCount++;
            }
            // Two mostly green edges cover letterboxed dark-green captures while
            // allowing a green body to touch an isolated edge.
            int width = right - margin + 1, height = bottom - margin + 1;
            int covered = (topCount * 5 >= width * 3 ? 1 : 0) +
                (bottomCount * 5 >= width * 3 ? 1 : 0) +
                (leftCount * 5 >= height * 3 ? 1 : 0) +
                (rightCount * 5 >= height * 3 ? 1 : 0);
            return covered >= 2;
        }

        static bool GreenDominates(Color color) =>
            color.G >= 38 && color.G - color.R >= 24 && color.G - color.B >= 24;

        static bool SimilarColor(Color first, Color second) =>
            Math.Abs(first.R - second.R) <= 32 && Math.Abs(first.G - second.G) <= 32 &&
            Math.Abs(first.B - second.B) <= 32;

        static bool Saturated(Color color) =>
            Math.Max(color.R, Math.Max(color.G, color.B)) - Math.Min(color.R, Math.Min(color.G, color.B)) > 80;

        internal static bool CaptureWithWhiteBackground(Func<int, int> read,
            Func<int, int, bool> write, Func<bool> capture)
        {
            int[] keys = { (int)swUserPreferenceIntegerValue_e.swSystemColorsViewportBackground,
                           (int)swUserPreferenceIntegerValue_e.swColorsBackgroundAppearance };
            int[] wanted = { ColorTranslator.ToWin32(Color.White),
                             (int)swColorsBackgroundAppearance_e.swColorsBackgroundAppearance_Plain };
            int[] previous = keys.Select(read).ToArray();
            var attempted = new System.Collections.Generic.List<int>();
            try {
                for (int index = 0; index < keys.Length; index++) {
                    if (previous[index] == wanted[index]) continue;
                    attempted.Add(index);
                    if (!write(keys[index], wanted[index]))
                        throw new IOException("Ürün görseli için nötr arka plan hazırlanamadı.");
                }
                return capture();
            }
            finally {
                Exception failure = null;
                foreach (int index in attempted.AsEnumerable().Reverse()) {
                    try {
                        if (!write(keys[index], previous[index]))
                            throw new IOException("SolidWorks arka plan ayarı geri yüklenemedi.");
                    }
                    catch (Exception error) { failure = failure ?? error; }
                }
                if (failure != null) throw new IOException("SolidWorks görünüm ayarları geri yüklenemedi.", failure);
            }
        }

        static bool TryImage(Func<string, bool> produce, string bitmap, string jpeg, bool checkPreview)
        {
            try {
                if (File.Exists(bitmap)) File.Delete(bitmap);
                if (!produce(bitmap) || !File.Exists(bitmap))
                    return false;
                using (var image = Image.FromFile(bitmap)) {
                    if ((long)image.Width * image.Height > 16_000_000)
                        return false;
                    if (!UsablePreview(image, requireFraming: checkPreview))
                        return false;
                    double scale = Math.Min(1, 768.0 / Math.Max(image.Width, image.Height));
                    int width = Math.Max(1, (int)Math.Round(image.Width * scale));
                    int height = Math.Max(1, (int)Math.Round(image.Height * scale));
                    using (var thumbnail = new Bitmap(width, height, PixelFormat.Format24bppRgb)) {
                        using (var graphics = Graphics.FromImage(thumbnail)) {
                            graphics.Clear(Color.White);
                            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            graphics.DrawImage(image, 0, 0, width, height);
                        }
                        var codec = ImageCodecInfo.GetImageEncoders().Single(item => item.FormatID == ImageFormat.Jpeg.Guid);
                        using (var parameters = new EncoderParameters(1)) {
                            parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 82L);
                            thumbnail.Save(jpeg, codec, parameters);
                        }
                    }
                }
                return true;
            }
            catch (ArgumentException) { return false; }
            catch (ExternalException) { return false; }
            catch (OutOfMemoryException) { return false; }
            catch (IOException) { return false; }
        }

        static bool Render(ISldWorks app, ModelDoc2 document, string source, string configuration, string bitmap)
        {

            {
            var original = app.ActiveDoc as ModelDoc2;
            bool opened = false, visible = false, visibilityChanged = false;
            try {
                document = document ?? app.GetOpenDocumentByName(source) as ModelDoc2;
                if (document == null) {
                    int errors = 0, warnings = 0;
                    int kind = Path.GetExtension(source).Equals(".sldasm", StringComparison.OrdinalIgnoreCase)
                        ? (int)swDocumentTypes_e.swDocASSEMBLY : (int)swDocumentTypes_e.swDocPART;
                    document = app.OpenDoc6(source, kind,
                        (int)(swOpenDocOptions_e.swOpenDocOptions_Silent | swOpenDocOptions_e.swOpenDocOptions_ReadOnly),
                        configuration, ref errors, ref warnings);
                    opened = document != null;
                }
                if (document == null || document.GetSaveFlag() ||
                    document.ConfigurationManager.ActiveConfiguration.Name != configuration)
                    return false;
                visible = document.Visible;
                if (!visible) {
                    document.Visible = true;
                    visibilityChanged = true;
                }
                int activationError = 0;
                var active = app.ActivateDoc3(source, false, (int)swRebuildOnActivation_e.swDontRebuildActiveDoc,
                    ref activationError) as ModelDoc2;
                if (active == null || !string.Equals(active.GetPathName(), source, StringComparison.OrdinalIgnoreCase) ||
                    active.ConfigurationManager.ActiveConfiguration.Name != configuration)
                    return false;
                var view = active.ActiveView as ModelView;
                if (view == null)
                    return false;
                var orientation = view.Orientation3;
                var translation = view.Translation3;
                double scale = view.Scale2;
                int displayMode = view.DisplayMode;
                var selection = active.SelectionManager as SelectionMgr;
                bool selectionSuspended = false;
                try {
                    if (selection != null) {
                        selection.SuspendSelectionList();
                        selectionSuspended = true;
                    }
                    active.ClearSelection2(true);
                    return CaptureWithWhiteBackground(app.GetUserPreferenceIntegerValue,
                        app.SetUserPreferenceIntegerValue, () => {
                            active.ShowNamedView2("", (int)swStandardViews_e.swIsometricView);
                            view.DisplayMode = (int)swViewDisplayMode_e.swViewDisplayMode_ShadedWithEdges;
                            active.ViewZoomtofit2();
                            active.GraphicsRedraw2();
                            // Preserve actual model appearances; remove only UI selection/background.
                            return active.SaveBMP(bitmap, 0, 0);
                        });
                }
                finally {
                    try {
                        view.Orientation3 = orientation;
                        view.DisplayMode = displayMode;
                        view.Scale2 = scale;
                        view.Translation3 = translation;
                    }
                    finally {
                        if (selectionSuspended) selection.ResumeSelectionList2(false);
                        active.GraphicsRedraw2();
                    }
                }
            }
            finally {
                try {
                    if (document != null) {
                        if (opened) app.CloseDoc(document.GetTitle());
                        else if (visibilityChanged) document.Visible = visible;
                    }
                }
                finally {
                    if (original != null) {
                        int errors = 0;
                        app.ActivateDoc3(original.GetPathName(), false,
                            (int)swRebuildOnActivation_e.swDontRebuildActiveDoc, ref errors);
                    }
                }
            }

            }
        }
    }
}
