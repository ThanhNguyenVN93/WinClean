using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabRestore
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };

        var btnRestore = Button(Strings.T("↩️ Khôi phục mục đã chọn", "↩️ Restore Selected"), ButtonKind.Primary);
        var btnDelete = Button(Strings.T("🗑 Xóa bản sao lưu", "🗑 Delete Backup"), ButtonKind.Danger);
        var btnRefresh = Button(Strings.T("🔄 Làm mới", "🔄 Refresh"));
        var btnOpenFolder = Button(Strings.T("📂 Mở thư mục sao lưu", "📂 Open Backups Folder"));

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 44,
            AutoSize = false,
            Padding = new Padding(0, 0, 0, 8)
        };
        toolbar.Controls.AddRange(new Control[] { btnRestore, btnDelete, btnRefresh, btnOpenFolder });

        var lblInfo = SectionLabel(Strings.T("Trung tâm khôi phục — khôi phục các bản sao lưu Registry trước khi dọn.", "Restore Center — restore Registry backups made before cleaning."));

        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            BackgroundColor = Theme.CardBg,
            BorderStyle = BorderStyle.None,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            Font = Theme.FontSmall
        };
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("File sao lưu", "Backup File"), ReadOnly = true, FillWeight = 45 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Ngày", "Date"), ReadOnly = true, FillWeight = 30 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Dung lượng", "Size"), ReadOnly = true, FillWeight = 25 });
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

        void RefreshList()
        {
            grid.Rows.Clear();
            string dir = RegistryCleanerService.BackupDirectory;
            if (!Directory.Exists(dir)) return;

            try
            {
                var files = new DirectoryInfo(dir)
                    .GetFiles("*.reg")
                    .OrderByDescending(f => f.CreationTimeUtc);
                foreach (var f in files)
                {
                    int rowIdx = grid.Rows.Add(f.Name, f.CreationTime.ToString("yyyy-MM-dd HH:mm:ss"), $"{f.Length / 1024.0:F1} KB");
                    grid.Rows[rowIdx].Tag = f.FullName;
                }
            }
            catch { }
        }

        RefreshList();
        root.VisibleChanged += (_, _) =>
        {
            if (root.Visible) RefreshList();
        };

        btnRefresh.Click += (_, _) => RefreshList();
        btnOpenFolder.Click += (_, _) => OpenFolderInExplorer(RegistryCleanerService.BackupDirectory);

        btnRestore.Click += async (_, _) =>
        {
            if (grid.SelectedRows.Count == 0) return;
            if (grid.SelectedRows[0].Tag is not string fullPath || !File.Exists(fullPath)) return;

            string fileName = Path.GetFileName(fullPath);
            btnRestore.Enabled = false;
            btnDelete.Enabled = false;
            btnRefresh.Enabled = false;
            try
            {
                bool ok = await RegistryCleanerService.ImportBackupFileAsync(fullPath);
                if (root.IsDisposed) return;

                if (ok)
                {
                    AppDataService.WriteLog("Restore", "Import", $"Restored from {fileName}");
                    MessageBox.Show(Strings.T($"Đã khôi phục từ {fileName}.", $"Restored from {fileName}."), "Restore Center", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    MessageBox.Show(Strings.T("Không thể khôi phục (có thể cần quyền Admin).", "Could not restore (Admin rights may be required)."), "Restore Center", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    MessageBox.Show(Strings.T($"Lỗi khi khôi phục: {ex.Message}", $"Error while restoring: {ex.Message}"), "Restore Center", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!root.IsDisposed)
                {
                    btnRestore.Enabled = true;
                    btnDelete.Enabled = true;
                    btnRefresh.Enabled = true;
                }
            }
        };

        btnDelete.Click += (_, _) =>
        {
            if (grid.SelectedRows.Count == 0) return;
            if (grid.SelectedRows[0].Tag is not string fullPath || !File.Exists(fullPath)) return;

            string fileName = Path.GetFileName(fullPath);
            if (MessageBox.Show(Strings.T($"Xóa file backup '{fileName}'?", $"Delete backup file '{fileName}'?"), "Restore Center", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            try
            {
                File.Delete(fullPath);
                RefreshList();
            }
            catch (Exception ex)
            {
                MessageBox.Show(Strings.T($"Không thể xóa backup: {ex.Message}", $"Could not delete backup: {ex.Message}"), "Restore Center", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        root.Controls.Add(card);
        root.Controls.Add(lblInfo);
        root.Controls.Add(toolbar);
        return root;
    }
}
