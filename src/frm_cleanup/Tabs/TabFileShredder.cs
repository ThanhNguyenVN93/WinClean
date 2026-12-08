using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabFileShredder
{
    public static Action<string>? RequestAddTarget;

    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var items = new List<string>();
        CancellationTokenSource? cts = null;

        var lblWarning = new Label
        {
            Dock = DockStyle.Top,
            Text = Strings.T(
                "⚠️ CẢNH BÁO: File/thư mục bị xóa bằng công cụ này sẽ bị ghi đè bằng dữ liệu ngẫu nhiên nhiều lần rồi xóa — KHÔNG THỂ khôi phục bằng bất kỳ công cụ phục hồi dữ liệu nào, kể cả Thùng rác. Hãy chắc chắn trước khi tiếp tục.",
                "⚠️ WARNING: Files/folders deleted with this tool are overwritten with random data multiple times then deleted — they CANNOT be recovered by any data-recovery tool, not even the Recycle Bin. Be sure before continuing."),
            Font = Theme.FontBase,
            ForeColor = Theme.Danger,
            AutoSize = false,
            Height = 54,
            AutoEllipsis = false,
            Padding = new Padding(0, 4, 0, 8),
        };

        var btnAddFile = Button(Strings.T("📄 Thêm file", "📄 Add File"));
        var btnAddFolder = Button(Strings.T("📁 Thêm thư mục", "📁 Add Folder"));
        var btnRemoveSelected = Button(Strings.T("✖ Bỏ khỏi danh sách", "✖ Remove"));
        var addBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        addBar.Controls.AddRange(new Control[] { btnAddFile, btnAddFolder, btnRemoveSelected });

        var cmbPasses = new Guna2ComboBox
        {
            Width = 260,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FillColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            BorderColor = Theme.CardBorder,
        };
        cmbPasses.ItemsAppearance.BackColor = Theme.CardBg;
        cmbPasses.ItemsAppearance.ForeColor = Theme.TitleText;
        cmbPasses.ItemsAppearance.SelectedBackColor = Theme.Primary;
        cmbPasses.Items.AddRange(new object[]
        {
            Strings.T("1 lần ghi đè (nhanh)", "1 pass (fast)"),
            Strings.T("3 lần ghi đè (khuyến nghị)", "3 passes (recommended)"),
            Strings.T("7 lần ghi đè (kỹ nhất, chậm)", "7 passes (most thorough, slow)"),
        });
        cmbPasses.SelectedIndex = 1;

        var chkConfirmUnderstand = new CheckBox
        {
            Text = Strings.T("Tôi hiểu việc xóa này là vĩnh viễn và không thể khôi phục", "I understand this deletion is permanent and cannot be undone"),
            AutoSize = true,
            Font = Theme.FontSmall,
            ForeColor = Theme.Danger,
            Margin = new Padding(0, 6, 0, 0),
        };

        var btnStart = Button(Strings.T("🔥 Xóa vĩnh viễn", "🔥 Shred Permanently"), ButtonKind.Danger, enabled: false);
        var btnStop = Button(Strings.T("⛔ Dừng", "⛔ Stop"), ButtonKind.Danger, enabled: false);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        toolbar.Controls.AddRange(new Control[] { cmbPasses, btnStart, btnStop });

        var optionsPanel = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        optionsPanel.Controls.Add(chkConfirmUnderstand);

        var grid = new DataGridView
        {
            Dock = DockStyle.Top,
            Height = 160,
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
        var colCheck = new DataGridViewCheckBoxColumn { HeaderText = "", FillWeight = 8, Resizable = DataGridViewTriState.False };
        grid.Columns.Add(colCheck);
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Đường dẫn", "Path"), ReadOnly = true, FillWeight = 72, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Loại", "Type"), ReadOnly = true, FillWeight = 20, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.DataError += (_, e) => e.ThrowException = false;

        var gridCard = new Guna2Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(6),
        };
        gridCard.Controls.Add(grid);

        var txtLog = new Guna2TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            Font = Theme.FontSmall,
            ScrollBars = ScrollBars.Vertical,
            FillColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            BorderColor = Theme.CardBorder,
        };
        var logCard = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(6),
        };
        logCard.Controls.Add(txtLog);

        void RefreshGrid()
        {
            grid.Rows.Clear();
            foreach (var path in items)
            {
                bool isDir = Directory.Exists(path);
                int idx = grid.Rows.Add(false, path, isDir ? Strings.T("Thư mục", "Folder") : Strings.T("File", "File"));
                grid.Rows[idx].Tag = path;
            }
        }

        void UpdateStartEnabled()
        {
            btnStart.Enabled = items.Count > 0 && chkConfirmUnderstand.Checked;
        }

        RequestAddTarget = path =>
        {
            if (root.IsDisposed || string.IsNullOrWhiteSpace(path)) return;
            if (File.Exists(path) || Directory.Exists(path))
            {
                if (!items.Contains(path)) items.Add(path);
                RefreshGrid();
                UpdateStartEnabled();
            }
        };

        chkConfirmUnderstand.CheckedChanged += (_, _) => UpdateStartEnabled();

        btnAddFile.Click += (_, _) =>
        {
            using var ofd = new OpenFileDialog { Title = Strings.T("Chọn file để xóa vĩnh viễn", "Pick file(s) to shred"), Multiselect = true };
            if (ofd.ShowDialog(root.FindForm()) == DialogResult.OK)
            {
                foreach (var f in ofd.FileNames)
                    if (!items.Contains(f)) items.Add(f);
                RefreshGrid();
                UpdateStartEnabled();
            }
        };

        btnAddFolder.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { Description = Strings.T("Chọn thư mục để xóa vĩnh viễn", "Pick a folder to shred") };
            if (fbd.ShowDialog(root.FindForm()) == DialogResult.OK)
            {
                if (!items.Contains(fbd.SelectedPath)) items.Add(fbd.SelectedPath);
                RefreshGrid();
                UpdateStartEnabled();
            }
        };

        btnRemoveSelected.Click += (_, _) =>
        {
            var toRemove = grid.Rows.Cast<DataGridViewRow>()
                .Where(r => r.Cells[0].Value is true && r.Tag is string)
                .Select(r => (string)r.Tag!)
                .ToList();
            foreach (var path in toRemove) items.Remove(path);
            RefreshGrid();
            UpdateStartEnabled();
        };

        void AppendLog(string line)
        {
            if (txtLog.IsDisposed) return;
            txtLog.AppendText(line + Environment.NewLine);
        }

        btnStart.Click += async (_, _) =>
        {
            if (items.Count == 0) return;

            var confirm1 = MessageBox.Show(
                Strings.T($"Bạn chắc chắn muốn XÓA VĨNH VIỄN {items.Count} mục đã liệt kê? Hành động này KHÔNG THỂ hoàn tác.",
                           $"Are you sure you want to PERMANENTLY SHRED {items.Count} listed item(s)? This action CANNOT be undone."),
                Strings.T("Xác nhận xóa vĩnh viễn", "Confirm Permanent Shred"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm1 != DialogResult.Yes) return;

            var confirm2 = MessageBox.Show(
                Strings.T("Xác nhận lần cuối: dữ liệu sẽ bị ghi đè và xóa hoàn toàn, không có cách nào lấy lại. Tiếp tục?",
                           "Final confirmation: the data will be overwritten and permanently erased, with no way to get it back. Continue?"),
                Strings.T("Xác nhận lần cuối", "Final Confirmation"), MessageBoxButtons.YesNo, MessageBoxIcon.Error);
            if (confirm2 != DialogResult.Yes) return;

            int passes = cmbPasses.SelectedIndex switch { 0 => 1, 2 => 7, _ => 3 };

            btnStart.Enabled = false;
            btnStop.Enabled = true;
            btnAddFile.Enabled = false;
            btnAddFolder.Enabled = false;
            btnRemoveSelected.Enabled = false;
            txtLog.Clear();
            cts = new CancellationTokenSource();

            var toShred = items.ToList();
            int done = 0, failed = 0;

            foreach (var path in toShred)
            {
                if (cts.IsCancellationRequested) break;
                AppendLog($"=== {path} ===");
                try
                {
                    await Task.Run(() =>
                    {
                        if (Directory.Exists(path))
                            FileShredderService.ShredFolder(path, passes, line => { if (!root.IsDisposed) root.BeginInvoke(() => AppendLog(line)); }, cts.Token);
                        else if (File.Exists(path))
                            FileShredderService.ShredFile(path, passes, line => { if (!root.IsDisposed) root.BeginInvoke(() => AppendLog(line)); }, cts.Token);
                    });
                    done++;
                    AppendLog(Strings.T("  => Đã xóa vĩnh viễn.", "  => Permanently shredded."));
                }
                catch (OperationCanceledException)
                {
                    AppendLog(Strings.T("  => Đã dừng.", "  => Stopped."));
                    break;
                }
                catch (Exception ex)
                {
                    failed++;
                    AppendLog($"  => {Strings.T("Lỗi", "Error")}: {ex.Message}");
                }

                if (root.IsDisposed) return;
                items.Remove(path);
            }

            if (root.IsDisposed) return;

            RefreshGrid();
            AppDataService.WriteLog("FileShredder", "Shred", $"{done} shredded, {failed} failed, passes={passes}");
            AppendLog($"--- {Strings.T("Hoàn tất", "Done")}: {done} {Strings.T("thành công", "succeeded")}, {failed} {Strings.T("lỗi", "failed")} ---");

            btnStart.Enabled = false;
            btnStop.Enabled = false;
            btnAddFile.Enabled = true;
            btnAddFolder.Enabled = true;
            btnRemoveSelected.Enabled = true;
            UpdateStartEnabled();
        };

        btnStop.Click += (_, _) => cts?.Cancel();

        root.Controls.Add(logCard);
        root.Controls.Add(gridCard);
        root.Controls.Add(toolbar);
        root.Controls.Add(optionsPanel);
        root.Controls.Add(addBar);
        root.Controls.Add(lblWarning);
        return root;
    }
}
