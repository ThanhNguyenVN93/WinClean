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

internal static class TabDuplicateFiles
{
    /// <summary>Đặt thư mục và quét ngay — được gán khi tab được tạo, gọi từ MainForm khi mở qua "--scan-folder".</summary>
    public static Action<string>? RequestScan;

    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var groups = new List<DuplicateGroup>();

        var txtFolder = new Guna2TextBox
        {
            ReadOnly = true,
            Dock = DockStyle.Fill,
            PlaceholderText = Strings.T("Chưa chọn thư mục...", "No folder selected..."),
            Text = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is string up
                ? System.IO.Path.Combine(up, "Downloads")
                : "",
            ForeColor = Theme.TitleText,
            FillColor = Theme.CardBg,
            BorderColor = Theme.CardBorder,
        };
        var btnBrowse = Button(Strings.T("📁 Chọn thư mục", "📁 Choose Folder"));
        var btnScan = Button(Strings.T("🔍 Quét trùng lặp", "🔍 Scan Duplicates"), ButtonKind.Primary);

        var folderBar = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(0, 0, 0, 8) };
        btnBrowse.Dock = DockStyle.Right;
        var spacerTextBtn = new Panel { Dock = DockStyle.Right, Width = 10 };
        folderBar.Controls.Add(txtFolder);
        folderBar.Controls.Add(spacerTextBtn);
        folderBar.Controls.Add(btnBrowse);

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
            "Tìm các file trùng lặp hoàn toàn (theo nội dung) để giải phóng dung lượng ổ cứng.",
            "Find exact duplicate files (by content) to free up disk space."));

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
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Nhóm", "Group"), ReadOnly = true, FillWeight = 8 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Đường dẫn file", "File Path"), ReadOnly = true, FillWeight = 46 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Dung lượng", "Size"), ReadOnly = true, FillWeight = 12 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Sửa đổi lần cuối", "Last Modified"), ReadOnly = true, FillWeight = 16 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Gợi ý", "Suggestion"), ReadOnly = true, FillWeight = 12 });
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
            long totalWasted = 0;
            int groupNo = 0;

            foreach (var g in groups)
            {
                groupNo++;
                totalWasted += g.WastedBytes;

                for (int i = 0; i < g.Files.Count; i++)
                {
                    var f = g.Files[i];
                    bool isKeepSuggestion = i == 0; // newest file in group
                    string suggestion = isKeepSuggestion ? Strings.T("Giữ lại (mới nhất)", "Keep (newest)") : Strings.T("Nên xóa", "Suggest delete");

                    int idx = grid.Rows.Add(!isKeepSuggestion, groupNo, f.Path, FormatSize(f.Size), f.LastWriteTime.ToString("yyyy-MM-dd HH:mm"), suggestion);
                    var row = grid.Rows[idx];
                    row.Tag = f.Path;
                    if (isKeepSuggestion)
                    {
                        foreach (DataGridViewCell cell in row.Cells)
                            cell.Style.ForeColor = Theme.Success;
                    }
                }
            }

            lblStatus.Text = Strings.T(
                $"Tìm thấy {groups.Count} nhóm trùng lặp — có thể giải phóng {FormatSize(totalWasted)}.",
                $"Found {groups.Count} duplicate groups — up to {FormatSize(totalWasted)} can be freed.");
        }

        btnBrowse.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { Description = Strings.T("Chọn thư mục để quét trùng lặp", "Choose a folder to scan for duplicates") };
            if (!string.IsNullOrWhiteSpace(txtFolder.Text) && System.IO.Directory.Exists(txtFolder.Text))
                fbd.SelectedPath = txtFolder.Text;
            if (fbd.ShowDialog(root.FindForm()) == DialogResult.OK)
                txtFolder.Text = fbd.SelectedPath;
        };

        async System.Threading.Tasks.Task ScanDuplicatesAsync()
        {
            string folder = txtFolder.Text.Trim();
            if (string.IsNullOrWhiteSpace(folder) || !System.IO.Directory.Exists(folder))
            {
                MessageBox.Show(Strings.T("Vui lòng chọn một thư mục hợp lệ.", "Please choose a valid folder."), "Duplicate File Finder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            btnScan.Enabled = false;
            btnDelete.Enabled = false;
            lblStatus.Text = Strings.T("Đang quét, vui lòng đợi...", "Scanning, please wait...");
            grid.Rows.Clear();
            BusyIndicator.Show();

            try
            {
                groups = await DuplicateFileFinderService.ScanAsync(new[] { folder });
                if (root.IsDisposed) return;
                PopulateGrid();
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    MessageBox.Show(Strings.T($"Lỗi khi quét: {ex.Message}", $"Scan error: {ex.Message}"), "Duplicate File Finder", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                BusyIndicator.Hide();
                if (!root.IsDisposed)
                {
                    btnScan.Enabled = true;
                    btnDelete.Enabled = true;
                }
            }
        }

        btnScan.Click += async (_, _) => await ScanDuplicatesAsync();

        btnOpenFolder.Click += (_, _) =>
        {
            if (grid.SelectedRows.Count == 0 || grid.SelectedRows[0].Tag is not string path) return;
            try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\""); } catch { }
        };

        btnDelete.Click += async (_, _) =>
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
                "Duplicate File Finder",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;

            btnDelete.Enabled = false;
            btnScan.Enabled = false;
            BusyIndicator.Show();
            bool shouldRescan = false;
            try
            {
                var (deleted, freed, failed) = await System.Threading.Tasks.Task.Run(() => DuplicateFileFinderService.DeleteFiles(toDelete));
                if (root.IsDisposed) return;

                AppDataService.WriteLog("DuplicateFiles", "Delete", $"{deleted} files, {FormatSize(freed)} freed, {failed} failed");
                MessageBox.Show(
                    Strings.T($"Đã xóa {deleted} file, giải phóng {FormatSize(freed)}. Thất bại: {failed}.", $"Deleted {deleted} files, freed {FormatSize(freed)}. Failed: {failed}."),
                    "Duplicate File Finder",
                    MessageBoxButtons.OK,
                    failed > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);

                shouldRescan = true;
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    MessageBox.Show(Strings.T($"Lỗi khi xóa file: {ex.Message}", $"Delete error: {ex.Message}"), "Duplicate File Finder", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                BusyIndicator.Hide();
                if (!root.IsDisposed)
                {
                    btnDelete.Enabled = true;
                    btnScan.Enabled = true;
                }
            }

            if (shouldRescan && !root.IsDisposed)
                await ScanDuplicatesAsync();
        };

        root.Controls.Add(card);
        root.Controls.Add(lblStatus);
        root.Controls.Add(toolbar);
        root.Controls.Add(folderBar);

        RequestScan = folder =>
        {
            if (root.IsDisposed) return;
            txtFolder.Text = folder;
            _ = ScanDuplicatesAsync();
        };

        return root;
    }
}
