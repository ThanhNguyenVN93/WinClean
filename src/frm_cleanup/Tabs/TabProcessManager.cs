using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabProcessManager
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var lastResults = new List<ProcessRowInfo>();

        var lblStatus = new Label
        {
            Dock = DockStyle.Top,
            Text = Strings.T(
                "Xem danh sách tiến trình đang chạy, % CPU và RAM đang dùng — kết thúc tiến trình bị treo hoặc chiếm nhiều tài nguyên. Cẩn thận với tiến trình hệ thống (đánh dấu ⚠️).",
                "View running processes with CPU% and memory usage — end a frozen or resource-heavy process. Be careful with system processes (marked ⚠️)."),
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            Height = 36,
            AutoEllipsis = true,
            Padding = new Padding(0, 4, 0, 8),
        };

        var txtSearch = new Guna2TextBox
        {
            Dock = DockStyle.Fill,
            PlaceholderText = Strings.T("Tìm theo tên tiến trình...", "Filter by process name..."),
            ForeColor = Theme.TitleText,
            FillColor = Theme.CardBg,
            BorderColor = Theme.CardBorder,
        };
        var btnRefresh = Button(Strings.T("🔄 Làm mới", "🔄 Refresh"), ButtonKind.Primary);
        var btnKill = Button(Strings.T("⛔ Kết thúc tiến trình", "⛔ End Process"), ButtonKind.Danger, enabled: false);

        var searchBar = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(0, 0, 0, 8) };
        btnRefresh.Dock = DockStyle.Right;
        var spacer1 = new Panel { Dock = DockStyle.Right, Width = 10 };
        searchBar.Controls.Add(txtSearch);
        searchBar.Controls.Add(spacer1);
        searchBar.Controls.Add(btnRefresh);

        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        toolbar.Controls.Add(btnKill);

        var lblBusy = new Label
        {
            Dock = DockStyle.Top,
            Text = Strings.T("⏳ Đang tải...", "⏳ Loading..."),
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            Height = 20,
            Visible = false,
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
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tên tiến trình", "Process Name"), ReadOnly = true, FillWeight = 24, SortMode = DataGridViewColumnSortMode.Programmatic });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "PID", ReadOnly = true, FillWeight = 8, SortMode = DataGridViewColumnSortMode.Programmatic });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "CPU %", ReadOnly = true, FillWeight = 10, SortMode = DataGridViewColumnSortMode.Programmatic });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Bộ nhớ", "Memory"), ReadOnly = true, FillWeight = 14, SortMode = DataGridViewColumnSortMode.Programmatic });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Đường dẫn", "Path"), ReadOnly = true, FillWeight = 44, SortMode = DataGridViewColumnSortMode.Programmatic });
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

        int sortColumnIndex = 4;
        bool sortAscending = false;

        IEnumerable<ProcessRowInfo> SortedResults()
        {
            Func<ProcessRowInfo, object> keySelector = sortColumnIndex switch
            {
                1 => p => p.Name,
                2 => p => p.Id,
                3 => p => p.CpuPercent,
                4 => p => p.WorkingSetBytes,
                5 => p => p.Path,
                _ => p => p.WorkingSetBytes,
            };
            return sortAscending ? lastResults.OrderBy(keySelector) : lastResults.OrderByDescending(keySelector);
        }

        void RenderGrid()
        {
            string filter = txtSearch.Text.Trim();
            grid.Rows.Clear();
            foreach (var p in SortedResults())
            {
                if (!string.IsNullOrEmpty(filter) && p.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                string name = p.IsCritical ? $"⚠️ {p.Name}" : p.Name;
                int idx = grid.Rows.Add(false, name, p.Id, p.CpuPercent.ToString("0.0"), $"{p.WorkingSetBytes / (1024 * 1024):N0} MB", p.Path);
                grid.Rows[idx].Tag = p;
            }
        }

        int loadToken = 0;
        async void LoadProcesses()
        {
            int myToken = ++loadToken;
            btnRefresh.Enabled = false;
            lblBusy.Visible = true;
            try
            {
                var result = await System.Threading.Tasks.Task.Run(ProcessManagerService.GetProcessesWithCpu);
                if (root.IsDisposed || myToken != loadToken) return;
                lastResults = result;
                RenderGrid();
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    MessageBox.Show(Strings.T($"Lỗi khi tải danh sách: {ex.Message}", $"Error loading process list: {ex.Message}"), "Process Manager", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!root.IsDisposed && myToken == loadToken)
                {
                    btnRefresh.Enabled = true;
                    lblBusy.Visible = false;
                }
            }
        }

        btnRefresh.Click += (_, _) => LoadProcesses();
        txtSearch.TextChanged += (_, _) => RenderGrid();

        grid.ColumnHeaderMouseClick += (_, e) =>
        {
            if (e.ColumnIndex == colCheck.Index) return;
            if (sortColumnIndex == e.ColumnIndex) sortAscending = !sortAscending;
            else { sortColumnIndex = e.ColumnIndex; sortAscending = false; }
            RenderGrid();
        };

        grid.CellValueChanged += (_, _) =>
        {
            btnKill.Enabled = grid.Rows.Cast<DataGridViewRow>().Any(r => r.Cells[0].Value is true);
        };
        grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };

        btnKill.Click += (_, _) =>
        {
            var toKill = grid.Rows.Cast<DataGridViewRow>()
                .Where(r => r.Cells[0].Value is true && r.Tag is ProcessRowInfo)
                .Select(r => (ProcessRowInfo)r.Tag!)
                .ToList();
            if (toKill.Count == 0) return;

            bool anyCritical = toKill.Any(p => p.IsCritical);
            string message = anyCritical
                ? Strings.T($"Trong {toKill.Count} tiến trình đã chọn có tiến trình HỆ THỐNG — kết thúc có thể khiến Windows không ổn định hoặc treo máy. Vẫn tiếp tục?",
                             $"Among the {toKill.Count} selected process(es), some are SYSTEM processes — ending them may make Windows unstable or crash. Continue anyway?")
                : Strings.T($"Kết thúc {toKill.Count} tiến trình đã chọn? Dữ liệu chưa lưu trong các tiến trình này sẽ mất.",
                             $"End {toKill.Count} selected process(es)? Unsaved data in them will be lost.");

            var confirm = MessageBox.Show(message, "Process Manager", MessageBoxButtons.YesNo,
                anyCritical ? MessageBoxIcon.Error : MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;

            int killed = 0;
            foreach (var p in toKill)
            {
                try { ProcessManagerService.KillProcess(p.Id); killed++; }
                catch { }
            }
            AppDataService.WriteLog("ProcessManager", "KillProcess", $"{killed}/{toKill.Count} processes ended");
            LoadProcesses();
        };

        root.Controls.Add(card);
        root.Controls.Add(lblBusy);
        root.Controls.Add(toolbar);
        root.Controls.Add(searchBar);
        root.Controls.Add(lblStatus);

        LoadProcesses();
        return root;
    }
}
