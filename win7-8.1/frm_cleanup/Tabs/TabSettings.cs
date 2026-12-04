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

internal static class TabSettings
{
    public static event Action? SettingsApplied;

    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var settings = AppDataService.LoadSettings();

        var bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(0, 6, 0, 0) };
        var btnRecommended = Button(Strings.T("⭐ Mặc định an toàn", "⭐ Recommended"));
        btnRecommended.Dock = DockStyle.Left;
        var btnApply = Button(Strings.T("✔ Áp dụng", "✔ Apply Settings"), ButtonKind.Primary);
        btnApply.Dock = DockStyle.Right;
        var lblSaved = new Label
        {
            Text = "",
            Font = Theme.FontSmall,
            ForeColor = Theme.Success,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter
        };
        bottomBar.Controls.Add(lblSaved);
        bottomBar.Controls.Add(btnRecommended);
        bottomBar.Controls.Add(btnApply);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Theme.MainBg
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var tree = new TreeView
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            Font = Theme.FontSmall,
            HideSelection = false,
            FullRowSelect = true,
            ItemHeight = 26
        };
        tree.Nodes.Add(new TreeNode(Strings.T("Cài đặt chung", "General Settings")) { Name = "general" });
        tree.Nodes.Add(new TreeNode(Strings.T("Trung tâm khôi phục", "Restore Center")) { Name = "restore" });
        tree.Nodes.Add(new TreeNode(Strings.T("Nhật ký", "Logs")) { Name = "logs" });
        tree.Nodes.Add(new TreeNode(Strings.T("Người dùng", "Users")) { Name = "users" });
        tree.Nodes.Add(new TreeNode(Strings.T("Dọn tự động", "Auto-Clean")) { Name = "autoclean" });

        var leftCard = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(8)
        };
        leftCard.Controls.Add(tree);
        layout.Controls.Add(leftCard, 0, 0);

        var rightCard = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(16)
        };
        layout.Controls.Add(rightCard, 1, 0);

        // --- General Settings controls ---
        var cboLanguage = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180, Font = Theme.FontSmall };
        cboLanguage.Items.AddRange(new object[] { "Tiếng Việt", "English" });

        var cboTheme = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180, Font = Theme.FontSmall };
        cboTheme.Items.AddRange(new object[] { Strings.T("Giao diện Sáng (Light)", "Light Theme"), Strings.T("Giao diện Tối (Dark)", "Dark Theme") });

        var chkStartup = new CheckBox { Text = Strings.T("Khởi động cùng Windows", "Run automatically on Windows startup"), AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontSmall };
        var chkStartMinimized = new CheckBox { Text = Strings.T("Khởi động ẩn (không hiện bảng)", "Start hidden (don't show the window)"), AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontSmall, Margin = new Padding(22, 2, 3, 3) };
        var chkTray = new CheckBox { Text = Strings.T("Thu nhỏ xuống khay hệ thống khi đóng", "Minimize to tray when closing window"), AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontSmall };
        var chkTemp24h = new CheckBox { Text = Strings.T("Chỉ xóa file Windows Temp cũ hơn 24 giờ", "Only delete Windows Temp files older than 24 hours"), AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontSmall };
        var chkLogoffTracks = new CheckBox { Text = Strings.T("Xóa dấu vết khi đăng xuất / tắt máy", "Erase privacy tracks on logoff or shutdown"), AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontSmall };

        // --- Restore Center controls ---
        var chkProtReg = new CheckBox { Text = Strings.T("Bảo vệ Registry Cleaner (tự động sao lưu .reg)", "Protect Registry Cleaner (auto .reg backup)"), AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontSmall };
        var chkProtTracks = new CheckBox { Text = Strings.T("Bảo vệ Tracks Eraser (.sqlite.bak)", "Protect Tracks Eraser (.sqlite.bak)"), AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontSmall };
        var chkProtTemp = new CheckBox { Text = Strings.T("Bảo vệ Temporary Files Cleaner", "Protect Temporary Files Cleaner"), AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontSmall };
        var cboRetention = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180, Font = Theme.FontSmall };
        cboRetention.Items.AddRange(new object[]
        {
            Strings.T("Không bao giờ", "Never"),
            Strings.T("Sau 1 ngày", "After 1 day"),
            Strings.T("Sau 1 tuần", "After 1 week"),
            Strings.T("Sau 1 tháng", "After 1 month")
        });
        var numMaxBackups = new NumericUpDown { Minimum = 1, Maximum = 50, Width = 70, Font = Theme.FontSmall };

        // --- Logs controls ---
        var chkCreateLogs = new CheckBox { Text = Strings.T("Tạo nhật ký mỗi khi có thay đổi hệ thống", "Create logs when there is any change"), AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontSmall };
        var numMaxLogs = new NumericUpDown { Minimum = 1, Maximum = 100, Width = 70, Font = Theme.FontSmall };

        // --- Users controls ---
        var rbCurrentUser = new RadioButton { Text = Strings.T("Chỉ tài khoản hiện tại (Mặc định, không cần Admin)", "Current user only (Recommended)"), AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontSmall };
        var rbAllUsers = new RadioButton { Text = Strings.T("Tất cả tài khoản", "All users"), AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontSmall };
        var rbSelectedUsers = new RadioButton { Text = Strings.T("Tài khoản đã chọn", "Selected users"), AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontSmall };
        var clbUsers = new CheckedListBox { Width = 280, Height = 140, CheckOnClick = true, BackColor = Theme.CardBg, ForeColor = Theme.TitleText, Font = Theme.FontSmall };
        foreach (var u in AppDataService.GetLocalUserProfiles()) clbUsers.Items.Add(u, false);

        // --- Auto-Clean controls ---
        var chkAutoClean = new CheckBox { Text = Strings.T("Tự động dọn rác (Temp Files) theo lịch", "Automatically clean temp files on a schedule"), AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontSmall };
        var cboAutoCleanInterval = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180, Font = Theme.FontSmall };
        cboAutoCleanInterval.Items.AddRange(new object[]
        {
            Strings.T("Hàng ngày", "Daily"),
            Strings.T("Mỗi 3 ngày", "Every 3 days"),
            Strings.T("Mỗi tuần", "Weekly"),
            Strings.T("Mỗi tháng", "Monthly")
        });
        var numAutoCleanHour = new NumericUpDown { Minimum = 0, Maximum = 23, Width = 70, Font = Theme.FontSmall };
        var lblAutoCleanLastRun = new Label { AutoSize = true, ForeColor = Theme.LightMutedText, Font = Theme.FontSmall, Margin = new Padding(0, 10, 0, 4) };

        void LoadToUi(AppSettings s)
        {
            cboLanguage.SelectedIndex = string.Equals(s.Language, "en", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            cboTheme.SelectedIndex = s.IsDarkMode ? 1 : 0;
            chkStartup.Checked = s.RunAtStartup;
            chkStartMinimized.Checked = s.StartMinimizedOnBoot;
            chkStartMinimized.Enabled = chkStartup.Checked;
            chkTray.Checked = s.MinimizeToTray;
            chkTemp24h.Checked = s.DeleteWindowsTempOlderThan24h;
            chkLogoffTracks.Checked = s.EraseTracksOnLogoff;

            chkProtReg.Checked = s.ProtectRegistry;
            chkProtTracks.Checked = s.ProtectTracks;
            chkProtTemp.Checked = s.ProtectTemp;
            cboRetention.SelectedIndex = s.BackupRetentionDays switch
            {
                0 => 0,
                1 => 1,
                30 => 3,
                _ => 2
            };
            numMaxBackups.Value = MathCompat.Clamp(s.MaxBackups, 1, 50);

            chkCreateLogs.Checked = s.CreateLogsOnChange;
            numMaxLogs.Value = MathCompat.Clamp(s.MaxLogFiles, 1, 100);

            rbCurrentUser.Checked = s.UserScope == "CurrentUser";
            rbAllUsers.Checked = s.UserScope == "AllUsers";
            rbSelectedUsers.Checked = s.UserScope == "SelectedUsers";
            for (int i = 0; i < clbUsers.Items.Count; i++)
            {
                string u = clbUsers.Items[i]?.ToString() ?? "";
                clbUsers.SetItemChecked(i, s.SelectedUsers.Contains(u, StringComparer.OrdinalIgnoreCase));
            }
            clbUsers.Enabled = rbSelectedUsers.Checked;

            chkAutoClean.Checked = s.AutoCleanEnabled;
            cboAutoCleanInterval.SelectedIndex = s.AutoCleanIntervalDays switch
            {
                1 => 0,
                3 => 1,
                30 => 3,
                _ => 2
            };
            numAutoCleanHour.Value = MathCompat.Clamp(s.AutoCleanHour, 0, 23);
            lblAutoCleanLastRun.Text = s.AutoCleanLastRunUtc is { } last
                ? Strings.T($"Lần dọn gần nhất: {last.ToLocalTime():dd/MM/yyyy HH:mm}", $"Last run: {last.ToLocalTime():yyyy-MM-dd HH:mm}")
                : Strings.T("Chưa dọn lần nào", "Never run yet");
        }

        rbSelectedUsers.CheckedChanged += (_, _) => clbUsers.Enabled = rbSelectedUsers.Checked;

        Panel BuildSectionPanel(string key)
        {
            var p = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                BackColor = Theme.CardBg
            };

            Label Header(string text) => new()
            {
                Text = text,
                Font = new Font("Segoe UI", 12f, FontStyle.Bold),
                ForeColor = Theme.AccentBlue,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 12)
            };

            Label Lbl(string text) => new()
            {
                Text = text,
                AutoSize = true,
                ForeColor = Theme.TitleText,
                Font = Theme.FontSmall,
                Margin = new Padding(0, 10, 0, 4)
            };

            switch (key)
            {
                case "general":
                    p.Controls.Add(Header(Strings.T("Cài đặt chung", "General Settings")));
                    p.Controls.Add(Lbl(Strings.T("Ngôn ngữ (Language):", "Language:")));
                    p.Controls.Add(cboLanguage);
                    p.Controls.Add(Lbl(Strings.T("Giao diện (Theme):", "Theme:")));
                    p.Controls.Add(cboTheme);
                    p.Controls.Add(new Panel { Height = 8 });
                    p.Controls.Add(chkStartup);
                    p.Controls.Add(chkStartMinimized);
                    p.Controls.Add(chkTray);
                    p.Controls.Add(chkTemp24h);
                    p.Controls.Add(chkLogoffTracks);
                    break;

                case "restore":
                    p.Controls.Add(Header(Strings.T("Trung tâm khôi phục", "Restore Center")));
                    p.Controls.Add(chkProtReg);
                    p.Controls.Add(chkProtTracks);
                    p.Controls.Add(chkProtTemp);
                    p.Controls.Add(Lbl(Strings.T("Tự động xóa bản sao lưu:", "Delete backups automatically:")));
                    p.Controls.Add(cboRetention);
                    p.Controls.Add(Lbl(Strings.T("Giới hạn số bản sao lưu:", "Limit the number of backups:")));
                    p.Controls.Add(numMaxBackups);
                    break;

                case "logs":
                    p.Controls.Add(Header(Strings.T("Nhật ký", "Logs")));
                    p.Controls.Add(chkCreateLogs);
                    p.Controls.Add(Lbl(Strings.T("Số file nhật ký tối đa:", "Max log files:")));
                    p.Controls.Add(numMaxLogs);
                    break;

                case "users":
                    p.Controls.Add(Header(Strings.T("Người dùng", "Users")));
                    p.Controls.Add(rbCurrentUser);
                    p.Controls.Add(rbAllUsers);
                    p.Controls.Add(rbSelectedUsers);
                    p.Controls.Add(clbUsers);
                    break;

                case "autoclean":
                    p.Controls.Add(Header(Strings.T("Dọn tự động", "Auto-Clean")));
                    p.Controls.Add(chkAutoClean);
                    p.Controls.Add(Lbl(Strings.T("Tần suất:", "Frequency:")));
                    p.Controls.Add(cboAutoCleanInterval);
                    p.Controls.Add(Lbl(Strings.T("Giờ chạy (0-23h):", "Run at hour (0-23):")));
                    p.Controls.Add(numAutoCleanHour);
                    p.Controls.Add(lblAutoCleanLastRun);
                    break;
            }
            return p;
        }

        var sectionPanels = new Dictionary<string, Panel>
        {
            ["general"] = BuildSectionPanel("general"),
            ["restore"] = BuildSectionPanel("restore"),
            ["logs"] = BuildSectionPanel("logs"),
            ["users"] = BuildSectionPanel("users"),
            ["autoclean"] = BuildSectionPanel("autoclean")
        };

        void ShowSection(string key)
        {
            rightCard.Controls.Clear();
            if (sectionPanels.TryGetValue(key, out var panel))
                rightCard.Controls.Add(panel);
        }

        tree.AfterSelect += (_, e) =>
        {
            if (e.Node != null) ShowSection(e.Node.Name);
        };

        LoadToUi(settings);
        tree.SelectedNode = tree.Nodes[0];
        ShowSection("general");

        chkStartup.CheckedChanged += (_, _) => chkStartMinimized.Enabled = chkStartup.Checked;

        btnRecommended.Click += (_, _) =>
        {
            LoadToUi(AppSettings.Recommended());
            lblSaved.Text = Strings.T("Đã khôi phục mặc định (bấm Áp dụng để lưu).", "Restored defaults (click Apply to save).");
        };

        btnApply.Click += (_, _) =>
        {
            settings.Language = cboLanguage.SelectedIndex == 1 ? "en" : "vi";
            settings.IsDarkMode = cboTheme.SelectedIndex == 1;
            settings.RunAtStartup = chkStartup.Checked;
            settings.StartMinimizedOnBoot = chkStartMinimized.Checked;
            settings.MinimizeToTray = chkTray.Checked;
            settings.DeleteWindowsTempOlderThan24h = chkTemp24h.Checked;
            settings.EraseTracksOnLogoff = chkLogoffTracks.Checked;

            settings.ProtectRegistry = chkProtReg.Checked;
            settings.ProtectTracks = chkProtTracks.Checked;
            settings.ProtectTemp = chkProtTemp.Checked;
            settings.BackupRetentionDays = cboRetention.SelectedIndex switch
            {
                0 => 0,
                1 => 1,
                3 => 30,
                _ => 7
            };
            settings.MaxBackups = (int)numMaxBackups.Value;

            settings.CreateLogsOnChange = chkCreateLogs.Checked;
            settings.MaxLogFiles = (int)numMaxLogs.Value;

            settings.UserScope = rbAllUsers.Checked ? "AllUsers" : (rbSelectedUsers.Checked ? "SelectedUsers" : "CurrentUser");
            settings.SelectedUsers.Clear();
            for (int i = 0; i < clbUsers.Items.Count; i++)
            {
                if (clbUsers.GetItemChecked(i) && clbUsers.Items[i] is string u)
                    settings.SelectedUsers.Add(u);
            }

            settings.AutoCleanEnabled = chkAutoClean.Checked;
            settings.AutoCleanIntervalDays = cboAutoCleanInterval.SelectedIndex switch
            {
                0 => 1,
                1 => 3,
                3 => 30,
                _ => 7
            };
            settings.AutoCleanHour = (int)numAutoCleanHour.Value;

            AppDataService.SaveSettings(settings);
            StartupManagerService.SetSelfAutoStart(settings.RunAtStartup, settings.StartMinimizedOnBoot);
            AppDataService.EnforceMaxLogs(settings.MaxLogFiles);
            AppDataService.EnforceBackupPolicy(RegistryCleanerService.BackupDirectory);
            AutoCleanService.SetSchedule(settings.AutoCleanEnabled, settings.AutoCleanHour);
            SettingsApplied?.Invoke();
        };

        root.Controls.Add(layout);
        root.Controls.Add(bottomBar);
        return root;
    }
}
