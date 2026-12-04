using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabHostsManager
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        string originalContent = "";

        var btnRefresh = Button(Strings.T("🔄 Làm mới", "🔄 Refresh"));
        var btnBackup = Button(Strings.T("💾 Sao lưu", "💾 Back Up"));
        var btnAdd = Button(Strings.T("➕ Thêm dòng", "➕ Add Entry"), ButtonKind.Primary);
        var btnToggle = Button(Strings.T("⏯ Bật/Tắt đã chọn", "⏯ Toggle Selected"));
        var btnDelete = Button(Strings.T("🗑️ Xoá đã chọn", "🗑️ Delete Selected"), ButtonKind.Danger);
        var btnSave = Button(Strings.T("✔ Lưu thay đổi", "✔ Save Changes"), ButtonKind.Success);
        var btnRestoreDefault = Button(Strings.T("↩ Khôi phục mặc định", "↩ Restore Default"), ButtonKind.Danger);
        var cboBackups = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260, Font = Theme.FontSmall };
        var btnRestoreBackup = Button(Strings.T("↩ Khôi phục bản sao lưu", "↩ Restore Backup"));

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Padding = new Padding(0, 0, 0, 8)
        };
        toolbar.Controls.AddRange(new Control[] { btnRefresh, btnBackup, btnAdd, btnToggle, btnDelete, btnSave, btnRestoreDefault });

        var restoreBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Padding = new Padding(0, 0, 0, 8)
        };
        restoreBar.Controls.AddRange(new Control[] { cboBackups, btnRestoreBackup });

        var lblStatus = SectionLabel(Strings.T(
            $"Quản lý file hosts ({HostsFileService.HostsPath}). Mọi thay đổi đều tự sao lưu phiên bản trước đó, ghi an toàn (atomic) và flush DNS sau khi lưu.",
            $"Manage the hosts file ({HostsFileService.HostsPath}). Every change is auto-backed up, written atomically, and flushes DNS after saving."));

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
        var colCheck = new DataGridViewCheckBoxColumn { HeaderText = "", FillWeight = 6, Resizable = DataGridViewTriState.False };
        grid.Columns.Add(colCheck);
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Trạng thái", "Status"), ReadOnly = true, FillWeight = 14 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "IP", ReadOnly = true, FillWeight = 28 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tên miền", "Hostname"), ReadOnly = true, FillWeight = 42 });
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

        void PopulateGrid(List<HostsEntry> entries)
        {
            grid.Rows.Clear();
            foreach (var e in entries)
            {
                string status = e.Enabled ? Strings.T("Đang bật", "Enabled") : Strings.T("Đã tắt", "Disabled");
                int idx = grid.Rows.Add(false, status, e.Ip, e.Hostname);
                grid.Rows[idx].Tag = e;
                grid.Rows[idx].DefaultCellStyle.ForeColor = e.Enabled ? Theme.TitleText : Theme.MutedText;
            }
            lblStatus.Text = Strings.T($"Tìm thấy {entries.Count} entry trong file hosts.", $"Found {entries.Count} entries in the hosts file.");
        }

        void RefreshBackupsList()
        {
            cboBackups.Items.Clear();
            foreach (var path in HostsFileService.ListBackups())
                cboBackups.Items.Add(Path.GetFileName(path));
            if (cboBackups.Items.Count > 0) cboBackups.SelectedIndex = 0;
        }

        void RefreshAll()
        {
            if (!File.Exists(HostsFileService.HostsPath))
            {
                originalContent = "";
                grid.Rows.Clear();
                lblStatus.Text = Strings.T("⚠ Không tìm thấy file hosts! Bấm \"Khôi phục mặc định\" để tạo lại.", "⚠ Hosts file not found! Click \"Restore Default\" to recreate it.");
                btnSave.Enabled = false;
                return;
            }
            btnSave.Enabled = true;
            originalContent = HostsFileService.ReadRawContent();
            PopulateGrid(HostsFileService.ParseEntries(originalContent));
            RefreshBackupsList();
        }

        List<HostsEntry> CheckedEntries()
        {
            var result = new List<HostsEntry>();
            foreach (DataGridViewRow row in grid.Rows)
                if (row.Cells[0].Value is true && row.Tag is HostsEntry e)
                    result.Add(e);
            return result;
        }

        List<HostsEntry> AllGridEntries()
        {
            var result = new List<HostsEntry>();
            foreach (DataGridViewRow row in grid.Rows)
                if (row.Tag is HostsEntry e)
                    result.Add(e);
            return result;
        }

        btnRefresh.Click += (_, _) => RefreshAll();

        btnBackup.Click += (_, _) =>
        {
            string content = HostsFileService.ReadRawContent();
            if (string.IsNullOrWhiteSpace(content))
            {
                MessageBox.Show(Strings.T("File hosts rỗng hoặc không tồn tại.", "Hosts file is empty or missing."), "Hosts Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string path = HostsFileService.Backup(content);
            AppDataService.WriteLog("HostsManager", "Backup", path);
            RefreshBackupsList();
            MessageBox.Show(Strings.T($"Đã sao lưu tại:\n{path}", $"Backed up to:\n{path}"), "Hosts Manager", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        btnAdd.Click += (_, _) =>
        {
            using var dlg = new Form
            {
                Text = Strings.T("Thêm dòng hosts", "Add Hosts Entry"),
                Width = 360,
                Height = 180,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent,
            };
            var txtIp = new TextBox { Left = 100, Top = 20, Width = 220, Text = "127.0.0.1" };
            var txtHost = new TextBox { Left = 100, Top = 55, Width = 220, Text = "example.com" };
            var ok = new Button { Text = Strings.T("Thêm", "Add"), Left = 160, Top = 95, Width = 80, DialogResult = DialogResult.OK };
            dlg.Controls.Add(new Label { Text = "IP:", Left = 20, Top = 23, AutoSize = true });
            dlg.Controls.Add(new Label { Text = Strings.T("Tên miền:", "Hostname:"), Left = 20, Top = 58, AutoSize = true });
            dlg.Controls.Add(txtIp);
            dlg.Controls.Add(txtHost);
            dlg.Controls.Add(ok);
            dlg.AcceptButton = ok;

            if (dlg.ShowDialog() != DialogResult.OK) return;
            string ip = txtIp.Text.Trim();
            string host = txtHost.Text.Trim();
            if (string.IsNullOrWhiteSpace(ip) || string.IsNullOrWhiteSpace(host)) return;

            int idx = grid.Rows.Add(false, Strings.T("Đang bật", "Enabled"), ip, host);
            grid.Rows[idx].Tag = new HostsEntry { Ip = ip, Hostname = host, Enabled = true };
        };

        btnToggle.Click += (_, _) =>
        {
            foreach (var e in CheckedEntries()) e.Enabled = !e.Enabled;
            PopulateGrid(AllGridEntries());
        };

        btnDelete.Click += (_, _) =>
        {
            var checkedEntries = CheckedEntries();
            if (checkedEntries.Count == 0) return;
            var remaining = AllGridEntries().Except(checkedEntries).ToList();
            PopulateGrid(remaining);
        };

        btnSave.Click += (_, _) =>
        {
            var entries = AllGridEntries();
            string newContent = HostsFileService.ToFileContent(entries, originalContent);

            var confirm = MessageBox.Show(
                Strings.T("Lưu thay đổi vào file hosts? Nội dung hiện tại sẽ được tự động sao lưu trước.", "Save changes to the hosts file? Current content will be auto-backed up first."),
                "Hosts Manager", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;

            try
            {
                HostsFileService.WriteContent(newContent);
                AppDataService.WriteLog("HostsManager", "Save", $"{entries.Count} entries");
                MessageBox.Show(Strings.T("Đã lưu và flush DNS.", "Saved and flushed DNS."), "Hosts Manager", MessageBoxButtons.OK, MessageBoxIcon.Information);
                RefreshAll();
            }
            catch (Exception ex)
            {
                MessageBox.Show(Strings.T($"Lỗi khi lưu: {ex.Message}", $"Error saving: {ex.Message}"), "Hosts Manager", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        btnRestoreDefault.Click += (_, _) =>
        {
            var confirm = MessageBox.Show(
                Strings.T("Khôi phục file hosts về mặc định của Windows? Nội dung hiện tại sẽ được tự động sao lưu trước.", "Restore the hosts file to Windows default? Current content will be auto-backed up first."),
                "Hosts Manager", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;

            try
            {
                HostsFileService.WriteContent(HostsFileService.DefaultHostsContent());
                AppDataService.WriteLog("HostsManager", "RestoreDefault", "");
                MessageBox.Show(Strings.T("Đã khôi phục mặc định.", "Restored to default."), "Hosts Manager", MessageBoxButtons.OK, MessageBoxIcon.Information);
                RefreshAll();
            }
            catch (Exception ex)
            {
                MessageBox.Show(Strings.T($"Lỗi: {ex.Message}", $"Error: {ex.Message}"), "Hosts Manager", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        btnRestoreBackup.Click += (_, _) =>
        {
            var backups = HostsFileService.ListBackups();
            if (cboBackups.SelectedIndex < 0 || cboBackups.SelectedIndex >= backups.Count) return;
            string backupPath = backups[cboBackups.SelectedIndex];

            var confirm = MessageBox.Show(
                Strings.T($"Khôi phục từ bản sao lưu:\n{Path.GetFileName(backupPath)}?", $"Restore from backup:\n{Path.GetFileName(backupPath)}?"),
                "Hosts Manager", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;

            try
            {
                string backupContent = File.ReadAllText(backupPath);
                if (string.IsNullOrWhiteSpace(backupContent))
                {
                    MessageBox.Show(Strings.T("File sao lưu rỗng.", "Backup file is empty."), "Hosts Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                HostsFileService.WriteContent(backupContent);
                AppDataService.WriteLog("HostsManager", "RestoreBackup", backupPath);
                MessageBox.Show(Strings.T("Đã khôi phục từ bản sao lưu.", "Restored from backup."), "Hosts Manager", MessageBoxButtons.OK, MessageBoxIcon.Information);
                RefreshAll();
            }
            catch (Exception ex)
            {
                MessageBox.Show(Strings.T($"Lỗi: {ex.Message}", $"Error: {ex.Message}"), "Hosts Manager", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        RefreshAll();

        var hostsPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.MainBg };
        hostsPanel.Controls.Add(card);
        hostsPanel.Controls.Add(lblStatus);
        hostsPanel.Controls.Add(restoreBar);
        hostsPanel.Controls.Add(toolbar);

        var firewallPanel = BuildFirewallPanel();
        firewallPanel.Visible = false;

        var btnSectionHosts = Button(Strings.T("🌍 Hosts File", "🌍 Hosts File"), ButtonKind.Primary);
        var btnSectionFirewall = Button(Strings.T("🧱 Firewall", "🧱 Firewall"));
        var sectionBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Padding = new Padding(0, 0, 0, 8)
        };
        sectionBar.Controls.AddRange(new Control[] { btnSectionHosts, btnSectionFirewall });

        void ShowSection(bool hosts)
        {
            hostsPanel.Visible = hosts;
            firewallPanel.Visible = !hosts;
            btnSectionHosts.FillColor = hosts ? Theme.Primary : Theme.BtnBg;
            btnSectionHosts.ForeColor = hosts ? Color.White : Theme.BtnText;
            btnSectionFirewall.FillColor = !hosts ? Theme.Primary : Theme.BtnBg;
            btnSectionFirewall.ForeColor = !hosts ? Color.White : Theme.BtnText;
        }

        btnSectionHosts.Click += (_, _) => ShowSection(true);
        btnSectionFirewall.Click += (_, _) => ShowSection(false);

        var body = new Panel { Dock = DockStyle.Fill, BackColor = Theme.MainBg };
        body.Controls.Add(hostsPanel);
        body.Controls.Add(firewallPanel);

        var sectionSpacer = new Panel { Dock = DockStyle.Top, Height = 12 };

        root.Controls.Add(body);
        root.Controls.Add(sectionSpacer);
        root.Controls.Add(sectionBar);
        return root;
    }

    private static Panel BuildFirewallPanel()
    {
        var panel = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var items = new List<FirewallRuleItem>();

        var profileCard = Card();
        profileCard.Dock = DockStyle.Top;
        profileCard.AutoSize = true;
        profileCard.Margin = new Padding(0, 0, 0, 12);

        var toggleDomain = new Guna2ToggleSwitch();
        var toggleePrivate = new Guna2ToggleSwitch();
        var togglePublic = new Guna2ToggleSwitch();
        var rowDomain = SettingRow(Strings.T("🏢 Firewall - Mạng Domain", "🏢 Firewall - Domain Network"), "", toggleDomain);
        var rowPrivate = SettingRow(Strings.T("🏠 Firewall - Mạng Riêng tư", "🏠 Firewall - Private Network"), "", toggleePrivate);
        var rowPublic = SettingRow(Strings.T("🌐 Firewall - Mạng Công cộng", "🌐 Firewall - Public Network"), "", togglePublic);
        rowDomain.Height = 58; rowPrivate.Height = 58; rowPublic.Height = 58;
        rowDomain.Padding = new Padding(0, 10, 0, 10);
        rowPrivate.Padding = new Padding(0, 10, 0, 10);
        rowPublic.Padding = new Padding(0, 10, 0, 10);
        StackTop(profileCard, rowDomain, rowPrivate, rowPublic);

        bool syncingProfiles = false;
        void LoadProfileStates()
        {
            syncingProfiles = true;
            var states = FirewallService.GetProfileStates();
            if (states.TryGetValue(FirewallProfile.Domain, out var d)) toggleDomain.Checked = d;
            if (states.TryGetValue(FirewallProfile.Private, out var p)) toggleePrivate.Checked = p;
            if (states.TryGetValue(FirewallProfile.Public, out var pu)) togglePublic.Checked = pu;
            syncingProfiles = false;
        }

        toggleDomain.CheckedChanged += (_, _) => { if (!syncingProfiles) FirewallService.SetProfileState(FirewallProfile.Domain, toggleDomain.Checked); };
        toggleePrivate.CheckedChanged += (_, _) => { if (!syncingProfiles) FirewallService.SetProfileState(FirewallProfile.Private, toggleePrivate.Checked); };
        togglePublic.CheckedChanged += (_, _) => { if (!syncingProfiles) FirewallService.SetProfileState(FirewallProfile.Public, togglePublic.Checked); };

        var btnScan = Button(Strings.T("🔍 Quét rule", "🔍 Scan Rules"), ButtonKind.Primary);
        var btnEnable = Button(Strings.T("▶ Bật đã chọn", "▶ Enable Selected"));
        var btnDisable = Button(Strings.T("⏸ Tắt đã chọn", "⏸ Disable Selected"));
        var btnDelete = Button(Strings.T("🗑️ Xoá đã chọn", "🗑️ Delete Selected"), ButtonKind.Danger);
        var btnBlockProgram = Button(Strings.T("⛔ Chặn chương trình...", "⛔ Block a Program..."), ButtonKind.Danger);
        var btnAllowProgram = Button(Strings.T("✔ Cho phép chương trình...", "✔ Allow a Program..."), ButtonKind.Success);

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Padding = new Padding(0, 0, 0, 8)
        };
        toolbar.Controls.AddRange(new Control[] { btnScan, btnEnable, btnDisable, btnDelete, btnBlockProgram, btnAllowProgram });

        var txtSearch = new Guna2TextBox
        {
            Width = 320,
            PlaceholderText = Strings.T("🔎 Tìm theo tên rule...", "🔎 Search by rule name..."),
            Font = Theme.FontSmall,
            ForeColor = Theme.TitleText,
            FillColor = Theme.CardBg,
            BorderColor = Theme.CardBorder,
        };
        var searchBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Padding = new Padding(0, 0, 0, 8)
        };
        searchBar.Controls.Add(txtSearch);

        var lblStatus = SectionLabel(Strings.T(
            "Quản lý tối giản Windows Firewall: bật/tắt theo từng loại mạng, xem/bật/tắt/xoá rule (double-click để sửa nâng cao), hoặc chặn/cho phép nhanh 1 chương trình.",
            "Minimal Windows Firewall management: toggle per network type, view/enable/disable/delete rules (double-click to edit advanced details), or quickly block/allow a program."));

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
        var colCheck = new DataGridViewCheckBoxColumn { HeaderText = "", FillWeight = 6, Resizable = DataGridViewTriState.False };
        grid.Columns.Add(colCheck);
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tên rule", "Rule Name"), ReadOnly = true, FillWeight = 34 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Trạng thái", "Status"), ReadOnly = true, FillWeight = 10 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Chiều", "Direction"), ReadOnly = true, FillWeight = 8 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Hành động", "Action"), ReadOnly = true, FillWeight = 10 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Giao thức", "Protocol"), ReadOnly = true, FillWeight = 10 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Cổng cục bộ", "Local Port"), ReadOnly = true, FillWeight = 10 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Cổng từ xa", "Remote Port"), ReadOnly = true, FillWeight = 10 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Profiles", ReadOnly = true, FillWeight = 14 });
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

        void PopulateGrid()
        {
            grid.Rows.Clear();
            string filter = txtSearch.Text.Trim();
            var filtered = string.IsNullOrEmpty(filter)
                ? items
                : items.Where(r => r.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();

            foreach (var r in filtered)
            {
                string status = r.Enabled ? Strings.T("Đang bật", "Enabled") : Strings.T("Đã tắt", "Disabled");
                int idx = grid.Rows.Add(false, r.Name, status, r.Direction, r.Action, r.Protocol, r.LocalPort, r.RemotePort, r.Profiles);
                grid.Rows[idx].Tag = r;
            }
            lblStatus.Text = string.IsNullOrEmpty(filter)
                ? Strings.T($"Tìm thấy {items.Count} rule.", $"Found {items.Count} rules.")
                : Strings.T($"Hiện {filtered.Count}/{items.Count} rule khớp \"{filter}\".", $"Showing {filtered.Count}/{items.Count} rules matching \"{filter}\".");
        }

        txtSearch.TextChanged += (_, _) => PopulateGrid();

        async void RefreshRules()
        {
            btnScan.Enabled = false;
            lblStatus.Text = Strings.T("Đang quét rule firewall...", "Scanning firewall rules...");
            BusyIndicator.Show();
            try
            {
                items = await FirewallService.GetRulesAsync();
            }
            finally
            {
                BusyIndicator.Hide();
            }
            if (panel.IsDisposed) return;
            PopulateGrid();
            btnScan.Enabled = true;
        }

        List<FirewallRuleItem> CheckedItems()
        {
            var result = new List<FirewallRuleItem>();
            foreach (DataGridViewRow row in grid.Rows)
                if (row.Cells[0].Value is true && row.Tag is FirewallRuleItem r)
                    result.Add(r);
            return result;
        }

        btnScan.Click += (_, _) => RefreshRules();

        btnEnable.Click += async (_, _) =>
        {
            foreach (var r in CheckedItems()) await FirewallService.SetEnabledAsync(r.Name, true);
            RefreshRules();
        };

        btnDisable.Click += async (_, _) =>
        {
            foreach (var r in CheckedItems()) await FirewallService.SetEnabledAsync(r.Name, false);
            RefreshRules();
        };

        btnDelete.Click += async (_, _) =>
        {
            var selected = CheckedItems();
            if (selected.Count == 0) return;
            var confirm = MessageBox.Show(
                Strings.T($"Xoá {selected.Count} rule đã chọn?", $"Delete {selected.Count} selected rules?"),
                "Firewall", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;

            foreach (var r in selected) await FirewallService.DeleteRuleAsync(r.Name);
            AppDataService.WriteLog("Firewall", "DeleteRules", $"{selected.Count} rules");
            RefreshRules();
        };

        async void AddProgramRule(bool allow)
        {
            using var ofd = new OpenFileDialog { Filter = "Executable (*.exe)|*.exe|All files (*.*)|*.*" };
            if (ofd.ShowDialog() != DialogResult.OK) return;

            string name = Path.GetFileNameWithoutExtension(ofd.FileName);
            bool ok = await FirewallService.AddProgramRuleAsync($"WinClean - {name}", ofd.FileName, allow);
            AppDataService.WriteLog("Firewall", allow ? "AllowProgram" : "BlockProgram", ofd.FileName);
            MessageBox.Show(
                ok ? Strings.T("Đã thêm rule.", "Rule added.") : Strings.T("Có lỗi khi thêm rule.", "Failed to add rule."),
                "Firewall", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Error);
            RefreshRules();
        }

        btnBlockProgram.Click += (_, _) => AddProgramRule(false);
        btnAllowProgram.Click += (_, _) => AddProgramRule(true);

        grid.CellDoubleClick += async (_, e) =>
        {
            if (e.RowIndex < 0) return;
            if (grid.Rows[e.RowIndex].Tag is not FirewallRuleItem rule) return;

            using var dlg = new Form
            {
                Text = Strings.T($"Sửa rule: {rule.Name}", $"Edit rule: {rule.Name}"),
                Width = 380,
                Height = 260,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent,
            };

            var txtProtocol = new TextBox { Left = 140, Top = 20, Width = 200, Text = string.IsNullOrWhiteSpace(rule.Protocol) ? "Any" : rule.Protocol };
            var txtLocalPort = new TextBox { Left = 140, Top = 55, Width = 200, Text = string.IsNullOrWhiteSpace(rule.LocalPort) ? "Any" : rule.LocalPort };
            var txtRemotePort = new TextBox { Left = 140, Top = 90, Width = 200, Text = string.IsNullOrWhiteSpace(rule.RemotePort) ? "Any" : rule.RemotePort };
            var cboAction = new ComboBox { Left = 140, Top = 125, Width = 200, DropDownStyle = ComboBoxStyle.DropDownList };
            cboAction.Items.AddRange(new object[] { "Allow", "Block" });
            cboAction.SelectedItem = rule.Action.Equals("Block", StringComparison.OrdinalIgnoreCase) ? "Block" : "Allow";

            var ok = new Button { Text = Strings.T("Lưu", "Save"), Left = 220, Top = 170, Width = 120, DialogResult = DialogResult.OK };
            dlg.Controls.Add(new Label { Text = Strings.T("Giao thức (Protocol):", "Protocol:"), Left = 20, Top = 23, AutoSize = true });
            dlg.Controls.Add(new Label { Text = Strings.T("Cổng cục bộ:", "Local Port:"), Left = 20, Top = 58, AutoSize = true });
            dlg.Controls.Add(new Label { Text = Strings.T("Cổng từ xa:", "Remote Port:"), Left = 20, Top = 93, AutoSize = true });
            dlg.Controls.Add(new Label { Text = Strings.T("Hành động:", "Action:"), Left = 20, Top = 128, AutoSize = true });
            dlg.Controls.Add(txtProtocol);
            dlg.Controls.Add(txtLocalPort);
            dlg.Controls.Add(txtRemotePort);
            dlg.Controls.Add(cboAction);
            dlg.Controls.Add(ok);
            dlg.AcceptButton = ok;

            if (dlg.ShowDialog() != DialogResult.OK) return;

            bool updated = await FirewallService.UpdateRuleAsync(
                rule.Name,
                string.IsNullOrWhiteSpace(txtProtocol.Text) ? "any" : txtProtocol.Text.Trim(),
                string.IsNullOrWhiteSpace(txtLocalPort.Text) ? "any" : txtLocalPort.Text.Trim(),
                string.IsNullOrWhiteSpace(txtRemotePort.Text) ? "any" : txtRemotePort.Text.Trim(),
                cboAction.SelectedItem?.ToString() ?? "Allow");

            AppDataService.WriteLog("Firewall", "EditRule", rule.Name);
            MessageBox.Show(
                updated ? Strings.T("Đã cập nhật rule.", "Rule updated.") : Strings.T("Có lỗi khi cập nhật rule.", "Failed to update rule."),
                "Firewall", MessageBoxButtons.OK, updated ? MessageBoxIcon.Information : MessageBoxIcon.Error);
            RefreshRules();
        };

        LoadProfileStates();
        RefreshRules();

        var spacer1 = new Panel { Dock = DockStyle.Top, Height = 14 };
        var spacer2 = new Panel { Dock = DockStyle.Top, Height = 10 };
        var spacer3 = new Panel { Dock = DockStyle.Top, Height = 10 };

        panel.Controls.Add(card);
        panel.Controls.Add(lblStatus);
        panel.Controls.Add(spacer3);
        panel.Controls.Add(searchBar);
        panel.Controls.Add(spacer2);
        panel.Controls.Add(toolbar);
        panel.Controls.Add(spacer1);
        panel.Controls.Add(profileCard);
        return panel;
    }
}
