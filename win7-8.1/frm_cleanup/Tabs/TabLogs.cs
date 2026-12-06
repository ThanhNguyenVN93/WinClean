using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabLogs
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };

        var btnOpenFolder = Button(Strings.T("■ Mở thư mục log", "■ Open Log Folder"), ButtonKind.Primary);
        var btnView = Button(Strings.T("• Xem log", "• View Log"));
        var btnDelete = Button(Strings.T("✕ Xóa", "✕ Delete"));
        var btnClearAll = Button(Strings.T("• Xóa tất cả", "• Clear All"), ButtonKind.Danger);

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 44,
            AutoSize = false,
            Padding = new Padding(0, 0, 0, 8)
        };
        toolbar.Controls.AddRange(new Control[] { btnOpenFolder, btnView, btnDelete, btnClearAll });

        var initialSettings = AppDataService.LoadSettings();
        var chkCreateLogs = new CheckBox
        {
            Text = Strings.T("Tạo log khi có thay đổi trên máy tính", "Create logs when there is any change to the computer"),
            Checked = initialSettings.CreateLogsOnChange,
            AutoSize = true,
            Font = Theme.FontSmall
        };
        var lblMax = new Label { Text = Strings.T("Số log tối đa:", "Max log files:"), AutoSize = true, Font = Theme.FontSmall, Margin = new Padding(16, 4, 4, 0) };
        var numMax = new NumericUpDown { Minimum = 1, Maximum = 100, Value = MathCompat.Clamp(initialSettings.MaxLogFiles, 1, 100), Width = 60 };

        var optBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, AutoSize = false };
        optBar.Controls.AddRange(new Control[] { chkCreateLogs, lblMax, numMax });

        bool syncingUi = false;

        chkCreateLogs.CheckedChanged += (_, _) =>
        {
            if (syncingUi) return;
            try
            {
                var current = AppDataService.LoadSettings();
                current.CreateLogsOnChange = chkCreateLogs.Checked;
                AppDataService.SaveSettings(current);
            }
            catch { }
        };
        numMax.ValueChanged += (_, _) =>
        {
            if (syncingUi) return;
            try
            {
                var current = AppDataService.LoadSettings();
                current.MaxLogFiles = (int)numMax.Value;
                AppDataService.SaveSettings(current);
                AppDataService.EnforceMaxLogs(current.MaxLogFiles);
            }
            catch { }
        };

        var listBox = new ListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.CardBg,
            Font = Theme.FontSmall
        };

        var card = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(8)
        };
        card.Controls.Add(listBox);

        void RefreshLogs()
        {
            listBox.Items.Clear();
            if (!Directory.Exists(AppDataService.LogsDir)) return;
            try
            {
                var baseFull = Path.GetFullPath(AppDataService.LogsDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                var files = new DirectoryInfo(AppDataService.LogsDir)
                    .GetFiles("*.log", SearchOption.AllDirectories)
                    .OrderByDescending(f => f.LastWriteTimeUtc);
                foreach (var f in files)
                {
                    string rel = f.FullName.StartsWith(baseFull, StringComparison.OrdinalIgnoreCase)
                        ? f.FullName.Substring(baseFull.Length)
                        : f.Name;
                    listBox.Items.Add(rel);
                }
            }
            catch { }
        }

        RefreshLogs();
        root.VisibleChanged += (_, _) =>
        {
            if (!root.Visible) return;
            syncingUi = true;
            try
            {
                var latest = AppDataService.LoadSettings();
                chkCreateLogs.Checked = latest.CreateLogsOnChange;
                numMax.Value = MathCompat.Clamp(latest.MaxLogFiles, (int)numMax.Minimum, (int)numMax.Maximum);
            }
            finally
            {
                syncingUi = false;
            }
            RefreshLogs();
        };

        btnOpenFolder.Click += (_, _) => OpenFolderInExplorer(AppDataService.LogsDir);

        btnView.Click += (_, _) =>
        {
            if (listBox.SelectedItem is not string name) return;
            string baseFull = Path.GetFullPath(AppDataService.LogsDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string path = Path.GetFullPath(Path.Combine(AppDataService.LogsDir, name));
            if (!path.StartsWith(baseFull, StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return;

            try
            {
                var psi = new ProcessStartInfo("notepad.exe")
                {
                    UseShellExecute = false
                };
                psi.AddArg(path);
                using var _ = Process.Start(psi);
            }
            catch (Exception ex)
            {
                MessageBox.Show(Strings.T($"Không thể mở log: {ex.Message}", $"Could not open log: {ex.Message}"), "Logs", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        btnDelete.Click += (_, _) =>
        {
            if (listBox.SelectedItem is not string name) return;
            string safeName = Path.GetFileName(name);
            string path = Path.Combine(AppDataService.LogsDir, safeName);
            try
            {
                if (File.Exists(path)) File.Delete(path);
                RefreshLogs();
            }
            catch (Exception ex)
            {
                MessageBox.Show(Strings.T($"Không thể xóa log: {ex.Message}", $"Could not delete log: {ex.Message}"), "Logs", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        btnClearAll.Click += (_, _) =>
        {
            if (Directory.Exists(AppDataService.LogsDir))
            {
                try
                {
                    foreach (var f in Directory.GetFiles(AppDataService.LogsDir, "*.log"))
                    {
                        try { File.Delete(f); } catch { }
                    }
                }
                catch { }
            }
            RefreshLogs();
        };

        root.Controls.Add(card);
        root.Controls.Add(optBar);
        root.Controls.Add(toolbar);
        return root;
    }
}
