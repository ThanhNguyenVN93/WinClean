using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.ServiceProcess;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabServices
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var services = new List<ServiceInfoItem>();

        var btnRefresh = Button(Strings.T("↻ Làm mới", "↻ Refresh"));
        var btnStart = Button(Strings.T("▶ Chạy", "▶ Start"));
        var btnStop = Button(Strings.T("• Dừng", "• Stop"));
        var btnDisable = Button(Strings.T("• Tắt hẳn", "• Disable"), ButtonKind.Danger);
        var btnManual = Button(Strings.T("• Thủ công", "• Manual"));
        var btnAuto = Button(Strings.T("⚙ Tự động", "⚙ Automatic"));
        var btnApplySafe = Button(Strings.T("✨ Áp dụng danh sách an toàn", "✨ Apply Safe List"), ButtonKind.Primary);

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Padding = new Padding(0, 0, 0, 8)
        };
        toolbar.Controls.AddRange(new Control[] { btnRefresh, btnStart, btnStop, btnManual, btnAuto, btnDisable, btnApplySafe });

        var lblStatus = SectionLabel(Strings.T(
            "Quản lý Windows Services. Mục • An toàn có thể tắt để giảm tài nguyên nền; • Cẩn trọng chỉ tắt nếu hiểu rõ ảnh hưởng.",
            "Manage Windows Services. • Safe items can be disabled to reduce background load; • Caution items affect real features."));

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
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tên hiển thị", "Display Name"), ReadOnly = true, FillWeight = 24 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Trạng thái", "Status"), ReadOnly = true, FillWeight = 12 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Khởi động", "Startup Type"), ReadOnly = true, FillWeight = 12 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Khuyến nghị", "Recommendation"), ReadOnly = true, FillWeight = 42 });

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

        string RiskLabel(ServiceRisk r) => r switch
        {
            ServiceRisk.Safe => Strings.T("• An toàn", "• Safe"),
            ServiceRisk.Caution => Strings.T("• Cẩn trọng", "• Caution"),
            _ => Strings.T("⚪ Không rõ", "⚪ Unknown"),
        };

        string StatusLabel(ServiceControllerStatus s) => s switch
        {
            ServiceControllerStatus.Running => Strings.T("Đang chạy", "Running"),
            ServiceControllerStatus.Stopped => Strings.T("Đã dừng", "Stopped"),
            ServiceControllerStatus.Paused => Strings.T("Tạm dừng", "Paused"),
            _ => s.ToString(),
        };

        string StartModeLabel(ServiceStartMode m) => m switch
        {
            ServiceStartMode.Automatic => Strings.T("Tự động", "Automatic"),
            ServiceStartMode.Manual => Strings.T("Thủ công", "Manual"),
            ServiceStartMode.Disabled => Strings.T("Đã tắt", "Disabled"),
            _ => m.ToString(),
        };

        void PopulateGrid()
        {
            grid.Rows.Clear();
            foreach (var s in services)
            {
                int idx = grid.Rows.Add(RiskLabel(s.Risk), s.DisplayName, StatusLabel(s.Status), StartModeLabel(s.StartMode), s.Recommendation);
                grid.Rows[idx].Tag = s;
            }
        }

        async void RefreshList()
        {
            btnRefresh.Enabled = false;
            lblStatus.Text = Strings.T("Đang tải danh sách service...", "Loading services...");
            services = await ServiceOptimizerService.GetServicesAsync();
            if (root.IsDisposed) return;
            PopulateGrid();
            int safeCount = services.Count(s => s.Risk == ServiceRisk.Safe);
            lblStatus.Text = Strings.T(
                $"Tìm thấy {services.Count} service, trong đó {safeCount} mục có thể tắt an toàn.",
                $"Found {services.Count} services, {safeCount} of which are safe to disable.");
            btnRefresh.Enabled = true;
        }

        List<ServiceInfoItem> SelectedServices() =>
            grid.SelectedRows.Cast<DataGridViewRow>()
                .Select(r => r.Tag as ServiceInfoItem)
                .Where(s => s != null)
                .Select(s => s!)
                .ToList();

        btnRefresh.Click += (_, _) => RefreshList();

        btnStart.Click += async (_, _) =>
        {
            var sel = SelectedServices();
            if (sel.Count == 0) return;
            foreach (var s in sel)
            {
                if (await ServiceOptimizerService.StartServiceAsync(s.Name))
                    AppDataService.WriteLog("Services", "Start", s.Name);
            }
            RefreshList();
        };

        btnStop.Click += async (_, _) =>
        {
            var sel = SelectedServices();
            if (sel.Count == 0) return;
            foreach (var s in sel)
            {
                if (await ServiceOptimizerService.StopServiceAsync(s.Name))
                    AppDataService.WriteLog("Services", "Stop", s.Name);
            }
            RefreshList();
        };

        btnManual.Click += async (_, _) =>
        {
            var sel = SelectedServices();
            if (sel.Count == 0) return;
            foreach (var s in sel)
            {
                if (await ServiceOptimizerService.SetStartModeAsync(s.Name, ServiceStartMode.Manual))
                    AppDataService.WriteLog("Services", "SetManual", s.Name);
            }
            RefreshList();
        };

        btnAuto.Click += async (_, _) =>
        {
            var sel = SelectedServices();
            if (sel.Count == 0) return;
            foreach (var s in sel)
            {
                if (await ServiceOptimizerService.SetStartModeAsync(s.Name, ServiceStartMode.Automatic))
                    AppDataService.WriteLog("Services", "SetAutomatic", s.Name);
            }
            RefreshList();
        };

        btnDisable.Click += async (_, _) =>
        {
            var sel = SelectedServices();
            if (sel.Count == 0) return;

            var caution = sel.Where(s => s.Risk != ServiceRisk.Safe).ToList();
            if (caution.Count > 0)
            {
                var confirm = MessageBox.Show(
                    Strings.T(
                        $"{caution.Count} service được chọn không nằm trong danh sách an toàn và có thể ảnh hưởng tính năng Windows.\nBạn vẫn muốn tắt?",
                        $"{caution.Count} selected service(s) are not on the known-safe list and may affect Windows features.\nDisable anyway?"),
                    "Service Optimizer", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (confirm != DialogResult.Yes) return;
            }

            foreach (var s in sel)
            {
                if (await ServiceOptimizerService.SetStartModeAsync(s.Name, ServiceStartMode.Disabled))
                    AppDataService.WriteLog("Services", "Disable", s.Name);
            }
            RefreshList();
        };

        btnApplySafe.Click += async (_, _) =>
        {
            var safeOnMachine = services.Where(s => s.Risk == ServiceRisk.Safe && s.StartMode != ServiceStartMode.Disabled).ToList();
            if (safeOnMachine.Count == 0)
            {
                MessageBox.Show(Strings.T("Không có service nào cần tắt thêm.", "No further safe services to disable."), "Service Optimizer", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var confirm = MessageBox.Show(
                Strings.T(
                    $"Tắt {safeOnMachine.Count} service trong danh sách an toàn (Telemetry, Fax, Xbox, Remote Registry...)?\nCó thể Bật lại bất cứ lúc nào.",
                    $"Disable {safeOnMachine.Count} services from the safe list (Telemetry, Fax, Xbox, Remote Registry...)?\nYou can re-enable them anytime."),
                "Service Optimizer", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;

            btnApplySafe.Enabled = false;
            int done = 0;
            foreach (var s in safeOnMachine)
            {
                if (await ServiceOptimizerService.SetStartModeAsync(s.Name, ServiceStartMode.Disabled))
                {
                    done++;
                    AppDataService.WriteLog("Services", "ApplySafeList", s.Name);
                }
            }
            if (!root.IsDisposed)
            {
                lblStatus.Text = Strings.T($"Đã tắt {done}/{safeOnMachine.Count} service an toàn.", $"Disabled {done}/{safeOnMachine.Count} safe services.");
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
