using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabLargeFiles
{
    public static Action<string>? RequestScan;

    private static readonly (string Label, long Bytes)[] SizeOptions =
    {
        ("100 MB", 100L * 1024 * 1024),
        ("500 MB", 500L * 1024 * 1024),
        ("1 GB", 1024L * 1024 * 1024),
        ("5 GB", 5L * 1024 * 1024 * 1024),
    };

    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var files = new List<LargeFileInfo>();

        var txtFolder = new Guna2TextBox
        {
            ReadOnly = true,
            Dock = DockStyle.Fill,
            PlaceholderText = Strings.T("Chưa chọn thư mục...", "No folder selected..."),
            Text = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ForeColor = Theme.TitleText,
            FillColor = Theme.CardBg,
            BorderColor = Theme.CardBorder,
        };
        var btnBrowse = Button(Strings.T("📁 Chọn thư mục", "📁 Choose Folder"));
        var cmbSize = new Guna2ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 110,
            FillColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            BorderColor = Theme.CardBorder,
        };
        cmbSize.ItemsAppearance.BackColor = Theme.CardBg;
        cmbSize.ItemsAppearance.ForeColor = Theme.TitleText;
        cmbSize.ItemsAppearance.SelectedBackColor = Theme.NavHoverBg;
        cmbSize.ItemsAppearance.SelectedForeColor = Theme.TitleText;
        cmbSize.Items.AddRange(SizeOptions.Select(o => o.Label).ToArray());
        cmbSize.SelectedIndex = 0;

        var folderBar = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(0, 0, 0, 8) };
        btnBrowse.Dock = DockStyle.Right;
        cmbSize.Dock = DockStyle.Right;
        var spacerTextCombo = new Panel { Dock = DockStyle.Right, Width = 10 };
        var spacerComboBtn = new Panel { Dock = DockStyle.Right, Width = 10 };
        folderBar.Controls.Add(txtFolder);
        folderBar.Controls.Add(spacerTextCombo);
        folderBar.Controls.Add(cmbSize);
        folderBar.Controls.Add(spacerComboBtn);
        folderBar.Controls.Add(btnBrowse);

        var btnScan = Button(Strings.T("🔍 Quét file lớn", "🔍 Scan Large Files"), ButtonKind.Primary);
        var btnDelete = Button(Strings.T("🗑 Xóa mục đã chọn", "🗑 Delete Selected"), ButtonKind.Danger);
        var btnOpenFolder = Button(Strings.T("📂 Mở vị trí file", "📂 Open File Location"));

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 44,
            AutoSize = false,
            Padding = new Padding(0, 0, 0, 8)
        };
        toolbar.Controls.AddRange(new Control[] { btnScan, btnDelete, btnOpenFolder });

        var lblStatus = SectionLabel(Strings.T(
            "Tìm các file dung lượng lớn để dọn bớt ổ cứng. Chọn mức dung lượng tối thiểu rồi quét.",
            "Find large files to free up disk space. Pick a minimum size and scan."));

        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            BackgroundColor = Theme.CardBg,
            BorderStyle = BorderStyle.None,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = true,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            Font = Theme.FontSmall
        };
        var colCheck = new DataGridViewCheckBoxColumn { HeaderText = "", FillWeight = 6, Resizable = DataGridViewTriState.False };
        grid.Columns.Add(colCheck);
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Đường dẫn file", "File Path"), ReadOnly = true, FillWeight = 56 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Dung lượng", "Size"), ReadOnly = true, FillWeight = 16 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Sửa đổi lần cuối", "Last Modified"), ReadOnly = true, FillWeight = 22 });
        grid.DataError += (_, e) => e.ThrowException = false;

        var card = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(6)
        };
        card.Controls.Add(grid);

        static string FormatSize(long bytes)
        {
            double b = bytes;
            string[] units = { "B", "KB", "MB", "GB" };
            int i = 0;
            while (b >= 1024 && i < units.Length - 1) { b /= 1024; i++; }
            return $"{b:F1} {units[i]}";
        }

        void PopulateGrid()
        {
            grid.Rows.Clear();
            long total = 0;
            foreach (var f in files)
            {
                total += f.Size;
                int idx = grid.Rows.Add(false, f.Path, FormatSize(f.Size), f.LastWriteTime.ToString("yyyy-MM-dd HH:mm"));
                grid.Rows[idx].Tag = f.Path;
            }
            lblStatus.Text = Strings.T(
                $"Tìm thấy {files.Count} file lớn — tổng {FormatSize(total)}.",
                $"Found {files.Count} large files — {FormatSize(total)} total.");
        }

        btnBrowse.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { Description = Strings.T("Chọn thư mục để quét file lớn", "Choose a folder to scan for large files") };
            if (!string.IsNullOrWhiteSpace(txtFolder.Text) && System.IO.Directory.Exists(txtFolder.Text))
                fbd.SelectedPath = txtFolder.Text;
            if (fbd.ShowDialog(root.FindForm()) == DialogResult.OK)
                txtFolder.Text = fbd.SelectedPath;
        };

        RequestScan = path =>
        {
            if (root.IsDisposed || string.IsNullOrWhiteSpace(path)) return;
            if (System.IO.Directory.Exists(path))
            {
                txtFolder.Text = path;
                btnScan.PerformClick();
            }
        };

        btnScan.Click += async (_, _) =>
        {
            string folder = txtFolder.Text.Trim();
            if (string.IsNullOrWhiteSpace(folder) || !System.IO.Directory.Exists(folder))
            {
                MessageBox.Show(Strings.T("Vui lòng chọn một thư mục hợp lệ.", "Please choose a valid folder."), "Large File Finder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            long minSize = SizeOptions[cmbSize.SelectedIndex].Bytes;
            btnScan.Enabled = false;
            btnDelete.Enabled = false;
            lblStatus.Text = Strings.T("Đang quét, vui lòng đợi...", "Scanning, please wait...");
            grid.Rows.Clear();

            try
            {
                files = await LargeFileFinderService.ScanAsync(new[] { folder }, minSize);
                if (root.IsDisposed) return;
                PopulateGrid();
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    MessageBox.Show(Strings.T($"Lỗi khi quét: {ex.Message}", $"Scan error: {ex.Message}"), "Large File Finder", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!root.IsDisposed)
                {
                    btnScan.Enabled = true;
                    btnDelete.Enabled = true;
                }
            }
        };

        btnOpenFolder.Click += (_, _) =>
        {
            if (grid.SelectedRows.Count == 0 || grid.SelectedRows[0].Tag is not string path) return;
            try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\""); } catch { }
        };

        btnDelete.Click += (_, _) =>
        {
            var toDelete = new List<string>();
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.Cells[0].Value is true && row.Tag is string path)
                    toDelete.Add(path);
            }
            if (toDelete.Count == 0) return;

            var confirm = MessageBox.Show(
                Strings.T($"Xóa vĩnh viễn {toDelete.Count} file đã chọn? Hành động này không thể hoàn tác.", $"Permanently delete {toDelete.Count} selected files? This cannot be undone."),
                "Large File Finder",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;

            var (deleted, freed, failed) = LargeFileFinderService.DeleteFiles(toDelete);
            AppDataService.WriteLog("LargeFiles", "Delete", $"{deleted} files, {FormatSize(freed)} freed, {failed} failed");

            MessageBox.Show(
                Strings.T($"Đã xóa {deleted} file, giải phóng {FormatSize(freed)}. Thất bại: {failed}.", $"Deleted {deleted} files, freed {FormatSize(freed)}. Failed: {failed}."),
                "Large File Finder",
                MessageBoxButtons.OK,
                failed > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);

            btnScan.PerformClick();
        };

        root.Controls.Add(card);
        root.Controls.Add(lblStatus);
        root.Controls.Add(toolbar);
        root.Controls.Add(folderBar);
        return root;
    }
}
