using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabEmptyFolderFinder
{
    public static Action<string>? RequestScan;

    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var lastResults = new List<EmptyFolderInfo>();
        CancellationTokenSource? cts = null;
        root.Disposed += (_, _) => { try { cts?.Cancel(); cts?.Dispose(); cts = null; } catch { } };

        var lblStatus = new Label
        {
            Dock = DockStyle.Top,
            Text = Strings.T(
                "Quét một thư mục để tìm các thư mục con rỗng (không chứa file nào, kể cả lồng nhiều cấp) rồi xóa cho gọn.",
                "Scan a folder to find empty subfolders (containing no files, even nested) and delete them to tidy up."),
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            Height = 36,
            AutoEllipsis = true,
            Padding = new Padding(0, 4, 0, 8),
        };

        var txtPath = new Guna2TextBox
        {
            Dock = DockStyle.Fill,
            PlaceholderText = Strings.T("Dán đường dẫn thư mục hoặc bấm Chọn...", "Paste a folder path or click Browse..."),
            ForeColor = Theme.TitleText,
            FillColor = Theme.CardBg,
            BorderColor = Theme.CardBorder,
        };
        var btnBrowse = Button(Strings.T("📁 Chọn thư mục", "📁 Pick Folder"));
        var pathBar = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(0, 0, 0, 8) };
        btnBrowse.Dock = DockStyle.Right;
        var spacer1 = new Panel { Dock = DockStyle.Right, Width = 10 };
        pathBar.Controls.Add(txtPath);
        pathBar.Controls.Add(spacer1);
        pathBar.Controls.Add(btnBrowse);

        var btnScan = Button(Strings.T("🔍 Quét", "🔍 Scan"), ButtonKind.Primary);
        var btnStop = Button(Strings.T("⛔ Dừng", "⛔ Stop"), ButtonKind.Danger, enabled: false);
        var btnDeleteSelected = Button(Strings.T("🗑️ Xóa đã chọn", "🗑️ Delete Selected"), ButtonKind.Danger, enabled: false);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        toolbar.Controls.AddRange(new Control[] { btnScan, btnStop, btnDeleteSelected });

        var lblResult = new Label
        {
            Dock = DockStyle.Top,
            Text = "",
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            Height = 20,
        };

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
            Font = Theme.FontSmall,
        };
        var colCheck = new DataGridViewCheckBoxColumn { HeaderText = "", FillWeight = 6, Resizable = DataGridViewTriState.False };
        grid.Columns.Add(colCheck);
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Đường dẫn thư mục", "Folder Path"), ReadOnly = true, FillWeight = 74, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Sửa đổi lần cuối", "Last Modified"), ReadOnly = true, FillWeight = 20, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.DataError += (_, e) => e.ThrowException = false;

        var card = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(6),
        };
        card.Controls.Add(grid);

        void PopulateGrid()
        {
            grid.Rows.Clear();
            foreach (var f in lastResults)
            {
                int idx = grid.Rows.Add(false, f.Path, f.LastModified.ToString("yyyy-MM-dd HH:mm"));
                grid.Rows[idx].Tag = f;
            }
            btnDeleteSelected.Enabled = lastResults.Count > 0;
        }

        btnBrowse.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { Description = Strings.T("Chọn thư mục để quét", "Pick a folder to scan") };
            if (fbd.ShowDialog(root.FindForm()) == DialogResult.OK)
                txtPath.Text = fbd.SelectedPath;
        };

        btnScan.Click += async (_, _) =>
        {
            string path = txtPath.Text.Trim();
            if (string.IsNullOrWhiteSpace(path) || !System.IO.Directory.Exists(path))
            {
                MessageBox.Show(Strings.T("Vui lòng chọn một thư mục hợp lệ.", "Please pick a valid folder."), "Empty Folder Finder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            btnScan.Enabled = false;
            btnStop.Enabled = true;
            btnDeleteSelected.Enabled = false;
            grid.Rows.Clear();
            lblResult.Text = Strings.T("Đang quét...", "Scanning...");
            cts?.Cancel();
            cts?.Dispose();
            var myCts = new CancellationTokenSource();
            cts = myCts;
            BusyIndicator.Show();

            try
            {
                lastResults = await Task.Run(() => EmptyFolderFinderService.FindEmptyFolders(path, myCts.Token));
                if (root.IsDisposed || cts != myCts) return;

                PopulateGrid();
                lblResult.Text = lastResults.Count == 0
                    ? Strings.T("Không tìm thấy thư mục rỗng nào.", "No empty folders found.")
                    : Strings.T($"Tìm thấy {lastResults.Count} thư mục rỗng.", $"Found {lastResults.Count} empty folder(s).");
            }
            catch (OperationCanceledException)
            {
                if (!root.IsDisposed && cts == myCts)
                    lblResult.Text = Strings.T("Đã dừng quét.", "Scan stopped.");
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed && cts == myCts)
                    MessageBox.Show(Strings.T($"Lỗi khi quét: {ex.Message}", $"Error scanning: {ex.Message}"), "Empty Folder Finder", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                BusyIndicator.Hide();
                if (cts == myCts) cts = null;
                myCts.Dispose();
                if (!root.IsDisposed)
                {
                    btnScan.Enabled = true;
                    btnStop.Enabled = false;
                    btnDeleteSelected.Enabled = lastResults.Count > 0;
                }
            }
        };

        btnStop.Click += (_, _) => cts?.Cancel();

        RequestScan = path =>
        {
            if (root.IsDisposed || string.IsNullOrWhiteSpace(path)) return;
            if (System.IO.Directory.Exists(path))
            {
                txtPath.Text = path;
                btnScan.PerformClick();
            }
        };

        btnDeleteSelected.Click += async (_, _) =>
        {
            var toDelete = grid.Rows.Cast<DataGridViewRow>()
                .Where(r => r.Cells[0].Value is true && r.Tag is EmptyFolderInfo)
                .Select(r => (EmptyFolderInfo)r.Tag!)
                .ToList();
            if (toDelete.Count == 0) return;

            var confirm = MessageBox.Show(
                Strings.T($"Xóa {toDelete.Count} thư mục rỗng đã chọn? Không thể hoàn tác.", $"Delete {toDelete.Count} selected empty folder(s)? This cannot be undone."),
                "Empty Folder Finder", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;

            btnDeleteSelected.Enabled = false;
            btnScan.Enabled = false;
            BusyIndicator.Show();
            try
            {
                var deletedSet = await Task.Run(() =>
                {
                    var removed = new HashSet<EmptyFolderInfo>();
                    foreach (var f in toDelete)
                    {
                        try { EmptyFolderFinderService.DeleteFolder(f.Path); removed.Add(f); }
                        catch { }
                    }
                    return removed;
                });
                if (root.IsDisposed) return;

                lastResults.RemoveAll(x => deletedSet.Contains(x));
                PopulateGrid();
                lblResult.Text = Strings.T($"Đã xóa {deletedSet.Count}/{toDelete.Count} thư mục.", $"Deleted {deletedSet.Count}/{toDelete.Count} folder(s).");
                AppDataService.WriteLog("EmptyFolderFinder", "DeleteFolders", $"{deletedSet.Count}/{toDelete.Count} folders deleted under \"{txtPath.Text}\"");
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    MessageBox.Show(Strings.T($"Lỗi khi xóa thư mục: {ex.Message}", $"Error deleting folders: {ex.Message}"), "Empty Folder Finder", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                BusyIndicator.Hide();
                if (!root.IsDisposed)
                {
                    btnDeleteSelected.Enabled = lastResults.Count > 0;
                    btnScan.Enabled = true;
                }
            }
        };

        root.Controls.Add(card);
        root.Controls.Add(lblResult);
        root.Controls.Add(toolbar);
        root.Controls.Add(pathBar);
        root.Controls.Add(lblStatus);
        return root;
    }
}
