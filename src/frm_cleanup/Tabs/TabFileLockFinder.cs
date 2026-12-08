using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabFileLockFinder
{
    public static Action<string>? RequestCheckTarget;

    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var lastResults = new List<LockingProcessInfo>();

        var txtPath = new Guna2TextBox
        {
            Dock = DockStyle.Fill,
            PlaceholderText = Strings.T("Dán đường dẫn file/thư mục hoặc bấm Chọn...", "Paste a file/folder path or click Browse..."),
            ForeColor = Theme.TitleText,
            FillColor = Theme.CardBg,
            BorderColor = Theme.CardBorder,
        };
        var btnBrowseFile = Button(Strings.T("📄 Chọn file", "📄 Pick File"));
        var btnBrowseFolder = Button(Strings.T("📁 Chọn thư mục", "📁 Pick Folder"));

        var pathBar = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(0, 0, 0, 8) };
        btnBrowseFile.Dock = DockStyle.Right;
        btnBrowseFolder.Dock = DockStyle.Right;
        var spacer1 = new Panel { Dock = DockStyle.Right, Width = 10 };
        var spacer2 = new Panel { Dock = DockStyle.Right, Width = 10 };
        pathBar.Controls.Add(txtPath);
        pathBar.Controls.Add(spacer1);
        pathBar.Controls.Add(btnBrowseFolder);
        pathBar.Controls.Add(spacer2);
        pathBar.Controls.Add(btnBrowseFile);

        var btnFind = Button(Strings.T("🔍 Tìm tiến trình đang khóa", "🔍 Find Locking Processes"), ButtonKind.Primary);
        var btnCloseSelected = Button(Strings.T("⛔ Đóng tiến trình đã chọn", "⛔ Close Selected"), ButtonKind.Danger, enabled: false);

        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        toolbar.Controls.AddRange(new Control[] { btnFind, btnCloseSelected });

        RequestCheckTarget = path =>
        {
            if (root.IsDisposed || string.IsNullOrWhiteSpace(path)) return;
            if (System.IO.File.Exists(path) || System.IO.Directory.Exists(path))
            {
                txtPath.Text = path;
                btnFind.PerformClick();
            }
        };

        var lblStatus = new Label
        {
            Dock = DockStyle.Top,
            Text = Strings.T(
                "Nhập đường dẫn file hoặc thư mục đang không xóa/không mở được, rồi bấm Tìm để xem tiến trình nào đang giữ nó — giống LockHunter/IObit Unlocker.",
                "Enter the path of a file or folder you can't delete/open, then click Find to see which process is holding it — similar to LockHunter/IObit Unlocker."),
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            Height = 36,
            AutoEllipsis = true,
            Padding = new Padding(0, 6, 0, 8),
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
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "PID", ReadOnly = true, FillWeight = 10 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tên tiến trình", "Process Name"), ReadOnly = true, FillWeight = 24 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Đường dẫn chương trình", "Executable Path"), ReadOnly = true, FillWeight = 60 });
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
            foreach (var p in lastResults)
            {
                int idx = grid.Rows.Add(false, p.Pid, p.ProcessName, string.IsNullOrEmpty(p.ExePath) ? Strings.T("(không đọc được — có thể là tiến trình hệ thống)", "(unreadable — possibly a system process)") : p.ExePath);
                grid.Rows[idx].Tag = p;
            }
            btnCloseSelected.Enabled = lastResults.Count > 0;
        }

        btnBrowseFile.Click += (_, _) =>
        {
            using var ofd = new OpenFileDialog { Title = Strings.T("Chọn file", "Pick a file") };
            if (ofd.ShowDialog(root.FindForm()) == DialogResult.OK)
                txtPath.Text = ofd.FileName;
        };

        btnBrowseFolder.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { Description = Strings.T("Chọn thư mục", "Pick a folder") };
            if (fbd.ShowDialog(root.FindForm()) == DialogResult.OK)
                txtPath.Text = fbd.SelectedPath;
        };

        async System.Threading.Tasks.Task FindLockingProcessesAsync()
        {
            string path = txtPath.Text.Trim();
            if (string.IsNullOrWhiteSpace(path) || (!File.Exists(path) && !Directory.Exists(path)))
            {
                MessageBox.Show(Strings.T("Vui lòng nhập đường dẫn file hoặc thư mục hợp lệ.", "Please enter a valid file or folder path."), "File Lock Finder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            btnFind.Enabled = false;
            btnCloseSelected.Enabled = false;
            grid.Rows.Clear();
            lblStatus.Text = Strings.T("Đang kiểm tra...", "Checking...");
            BusyIndicator.Show();

            try
            {
                lastResults = await System.Threading.Tasks.Task.Run(() => FileLockService.FindLockingProcesses(path));
                if (root.IsDisposed) return;

                PopulateGrid();
                lblStatus.Text = lastResults.Count == 0
                    ? Strings.T("Không có tiến trình nào đang khóa mục này — có thể xóa/di chuyển bình thường.", "No process is locking this item — it should be safe to delete/move.")
                    : Strings.T($"Tìm thấy {lastResults.Count} tiến trình đang giữ mục này. Chọn rồi bấm Đóng tiến trình để giải phóng.", $"Found {lastResults.Count} process(es) holding this item. Select and click Close to release it.");
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    MessageBox.Show(Strings.T($"Lỗi khi kiểm tra: {ex.Message}", $"Error checking: {ex.Message}"), "File Lock Finder", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                BusyIndicator.Hide();
                if (!root.IsDisposed)
                {
                    btnFind.Enabled = true;
                    btnCloseSelected.Enabled = lastResults.Count > 0;
                }
            }
        }

        btnFind.Click += async (_, _) => await FindLockingProcessesAsync();

        btnCloseSelected.Click += async (_, _) =>
        {
            var toClose = new List<LockingProcessInfo>();
            foreach (DataGridViewRow row in grid.Rows)
                if (row.Cells[0].Value is true && row.Tag is LockingProcessInfo info)
                    toClose.Add(info);
            if (toClose.Count == 0) return;

            var confirm = MessageBox.Show(
                Strings.T($"Đóng {toClose.Count} tiến trình đã chọn? Dữ liệu chưa lưu trong các tiến trình này sẽ mất.", $"Close {toClose.Count} selected process(es)? Unsaved data in them will be lost."),
                "File Lock Finder", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;

            btnCloseSelected.Enabled = false;
            btnFind.Enabled = false;
            BusyIndicator.Show();
            bool shouldRefresh = false;
            try
            {
                int closed = await System.Threading.Tasks.Task.Run(() =>
                {
                    int count = 0;
                    foreach (var info in toClose)
                        if (FileLockService.TryCloseProcess(info.Pid)) count++;
                    return count;
                });
                if (root.IsDisposed) return;

                AppDataService.WriteLog("FileLockFinder", "CloseProcess", $"{closed}/{toClose.Count} processes closed for \"{txtPath.Text}\"");
                shouldRefresh = true;
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    MessageBox.Show(Strings.T($"Lỗi khi đóng tiến trình: {ex.Message}", $"Error closing process: {ex.Message}"), "File Lock Finder", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                BusyIndicator.Hide();
                if (!root.IsDisposed)
                {
                    btnCloseSelected.Enabled = lastResults.Count > 0;
                    btnFind.Enabled = true;
                }
            }

            if (shouldRefresh && !root.IsDisposed)
                await FindLockingProcessesAsync();
        };

        root.Controls.Add(card);
        root.Controls.Add(lblStatus);
        root.Controls.Add(toolbar);
        root.Controls.Add(pathBar);
        return root;
    }
}
