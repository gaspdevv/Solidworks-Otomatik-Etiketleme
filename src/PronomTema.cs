using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace Pronom.Copilot.Odoo
{
    // Presentation only. Existing controls, event handlers and values remain in place.
    internal static class PronomTema
    {
        internal static readonly Color Ink = Color.FromArgb(20, 49, 69);
        internal static readonly Color Muted = Color.FromArgb(105, 124, 139);
        internal static readonly Color Canvas = Color.FromArgb(243, 246, 249);
        internal static readonly Color Line = Color.FromArgb(218, 227, 234);
        internal static readonly Color Accent = Color.FromArgb(196, 44, 57);

        internal static IEnumerable<Control> Children(Control parent)
        {
            foreach (Control child in parent.Controls) {
                yield return child;
                foreach (var nested in Children(child)) yield return nested;
            }
        }

        internal static void Form(Form form)
        {
            form.BackColor = Canvas;
            form.ForeColor = Ink;
            form.Font = new Font("Segoe UI", 10);
            form.ShowIcon = false;
        }

        internal static void Input(Control control)
        {
            control.Font = new Font("Segoe UI", 10);
            control.ForeColor = Ink;
            if (control is TextBox text) {
                text.BorderStyle = BorderStyle.FixedSingle;
                text.BackColor = text.ReadOnly ? Canvas : Color.White;
            }
            if (control is ComboBox combo) {
                combo.FlatStyle = FlatStyle.Flat;
                combo.BackColor = Color.White;
                combo.IntegralHeight = false;
                combo.MaxDropDownItems = 12;
                combo.Margin = new Padding(0, 0, 0, 8);
            }
            if (control is LinkLabel link) {
                link.LinkColor = Ink;
                link.ActiveLinkColor = Accent;
                link.VisitedLinkColor = Ink;
                link.LinkBehavior = LinkBehavior.HoverUnderline;
                link.Font = new Font("Segoe UI", 9);
            }
        }

        internal static void Button(Button button, bool primary = false, string icon = null, string subtitle = null)
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.BackColor = primary ? Ink : Color.White;
            button.ForeColor = primary ? Color.White : Ink;
            button.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            button.Cursor = Cursors.Hand;
            bool hover = false, pressed = false;
            button.MouseEnter += (s, e) => { hover = true; button.Invalidate(); };
            button.MouseLeave += (s, e) => { hover = pressed = false; button.Invalidate(); };
            button.MouseDown += (s, e) => { pressed = true; button.Invalidate(); };
            button.MouseUp += (s, e) => { pressed = false; button.Invalidate(); };
            button.EnabledChanged += (s, e) => button.Invalidate();
            button.Paint += (s, e) => {
                var graphics = e.Graphics;
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.Clear(button.Parent?.BackColor ?? Canvas);
                var bounds = new Rectangle(1, 1, button.Width - 3, button.Height - 3);
                if (bounds.Width < 2 || bounds.Height < 2) return;
                Color fill = !button.Enabled ? Color.FromArgb(230, 235, 240)
                    : primary ? (pressed ? Color.FromArgb(10, 34, 52) : hover ? Color.FromArgb(31, 73, 98) : Ink)
                    : (hover ? Color.FromArgb(233, 241, 247) : Color.White);
                using (var path = Rounded(bounds, 9))
                using (var brush = new SolidBrush(fill))
                using (var pen = new Pen(primary && button.Enabled ? fill : Line)) {
                    graphics.FillPath(brush, path);
                    graphics.DrawPath(pen, path);
                }
                Color foreground = !button.Enabled ? Muted : primary ? Color.White : Ink;
                int left = icon == null ? 15 : 49;
                if (icon != null) Icon(graphics, icon, new Rectangle(17, (button.Height - 22) / 2, 22, 22), foreground);
                var flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
                if (subtitle == null) {
                    TextRenderer.DrawText(graphics, button.Text, button.Font,
                        new Rectangle(left, 2, button.Width - left - 12, button.Height - 4), foreground, flags);
                }
                else {
                    TextRenderer.DrawText(graphics, button.Text, button.Font,
                        new Rectangle(left, 10, button.Width - left - 12, 24), foreground, flags);
                    using (var font = new Font("Segoe UI", 8.5f))
                        TextRenderer.DrawText(graphics, subtitle, font,
                            new Rectangle(left, 35, button.Width - left - 12, 21), primary ? Color.FromArgb(183, 205, 218) : Muted, flags);
                }
                if (button.Focused && button.ShowFocusCuesForTheme())
                    ControlPaint.DrawFocusRectangle(graphics, new Rectangle(5, 5, button.Width - 11, button.Height - 11), foreground, fill);
            };
        }

        // Focus is rendered without replacing Button's keyboard or accessibility behavior.
        static bool ShowFocusCuesForTheme(this Button button) => button.ContainsFocus;

        internal static GraphicsPath Rounded(Rectangle rectangle, int radius)
        {
            var path = new GraphicsPath();
            int d = Math.Min(radius * 2, Math.Min(rectangle.Width, rectangle.Height));
            path.AddArc(rectangle.X, rectangle.Y, d, d, 180, 90);
            path.AddArc(rectangle.Right - d, rectangle.Y, d, d, 270, 90);
            path.AddArc(rectangle.Right - d, rectangle.Bottom - d, d, d, 0, 90);
            path.AddArc(rectangle.X, rectangle.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        static void Icon(Graphics g, string name, Rectangle bounds, Color color)
        {
            var state = g.Save();
            g.TranslateTransform(bounds.X, bounds.Y);
            using (var pen = new Pen(color, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) {
                if (name == "upload") {
                    g.DrawLines(pen, new[] { new Point(5, 8), new Point(11, 2), new Point(17, 8) });
                    g.DrawLine(pen, 11, 3, 11, 15);
                    g.DrawLines(pen, new[] { new Point(3, 13), new Point(3, 20), new Point(19, 20), new Point(19, 13) });
                }
                else if (name == "tree") {
                    g.DrawRectangle(pen, 8, 1, 6, 5);
                    g.DrawLine(pen, 11, 6, 11, 11);
                    g.DrawLine(pen, 4, 11, 18, 11);
                    g.DrawLine(pen, 4, 11, 4, 16); g.DrawLine(pen, 18, 11, 18, 16);
                    g.DrawRectangle(pen, 1, 16, 6, 5); g.DrawRectangle(pen, 15, 16, 6, 5);
                }
                else if (name == "account") {
                    g.DrawEllipse(pen, 7, 1, 8, 8); g.DrawArc(pen, 2, 12, 18, 15, 180, 180);
                }
                else if (name == "sheet") {
                    g.DrawRectangle(pen, 3, 2, 16, 18);
                    g.DrawLine(pen, 7, 8, 15, 8); g.DrawLine(pen, 7, 12, 15, 12); g.DrawLine(pen, 7, 16, 12, 16);
                }
                else if (name == "chat") {
                    g.DrawRectangle(pen, 2, 3, 18, 13); g.DrawLines(pen, new[] {new Point(6, 16),new Point(6, 21),new Point(12, 16)});
                }
                else {
                    g.DrawPolygon(pen, new[] {new Point(11,1),new Point(20,6),new Point(20,16),new Point(11,21),new Point(2,16),new Point(2,6)});
                    g.DrawLines(pen, new[] {new Point(2,6),new Point(11,11),new Point(20,6)}); g.DrawLine(pen,11,11,11,21);
                }
            }
            g.Restore(state);
        }

        internal static void Menu(FlowLayoutPanel launcher, Label oldTitle, Button product, Button single, Button batch, Label tools, LinkLabel account)
        {
            launcher.BackColor = Canvas;
            launcher.Padding = new Padding(12);
            launcher.Font = new Font("Segoe UI", 10);
            if (launcher.Parent != null) launcher.Parent.BackColor = Canvas;
            if (oldTitle != null) oldTitle.Visible = false;
            var header = new PronomBaslik("Tasarımın üretimle buluştuğu yer", "CO-PILOT") { Height = 116, Margin = new Padding(0, 0, 0, 19) };
            launcher.Controls.Add(header); launcher.Controls.SetChildIndex(header, 0);
            Button(single, false, "upload", "Açık parçanın veya montajın dosyaları");
            Button(batch, false, "tree", "Ana montaj ve tüm alt bileşenler");
            if (product != null) Button(product, true, "product", "Ürün bilgileri ve Odoo yayını");
            foreach (var button in launcher.Controls.OfType<Button>()) {
                if (button != product && button != single && button != batch)
                    Button(button, false, button.Text.Contains("Excel") ? "sheet" : button.Text.Contains("BOM") ? "tree" : "chat");
                button.Margin = new Padding(0, 0, 0, 9);
            }
            tools.Text = "YARDIMCI ARAÇLAR";
            tools.Font = new Font("Segoe UI", 8, FontStyle.Bold);
            tools.ForeColor = Muted;
            tools.Margin = new Padding(3, 17, 0, 9);
            Input(account);
            account.Margin = new Padding(3, 20, 0, 12);
            Action resize = () => {
                int width = Math.Max(1, launcher.ClientSize.Width - launcher.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - 3);
                header.Width = width;
                foreach (var button in launcher.Controls.OfType<Button>())
                    button.Size = new Size(width, button == single || button == batch || button == product ? 70 : 43);
            };
            launcher.ClientSizeChanged += (s,e) => resize();
            resize();
        }

        internal static void ProductCard(Form form)
        {
            Form(form);
            foreach (var control in Children(form)) {
                if (control is Button button) {
                    bool primary = button.Name == "PronomOdooYayin";
                    Button(button, primary, primary ? "upload" : null);
                    button.MinimumSize = new Size(TextRenderer.MeasureText(button.Text, button.Font).Width + (primary ? 72 : 36), 42);
                    button.Margin = new Padding(4, 5, 4, 5);
                }
                else if (control is TextBox || control is ComboBox || control is LinkLabel) Input(control);
                else if (control is Label label) label.ForeColor = Ink;
                else if (control is GroupBox box) { box.ForeColor = Ink; box.Font = new Font("Segoe UI", 10, FontStyle.Bold); }
            }
            var title = Children(form).OfType<Label>().FirstOrDefault(label => label.Text.Contains("ÜRÜN KARTI"));
            if (title != null) {
                title.BackColor = Ink; title.ForeColor = Color.White;
                title.Padding = new Padding(16,14,16,14); title.Margin = new Padding(0,0,0,8);
                title.Dock = DockStyle.Fill;
                title.Font = new Font("Segoe UI", 17, FontStyle.Bold);
            }
            foreach (var tabs in Children(form).OfType<TabControl>()) {
                tabs.Padding = new Point(12,9);
                tabs.Font = new Font("Segoe UI",9);
            }
        }
    }

    internal sealed class PronomBaslik : Control
    {
        readonly string subtitle, title;
        internal PronomBaslik(string subtitle, string title = "CO-PILOT")
        {
            this.subtitle = subtitle; this.title = title;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = PronomTema.Ink;
            TabStop = false;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var background = new LinearGradientBrush(ClientRectangle, Color.FromArgb(15, 40, 59), Color.FromArgb(30, 70, 93), 15f)) g.FillRectangle(background, ClientRectangle);
            using (var pen = new Pen(Color.FromArgb(30, 160, 195, 209))) {
                for (int x = Width - 120; x < Width + 100; x += 28) g.DrawLine(pen, x, 0, x - 70, Height);
            }
            using (var red = new SolidBrush(PronomTema.Accent)) g.FillRectangle(red, 19, 21, 5, 25);
            using (var font = new Font("Segoe UI", 10, FontStyle.Bold)) TextRenderer.DrawText(g, "PRONOM", font, new Point(32, 21), Color.White);
            using (var font = new Font("Segoe UI", 20, FontStyle.Bold)) TextRenderer.DrawText(g, title, font,
                new Rectangle(15, 49, Width - 30, 37), Color.White, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            using (var font = new Font("Segoe UI", 8.5f)) TextRenderer.DrawText(g, subtitle, font,
                new Rectangle(18, Height - 25, Width - 36, 22), Color.FromArgb(187, 209, 223), TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
}
