using System;
using System.Drawing;
using System.Windows.Forms;
using SolidWorks.Interop.sldworks;

namespace Pronom.Copilot.Odoo
{
    internal static class MontajDrivePenceresi
    {
        internal static void Show(Control owner, ISldWorks app, ModelDoc2 model)
        {
            using (var dialog = new Form {
                Text = "Montaj ağacını Drive’a aktar", Width = 760, Height = 380,
                MinimumSize = new Size(620, 380), StartPosition = FormStartPosition.CenterParent,
                Font = new Font("Segoe UI", 10), MinimizeBox = false, MaximizeBox = false,
                Padding = new Padding(20)
            }) {
                PronomTema.Form(dialog);
                var shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
                shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 122));
                shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                shell.Controls.Add(new PronomBaslik("Ana montajdan en küçük bileşene", "DRIVE AKTARIMI") {
                    Dock = DockStyle.Fill, Margin = new Padding(0,0,0,16)
                }, 0, 0);
                dialog.Controls.Add(shell);
                var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                var title = new Label { Text = "Ana montaj ve tüm alt bileşenler hazırlanıyor…", AutoSize = true, Dock = DockStyle.Fill, Font = new Font("Segoe UI",11,FontStyle.Bold) };
                var progress = new ProgressBar { Dock = DockStyle.Top, Height = 18, Margin = new Padding(0, 15, 0, 10) };
                var detail = new Label { AutoSize = true, Dock = DockStyle.Fill, ForeColor = PronomTema.Muted, Font = new Font("Segoe UI",9), Text = "Lütfen SolidWorks’te başka işlem yapmayın." };
                var cancel = new Button { Text = "Durdur", AutoSize = true, MinimumSize = new Size(120,42), Anchor = AnchorStyles.Right };
                PronomTema.Button(cancel);
                layout.Controls.Add(title); layout.Controls.Add(progress); layout.Controls.Add(detail); layout.Controls.Add(cancel);
                shell.Controls.Add(layout, 0, 1);
                bool cancellation = false, running = true;
                Action stop = () => { cancellation = true; cancel.Enabled = false; cancel.Text = "Durduruluyor…"; };
                cancel.Click += (sender, args) => stop();
                dialog.FormClosing += (sender, args) => { if (running) { args.Cancel = true; stop(); } };
                dialog.Shown += (sender, args) => dialog.BeginInvoke(new Action(() => {
                    try {
                        var result = MontajDriveAktarimi.Export(app, model, (message, done, total) => {
                            title.Text = message;
                            progress.Maximum = Math.Max(1, total);
                            progress.Value = Math.Min(done, progress.Maximum);
                            detail.Text = $"{done} / {total} ürün · SolidWorks dışa aktarımı sürerken durdurma isteği sonraki adımda uygulanır.";
                            Application.DoEvents();
                        }, () => cancellation);
                        running = false;
                        if (!result.CompletedSilently) {
                            string summary = result.Cancelled ? "Aktarım durduruldu." : "Aktarımda eksik dosya veya uyarı var.";
                            string message = summary + "\r\n\r\n" + result.Completed + " ürün aktarıldı · " +
                                result.Reused + " güncel ürün · " + result.Incomplete + " eksik ürün";
                            message += result.ReportPath != null ? "\r\n\r\nAyrıntılı rapor: " + result.ReportPath
                                : "\r\n\r\n" + result.Text;
                            MessageBox.Show(dialog, message, "Montaj aktarımı", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                        dialog.Close();
                    }
                    catch (Exception error) {
                        running = false;
                        MessageBox.Show(dialog, error.Message, "Montaj aktarımı", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        dialog.Close();
                    }
                }));
                dialog.ShowDialog(owner);
            }
        }
    }
}
