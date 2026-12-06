using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabStartup
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var entries = new List<StartupEntry>();

        var btnRefresh = Button(Strings.T("↻ Làm mới", "↻ Refresh"), ButtonKind.Primary);
        var btnToggle = Button(Strings.T("⏯ Bật / Tắt", "⏯ Enable / Disable"));
        var btnDelete = Button(Strings.T("✕ Xóa", "✕ Delete"), ButtonKind.Danger);

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 44,
            AutoSize = false,
            Padding = new Padding(0, 0, 0, 8)
        };
        toolbar.Controls.AddRange(new Control[] { btnRefresh, btnToggle, btnDelete });

        var lblStatus = SectionLabel(Strings.T("Quản lý các ứng dụng khởi động cùng Windows.", "Manage programs that run automatically on Windows startup."));

        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            BackgroundColor = Theme.CardBg,
            BorderStyle = BorderStyle.None,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            RowHeadersVisible = false,
            MultiSelect = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            Font = Theme.FontSmall
        };
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tên ứng dụng", "Name"), ReadOnly = true, FillWeight = 20 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Trạng thái", "Status"), ReadOnly = true, FillWeight = 12 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Mức ảnh hưởng", "Startup Impact"), ReadOnly = true, FillWeight = 13 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Nhà phát hành", "Publisher"), ReadOnly = true, FillWeight = 16 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Vị trí", "Location"), ReadOnly = true, FillWeight = 14 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Lệnh thực thi", "Command"), ReadOnly = true, FillWeight = 25 });
        grid.CellFormatting += (_, e) =>
        {
            if (e.ColumnIndex != 2 || e.RowIndex < 0) return;
            if (grid.Rows[e.RowIndex].Tag is not StartupEntry entry) return;
            if (e.CellStyle is null) return;
            e.CellStyle.ForeColor = entry.ImpactLevel switch
            {
                2 => Theme.Danger,
                1 => Theme.Warning,
                _ => Theme.Success
            };
        };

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
            entries = StartupManagerService.GetStartupEntries();
            grid.Rows.Clear();
            foreach (var e in entries)
            {
                string status = e.IsEnabled ? Strings.T("Đang bật", "Enabled") : Strings.T("Đã tắt", "Disabled");
                int idx = grid.Rows.Add(e.Name, status, e.Impact, e.Publisher, e.Location, e.Command);
                grid.Rows[idx].Tag = e;
            }
            lblStatus.Text = Strings.T($"Tìm thấy {entries.Count} mục khởi động.", $"Found {entries.Count} startup entries.");
        }

        RefreshList();

        btnRefresh.Click += (_, _) => RefreshList();

        btnToggle.Click += (_, _) =>
        {
            if (grid.SelectedRows.Count == 0 || grid.SelectedRows[0].Tag is not StartupEntry entry) return;
            if (entry.IsFolderItem)
            {
                MessageBox.Show(Strings.T("Mục trong thư mục Startup chỉ hỗ trợ Xóa.", "Startup folder items only support Delete."), "Startup Manager", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (StartupManagerService.SetEnabled(entry, !entry.IsEnabled))
            {
                AppDataService.WriteLog("Startup", entry.IsEnabled ? "Enable" : "Disable", entry.Name);
                RefreshList();
            }
            else
            {
                MessageBox.Show(Strings.T("Không thể thay đổi trạng thái (có thể cần quyền Admin).", "Failed to toggle (Administrator privileges may be required)."), "Startup Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };

        btnDelete.Click += (_, _) =>
        {
            if (grid.SelectedRows.Count == 0 || grid.SelectedRows[0].Tag is not StartupEntry entry) return;
            var confirm = MessageBox.Show(
                Strings.T($"Xóa '{entry.Name}' khỏi danh sách khởi động?", $"Remove '{entry.Name}' from startup?"),
                "Startup Manager",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;

            if (StartupManagerService.DeleteEntry(entry))
            {
                AppDataService.WriteLog("Startup", "Delete", $"{entry.Name} ({entry.Location})");
                RefreshList();
            }
            else
            {
                MessageBox.Show(Strings.T("Không thể xóa mục này (có thể cần quyền Admin).", "Failed to delete entry (Administrator privileges may be required)."), "Startup Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };

        var pageRegistry = new Panel { Dock = DockStyle.Fill, BackColor = Theme.MainBg, Visible = true };
        pageRegistry.Controls.Add(card);
        pageRegistry.Controls.Add(lblStatus);
        pageRegistry.Controls.Add(toolbar);

        var pageSchedule = BuildScheduleTab();
        pageSchedule.Visible = false;

        var tabBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 40,
            BackColor = Theme.MainBg,
            Padding = new Padding(0, 0, 0, 6)
        };
        var btnTabReg = Button(Strings.T("• Bằng Registry", "• By Registry"), ButtonKind.Primary);
        var btnTabSched = Button(Strings.T("• Bằng Schedule", "• By Schedule"));
        btnTabReg.Height = 32;
        btnTabSched.Height = 32;
        var activeFill = btnTabReg.FillColor;
        var inactiveFill = btnTabSched.FillColor;
        var activeFore = btnTabReg.ForeColor;
        var inactiveFore = btnTabSched.ForeColor;
        tabBar.Controls.AddRange(new Control[] { btnTabReg, btnTabSched });

        void SelectSubTab(bool showRegistry)
        {
            pageRegistry.Visible = showRegistry;
            pageSchedule.Visible = !showRegistry;
            btnTabReg.FillColor = showRegistry ? activeFill : inactiveFill;
            btnTabReg.ForeColor = showRegistry ? activeFore : inactiveFore;
            btnTabSched.FillColor = !showRegistry ? activeFill : inactiveFill;
            btnTabSched.ForeColor = !showRegistry ? activeFore : inactiveFore;
        }
        SelectSubTab(true);
        btnTabReg.Click += (_, _) => SelectSubTab(true);
        btnTabSched.Click += (_, _) => SelectSubTab(false);

        var contentHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.MainBg };
        contentHost.Controls.Add(pageRegistry);
        contentHost.Controls.Add(pageSchedule);

        root.Controls.Add(contentHost);
        root.Controls.Add(tabBar);
        return root;
    }

    private static Panel BuildScheduleTab()
    {
        var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.MainBg };

        var btnRefresh = Button(Strings.T("↻ Làm mới", "↻ Refresh"), ButtonKind.Primary);
        var btnToggle = Button(Strings.T("⏯ Bật / Tắt", "⏯ Enable / Disable"));

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 44,
            AutoSize = false,
            Padding = new Padding(0, 0, 0, 8)
        };
        toolbar.Controls.AddRange(new Control[] { btnRefresh, btnToggle });

        var lblStatus = SectionLabel(Strings.T(
            "Các tác vụ khởi động qua Task Scheduler (bao gồm WinClean tự khởi động).",
            "Startup tasks managed via Task Scheduler (including WinClean auto-start)."));

        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            BackgroundColor = Theme.CardBg,
            BorderStyle = BorderStyle.None,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            RowHeadersVisible = false,
            MultiSelect = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            Font = Theme.FontSmall
        };
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tên tác vụ", "Task Name"), ReadOnly = true, FillWeight = 26 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Trạng thái", "Status"), ReadOnly = true, FillWeight = 12 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Đường dẫn", "Path"), ReadOnly = true, FillWeight = 34 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tác giả", "Author"), ReadOnly = true, FillWeight = 28 });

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

        async System.Threading.Tasks.Task RefreshAsync()
        {
            btnRefresh.Enabled = false;
            lblStatus.Text = Strings.T("Đang tải tác vụ Task Scheduler...", "Loading Task Scheduler tasks...");
            try
            {
                var all = await ScheduledTaskService.GetTasksAsync();
                if (page.IsDisposed) return;
                var filtered = all
                    .FindAll(t => !t.Path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase)
                               || t.Name.Contains("WinClean", StringComparison.OrdinalIgnoreCase));
                grid.Rows.Clear();
                foreach (var t in filtered)
                {
                    string status = t.Enabled ? Strings.T("Đang bật", "Enabled") : Strings.T("Đã tắt", "Disabled");
                    int idx = grid.Rows.Add(t.Name, status, t.Path, t.Author);
                    grid.Rows[idx].Tag = t;
                }
                lblStatus.Text = Strings.T($"Tìm thấy {filtered.Count} tác vụ ngoài hệ thống.", $"Found {filtered.Count} non-system tasks.");
            }
            finally
            {
                if (!btnRefresh.IsDisposed) btnRefresh.Enabled = true;
            }
        }

        page.VisibleChanged += async (_, _) =>
        {
            if (page.Visible && grid.Rows.Count == 0)
                await RefreshAsync();
        };
        btnRefresh.Click += async (_, _) => await RefreshAsync();

        btnToggle.Click += async (_, _) =>
        {
            if (grid.SelectedRows.Count == 0 || grid.SelectedRows[0].Tag is not ScheduledTaskItem task) return;
            bool next = !task.Enabled;
            if (await ScheduledTaskService.SetEnabledAsync(task.Path, next))
            {
                AppDataService.WriteLog("Startup", next ? "EnableSchedule" : "DisableSchedule", task.Path);
                await RefreshAsync();
            }
            else
            {
                MessageBox.Show(Strings.T("Không thể thay đổi trạng thái tác vụ (có thể cần quyền Admin).", "Failed to toggle task (Administrator privileges may be required)."), "Startup Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };

        page.Controls.Add(card);
        page.Controls.Add(lblStatus);
        page.Controls.Add(toolbar);
        return page;
    }
}
