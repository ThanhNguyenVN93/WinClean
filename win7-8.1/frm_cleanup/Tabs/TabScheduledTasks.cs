using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabScheduledTasks
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var tasks = new List<ScheduledTaskItem>();

        var btnRefresh = Button(Strings.T("🔄 Làm mới", "🔄 Refresh"), ButtonKind.Primary);
        var btnEnable = Button(Strings.T("✅ Bật", "✅ Enable"));
        var btnDisable = Button(Strings.T("🚫 Tắt", "🚫 Disable"), ButtonKind.Danger);
        var btnRun = Button(Strings.T("▶ Chạy ngay", "▶ Run now"));
        var btnApplySafe = Button(Strings.T("✨ Tắt danh sách an toàn", "✨ Disable Safe List"), ButtonKind.Success);

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Padding = new Padding(0, 0, 0, 8)
        };
        toolbar.Controls.AddRange(new Control[] { btnRefresh, btnEnable, btnDisable, btnRun, btnApplySafe });

        var lblStatus = SectionLabel(Strings.T(
            "Quản lý Task Scheduler. 🟢 An toàn: task cập nhật/nền của ứng dụng bên thứ ba. 🔴 Hệ thống: không nên tắt.",
            "Manage Task Scheduler. 🟢 Safe: third-party app update/background tasks. 🔴 System: do not disable."));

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
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Rủi ro", "Risk"), ReadOnly = true, FillWeight = 10 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tên task", "Task Name"), ReadOnly = true, FillWeight = 24 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Trạng thái", "Status"), ReadOnly = true, FillWeight = 12 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Lịch chạy", "Schedule"), ReadOnly = true, FillWeight = 14 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Khuyến nghị", "Recommendation"), ReadOnly = true, FillWeight = 40 });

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

        string RiskLabel(TaskRisk r) => r switch
        {
            TaskRisk.Safe => Strings.T("🟢 An toàn", "🟢 Safe"),
            TaskRisk.Caution => Strings.T("🔴 Hệ thống", "🔴 System"),
            _ => Strings.T("⚪ Không rõ", "⚪ Unknown"),
        };

        void PopulateGrid()
        {
            grid.Rows.Clear();
            foreach (var t in tasks)
            {
                int idx = grid.Rows.Add(RiskLabel(t.Risk), t.Name, t.Status, t.Trigger, t.Recommendation);
                grid.Rows[idx].Tag = t;
            }
        }

        async void RefreshList()
        {
            btnRefresh.Enabled = false;
            lblStatus.Text = Strings.T("Đang tải danh sách task...", "Loading scheduled tasks...");
            tasks = await ScheduledTaskService.GetTasksAsync();
            if (root.IsDisposed) return;
            PopulateGrid();
            int safeCount = tasks.Count(t => t.Risk == TaskRisk.Safe && t.Enabled);
            lblStatus.Text = Strings.T(
                $"Tìm thấy {tasks.Count} task, trong đó {safeCount} mục có thể tắt an toàn.",
                $"Found {tasks.Count} tasks, {safeCount} of which are safe to disable.");
            btnRefresh.Enabled = true;
        }

        List<ScheduledTaskItem> SelectedTasks() =>
            grid.SelectedRows.Cast<DataGridViewRow>()
                .Select(r => r.Tag as ScheduledTaskItem)
                .Where(t => t != null)
                .Select(t => t!)
                .ToList();

        btnRefresh.Click += (_, _) => RefreshList();

        btnEnable.Click += async (_, _) =>
        {
            var sel = SelectedTasks();
            if (sel.Count == 0) return;
            foreach (var t in sel)
            {
                if (await ScheduledTaskService.SetEnabledAsync(t.Path, true))
                    AppDataService.WriteLog("ScheduledTasks", "Enable", t.Path);
            }
            RefreshList();
        };

        btnDisable.Click += async (_, _) =>
        {
            var sel = SelectedTasks();
            if (sel.Count == 0) return;

            var caution = sel.Where(t => t.Risk == TaskRisk.Caution).ToList();
            if (caution.Count > 0)
            {
                var confirm = MessageBox.Show(
                    Strings.T(
                        $"{caution.Count} task được chọn thuộc hệ thống Windows và có thể ảnh hưởng tính năng.\nBạn vẫn muốn tắt?",
                        $"{caution.Count} selected task(s) belong to Windows system and may affect features.\nDisable anyway?"),
                    "Scheduled Tasks", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (confirm != DialogResult.Yes) return;
            }

            foreach (var t in sel)
            {
                if (await ScheduledTaskService.SetEnabledAsync(t.Path, false))
                    AppDataService.WriteLog("ScheduledTasks", "Disable", t.Path);
            }
            RefreshList();
        };

        btnRun.Click += async (_, _) =>
        {
            var sel = SelectedTasks();
            if (sel.Count == 0) return;
            foreach (var t in sel)
                await ScheduledTaskService.RunNowAsync(t.Path);
            RefreshList();
        };

        btnApplySafe.Click += async (_, _) =>
        {
            var safeOn = tasks.Where(t => t.Risk == TaskRisk.Safe && t.Enabled).ToList();
            if (safeOn.Count == 0)
            {
                MessageBox.Show(Strings.T("Không có task nào cần tắt thêm.", "No further safe tasks to disable."), "Scheduled Tasks", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var confirm = MessageBox.Show(
                Strings.T(
                    $"Tắt {safeOn.Count} task trong danh sách an toàn (cập nhật ứng dụng bên thứ ba)?\nCó thể Bật lại bất cứ lúc nào.",
                    $"Disable {safeOn.Count} tasks from the safe list (third-party app updaters)?\nYou can re-enable them anytime."),
                "Scheduled Tasks", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;

            btnApplySafe.Enabled = false;
            int done = 0;
            foreach (var t in safeOn)
            {
                if (await ScheduledTaskService.SetEnabledAsync(t.Path, false))
                {
                    done++;
                    AppDataService.WriteLog("ScheduledTasks", "ApplySafeList", t.Path);
                }
            }
            if (!root.IsDisposed)
            {
                lblStatus.Text = Strings.T($"Đã tắt {done}/{safeOn.Count} task an toàn.", $"Disabled {done}/{safeOn.Count} safe tasks.");
                btnApplySafe.Enabled = true;
                RefreshList();
            }
        };

        RefreshList();

        root.Controls.Add(card);
        root.Controls.Add(lblStatus);
        root.Controls.Add(toolbar);
        return root;
    }
}
