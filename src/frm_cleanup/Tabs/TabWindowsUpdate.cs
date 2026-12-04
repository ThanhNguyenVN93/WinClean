using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabWindowsUpdate
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };

        // ---- Thẻ trạng thái tạm dừng update ----
        var lblPauseStatus = new Label
        {
            Dock = DockStyle.Top,
            Font = Theme.FontCardTitle,
            ForeColor = Theme.TitleText,
            Height = 28,
        };
        var lblPauseDesc = new Label
        {
            Dock = DockStyle.Top,
            Text = Strings.T(
                "Tạm dừng Windows Update trong vài ngày — giống nút \"Pause updates\" trong Settings, không cần tắt dịch vụ Windows Update (tránh gây lỗi hệ thống).",
                "Pause Windows Update for a few days — same as the \"Pause updates\" button in Settings, no need to disable the Windows Update service (which can break the system)."),
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            Height = 36,
            AutoEllipsis = true,
            Padding = new Padding(0, 4, 0, 8),
        };

        var cmbDays = new Guna2ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Font = Theme.FontBase,
            Width = 160,
            Height = 32,
            Margin = new Padding(16, 0, 8, 8),
            FillColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            BorderColor = Theme.CardBorder,
        };
        cmbDays.ItemsAppearance.BackColor = Theme.CardBg;
        cmbDays.ItemsAppearance.ForeColor = Theme.TitleText;
        cmbDays.ItemsAppearance.SelectedBackColor = Theme.NavHoverBg;
        cmbDays.Items.AddRange(new object[]
        {
            Strings.T("7 ngày", "7 days"),
            Strings.T("14 ngày", "14 days"),
            Strings.T("21 ngày", "21 days"),
            Strings.T("35 ngày", "35 days"),
        });
        cmbDays.SelectedIndex = 0;

        var btnPause = Button(Strings.T("⏸ Tạm dừng", "⏸ Pause"), ButtonKind.Primary);
        var btnResume = Button(Strings.T("▶ Tiếp tục cập nhật", "▶ Resume Updates"));
        var btnCheckNow = Button(Strings.T("🔍 Kiểm tra ngay", "🔍 Check Now"));
        var btnOpenSettings = Button(Strings.T("⚙ Mở Settings", "⚙ Open Settings"));

        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        toolbar.Controls.AddRange(new Control[] { cmbDays, btnPause, btnResume, btnCheckNow, btnOpenSettings });

        var pauseCard = new Guna2Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(16, 12, 16, 10),
            Margin = new Padding(0, 0, 0, 14),
        };
        StackTop(pauseCard, lblPauseStatus, lblPauseDesc, toolbar);

        void RefreshPauseStatus()
        {
            if (WindowsUpdateService.IsPaused())
            {
                var expiry = WindowsUpdateService.GetPauseExpiry();
                lblPauseStatus.Text = Strings.T(
                    $"⏸ Đang tạm dừng update — tiếp tục tự động vào {expiry:dd/MM/yyyy}",
                    $"⏸ Updates paused — will resume automatically on {expiry:MM/dd/yyyy}");
                lblPauseStatus.ForeColor = Theme.Danger;
            }
            else
            {
                lblPauseStatus.Text = Strings.T("▶ Windows Update đang hoạt động bình thường", "▶ Windows Update is running normally");
                lblPauseStatus.ForeColor = Theme.Success;
            }
        }
        RefreshPauseStatus();

        btnPause.Click += (_, _) =>
        {
            int[] dayOptions = { 7, 14, 21, 35 };
            int idx = cmbDays.SelectedIndex;
            int days = (idx >= 0 && idx < dayOptions.Length) ? dayOptions[idx] : 7;
            if (WindowsUpdateService.PauseFor(days))
            {
                AppDataService.WriteLog("WindowsUpdate", "Pause", $"{days} days");
                RefreshPauseStatus();
            }
            else
            {
                MessageBox.Show(Strings.T("Không thể tạm dừng update. Cần quyền Administrator.", "Could not pause updates. Administrator rights required."), "Windows Update", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        btnResume.Click += (_, _) =>
        {
            if (WindowsUpdateService.ResumeUpdates())
            {
                AppDataService.WriteLog("WindowsUpdate", "Resume", "");
                RefreshPauseStatus();
            }
            else
            {
                MessageBox.Show(Strings.T("Không thể tiếp tục update.", "Could not resume updates."), "Windows Update", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        btnCheckNow.Click += async (_, _) =>
        {
            btnCheckNow.Enabled = false;
            btnCheckNow.Text = Strings.T("Đang kiểm tra...", "Checking...");
            try
            {
                await WindowsUpdateService.CheckForUpdatesNowAsync();
            }
            finally
            {
                if (!root.IsDisposed)
                {
                    btnCheckNow.Enabled = true;
                    btnCheckNow.Text = Strings.T("🔍 Kiểm tra ngay", "🔍 Check Now");
                }
            }
        };

        btnOpenSettings.Click += (_, _) => WindowsUpdateService.OpenWindowsUpdateSettings();

        // ---- Lịch sử update đã cài ----
        var lblHistoryTitle = SectionLabel(Strings.T("Lịch sử cập nhật đã cài", "Installed Update History"));

        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            BackgroundColor = Theme.CardBg,
            BorderStyle = BorderStyle.None,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeColumns = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            Font = Theme.FontSmall,
        };
        grid.DataError += (_, e) => e.ThrowException = false;
        // KB/Ngày cài/Gỡ tự co theo đúng độ dài nội dung thực tế (AllCells) và khóa không cho kéo tay;
        // chỉ "Mô tả" dùng Fill (kế thừa từ grid) để lấp phần còn lại — không còn độ rộng cứng đoán mò.
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "KB", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells, Resizable = DataGridViewTriState.False });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Mô tả", "Description"), ReadOnly = true });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Ngày cài", "Installed On"), ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells, Resizable = DataGridViewTriState.False });
        var colUninstall = new DataGridViewButtonColumn
        {
            HeaderText = "",
            Text = Strings.T("🗑 Gỡ", "🗑 Remove"),
            UseColumnTextForButtonValue = true,
            MinimumWidth = 90,
            AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells,
            Resizable = DataGridViewTriState.False,
            FlatStyle = FlatStyle.Flat,
        };
        grid.Columns.Add(colUninstall);

        var historyCard = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(6),
        };
        historyCard.Controls.Add(grid);

        // ---- Panel chi tiết KB — hiện khi click vào 1 dòng (không phải nút Gỡ) ----
        var lblDetailTitle = new Label
        {
            Dock = DockStyle.Top,
            Font = Theme.FontCardTitle,
            ForeColor = Theme.TitleText,
            Text = Strings.T("Chọn 1 dòng để xem chi tiết", "Select a row to see details"),
            Height = 26,
        };
        var lblDetailDate = new Label { Dock = DockStyle.Top, Font = Theme.FontSmall, ForeColor = Theme.MutedText, Height = 20, AutoEllipsis = true };
        var lblDetailBy = new Label { Dock = DockStyle.Top, Font = Theme.FontSmall, ForeColor = Theme.MutedText, Height = 20, AutoEllipsis = true };
        var btnOpenKbPage = Button(Strings.T("🌐 Chi tiết (ms.com)", "🌐 Details (ms.com)"), enabled: false);
        btnOpenKbPage.Margin = new Padding(0, 0, 8, 0);
        var detailToolbar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, AutoSize = false, Padding = new Padding(0, 4, 0, 0) };
        detailToolbar.Controls.Add(btnOpenKbPage);

        var detailPanel = new Guna2Panel
        {
            Dock = DockStyle.Bottom,
            Height = 120,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(16, 10, 16, 8),
            Margin = new Padding(0, 10, 0, 0),
        };
        StackTop(detailPanel, lblDetailTitle, lblDetailDate, lblDetailBy, detailToolbar);

        string? currentSupportUrl = null;
        btnOpenKbPage.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(currentSupportUrl)) return;
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(currentSupportUrl) { UseShellExecute = true }); }
            catch { }
        };

        void LoadHistory()
        {
            grid.Rows.Clear();
            foreach (var item in WindowsUpdateService.GetRecentUpdates())
            {
                int idx = grid.Rows.Add(item.KbId, item.Description, item.InstalledOn == DateTime.MinValue ? "—" : item.InstalledOn.ToString("dd/MM/yyyy"), Strings.T("🗑 Gỡ", "🗑 Remove"));
                grid.Rows[idx].Tag = item;
            }
            if (grid.Rows.Count == 0)
            {
                lblHistoryTitle.Text = Strings.T("LỊCH SỬ CẬP NHẬT ĐÃ CÀI (KHÔNG ĐỌC ĐƯỢC HOẶC TRỐNG)", "INSTALLED UPDATE HISTORY (EMPTY OR UNREADABLE)");
            }
            grid.ClearSelection();
            grid.CurrentCell = null;
            lblDetailTitle.Text = Strings.T("Chọn 1 dòng để xem chi tiết", "Select a row to see details");
            lblDetailDate.Text = "";
            lblDetailBy.Text = "";
            currentSupportUrl = null;
            btnOpenKbPage.Enabled = false;
        }
        LoadHistory();

        grid.CellClick += async (_, e) =>
        {
            if (e.RowIndex < 0) return;
            if (grid.Rows[e.RowIndex].Tag is not UpdateHistoryItem item) return;

            if (e.ColumnIndex != colUninstall.Index)
            {
                lblDetailTitle.Text = Strings.T($"📄 {item.KbId} — {item.Description}", $"📄 {item.KbId} — {item.Description}");
                string installedBy = string.IsNullOrWhiteSpace(item.InstalledBy) ? Strings.T("không rõ", "unknown") : item.InstalledBy;
                string installedDate = item.InstalledOn == DateTime.MinValue ? "—" : item.InstalledOn.ToString("dd/MM/yyyy");
                lblDetailDate.Text = Strings.T($"📅 Ngày cài: {installedDate}", $"📅 Installed: {installedDate}");
                lblDetailBy.Text = Strings.T($"👤 Cài bởi: {installedBy}", $"👤 By: {installedBy}");
                currentSupportUrl = item.SupportUrl;
                btnOpenKbPage.Enabled = !string.IsNullOrWhiteSpace(currentSupportUrl);
                return;
            }

            if (string.IsNullOrWhiteSpace(item.KbId)) return;

            var confirm = MessageBox.Show(
                Strings.T(
                    $"Gỡ {item.KbId} ({item.Description})?\n\n⚠ Nếu đây là bản vá bảo mật, máy sẽ hở lại lỗ hổng đó cho tới khi cài lại. Chỉ nên gỡ khi bản này đang gây lỗi cụ thể (màn hình xanh, driver hỏng...). Một số bản cumulative không thể gỡ nếu đã bị bản mới hơn đè lên.",
                    $"Remove {item.KbId} ({item.Description})?\n\n⚠ If this is a security patch, the system will be exposed to that vulnerability again until reinstalled. Only remove it if it's causing a specific problem (BSOD, broken driver...). Some cumulative updates can't be removed once superseded by a newer one."),
                "Windows Update", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (confirm != DialogResult.Yes) return;

            grid.Enabled = false;
            try
            {
                var (outcome, exitCode) = await WindowsUpdateService.UninstallKbAsync(item.KbId);
                AppDataService.WriteLog("WindowsUpdate", "UninstallKb", $"{item.KbId} -> {outcome} (exit {exitCode})");

                string msg = outcome switch
                {
                    WindowsUpdateService.KbUninstallOutcome.Success => Strings.T($"Đã gỡ {item.KbId} thành công.", $"{item.KbId} removed successfully."),
                    WindowsUpdateService.KbUninstallOutcome.RebootRequired => Strings.T($"Đã gỡ {item.KbId} — cần khởi động lại máy để hoàn tất.", $"{item.KbId} removed — restart required to finish."),
                    WindowsUpdateService.KbUninstallOutcome.NotFound => Strings.T($"Không thể gỡ {item.KbId} — gói uninstall không còn tồn tại (có thể đã bị bản cập nhật mới hơn đè lên).", $"Could not remove {item.KbId} — the uninstall package no longer exists (likely superseded by a newer update)."),
                    _ => Strings.T($"Gỡ {item.KbId} thất bại (mã lỗi {exitCode}).", $"Failed to remove {item.KbId} (error code {exitCode})."),
                };
                var icon = outcome is WindowsUpdateService.KbUninstallOutcome.Success or WindowsUpdateService.KbUninstallOutcome.RebootRequired
                    ? MessageBoxIcon.Information : MessageBoxIcon.Warning;
                if (!root.IsDisposed) MessageBox.Show(msg, "Windows Update", MessageBoxButtons.OK, icon);
            }
            finally
            {
                if (!root.IsDisposed)
                {
                    grid.Enabled = true;
                    LoadHistory();
                }
            }
        };

        var historyPanel = new Panel { Dock = DockStyle.Fill };
        historyPanel.Controls.Add(historyCard);
        historyPanel.Controls.Add(detailPanel);
        historyPanel.Controls.Add(lblHistoryTitle);

        UiHelpers.StackTop(root, pauseCard, historyPanel);
        return root;
    }
}
