using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabPrivacyManager
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var allEntries = new List<PrivacyAppEntry>();

        var lblNote = new Label
        {
            Dock = DockStyle.Top,
            Text = Strings.T(
                "Xem app nào đang được cấp quyền Camera, Micro, Vị trí, Thông báo... và tắt nhanh quyền không cần thiết — giống Settings > Privacy & security.",
                "See which apps have access to Camera, Microphone, Location, Notifications... and quickly revoke what you don't need — similar to Settings > Privacy & security."),
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            Height = 36,
            AutoEllipsis = true,
            Padding = new Padding(0, 4, 0, 8),
        };

        var cmbCapability = new Guna2ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 180,
            Height = 32,
            Margin = new Padding(0, 0, 8, 8),
            FillColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            BorderColor = Theme.CardBorder,
        };
        cmbCapability.ItemsAppearance.BackColor = Theme.CardBg;
        cmbCapability.ItemsAppearance.ForeColor = Theme.TitleText;
        cmbCapability.ItemsAppearance.SelectedBackColor = Theme.NavHoverBg;

        var btnRefresh = Button(Strings.T("🔄 Làm mới", "🔄 Refresh"), ButtonKind.Primary);
        var btnRevoke = Button(Strings.T("🚫 Tắt quyền đã chọn", "🚫 Revoke Selected"), ButtonKind.Danger, enabled: false);
        var btnOpenSettings = Button(Strings.T("⚙ Mở Settings", "⚙ Open Settings"));

        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        toolbar.Controls.AddRange(new Control[] { cmbCapability, btnRefresh, btnRevoke, btnOpenSettings });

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
            MultiSelect = true,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            Font = Theme.FontSmall,
        };
        grid.DataError += (_, e) => e.ThrowException = false;
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Quyền", "Permission"), ReadOnly = true, FillWeight = 20 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Ứng dụng", "Application"), ReadOnly = true, FillWeight = 40 });
        var colStatus = new DataGridViewTextBoxColumn { HeaderText = Strings.T("Trạng thái", "Status"), ReadOnly = true, FillWeight = 20 };
        grid.Columns.Add(colStatus);

        var gridCard = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(6),
        };
        gridCard.Controls.Add(grid);

        void PopulateGrid()
        {
            string? filter = cmbCapability.SelectedIndex > 0 ? cmbCapability.SelectedItem as string : null;

            grid.Rows.Clear();
            foreach (var e in allEntries)
            {
                if (filter != null && e.CapabilityDisplay != filter) continue;
                int idx = grid.Rows.Add(e.CapabilityDisplay, e.AppDisplayName,
                    e.IsAllowed ? Strings.T("✅ Đang cho phép", "✅ Allowed") : Strings.T("🚫 Đã chặn", "🚫 Denied"));
                grid.Rows[idx].Tag = e;
                grid.Rows[idx].Cells[2].Style.ForeColor = e.IsAllowed ? Theme.Success : Theme.Danger;
            }
            btnRevoke.Enabled = false;
        }

        void LoadAll(bool showEmptyWarning = false)
        {
            allEntries = PrivacyAppEntry_Sort(PrivacyManagerService.GetAllEntries());

            var caps = allEntries.Select(e => e.CapabilityDisplay).Distinct().OrderBy(c => c).ToList();
            string? prevSelection = cmbCapability.SelectedIndex > 0 ? cmbCapability.SelectedItem as string : null;
            cmbCapability.Items.Clear();
            cmbCapability.Items.Add(Strings.T("Tất cả quyền", "All permissions"));
            foreach (var c in caps) cmbCapability.Items.Add(c);
            int restoreIdx = prevSelection != null ? cmbCapability.Items.IndexOf(prevSelection) : 0;
            cmbCapability.SelectedIndex = restoreIdx >= 0 ? restoreIdx : 0;

            PopulateGrid();

            if (showEmptyWarning && allEntries.Count == 0)
            {
                MessageBox.Show(
                    Strings.T("Không đọc được dữ liệu quyền riêng tư (có thể do phiên bản Windows khác).", "Could not read privacy permission data (Windows version may differ)."),
                    "Privacy Manager", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        static List<PrivacyAppEntry> PrivacyAppEntry_Sort(List<PrivacyAppEntry> list) =>
            list.OrderBy(e => e.CapabilityDisplay).ThenBy(e => e.AppDisplayName).ToList();

        LoadAll(showEmptyWarning: false);

        btnRefresh.Click += (_, _) => LoadAll(showEmptyWarning: true);
        cmbCapability.SelectedIndexChanged += (_, _) => PopulateGrid();

        grid.SelectionChanged += (_, _) =>
        {
            btnRevoke.Enabled = grid.SelectedRows.Count > 0
                && grid.SelectedRows.Cast<DataGridViewRow>().Any(r => r.Tag is PrivacyAppEntry e && e.IsAllowed);
        };

        btnRevoke.Click += (_, _) =>
        {
            var toRevoke = grid.SelectedRows.Cast<DataGridViewRow>()
                .Select(r => r.Tag as PrivacyAppEntry)
                .Where(e => e != null && e.IsAllowed)
                .Cast<PrivacyAppEntry>()
                .ToList();
            if (toRevoke.Count == 0) return;

            var confirm = MessageBox.Show(
                Strings.T($"Tắt quyền cho {toRevoke.Count} mục đã chọn? Ứng dụng liên quan sẽ không truy cập được nữa.", $"Revoke permission for {toRevoke.Count} selected item(s)? The related apps will lose access."),
                "Privacy Manager", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;

            int done = 0;
            foreach (var e in toRevoke)
                if (PrivacyManagerService.SetAllowed(e, false)) done++;

            AppDataService.WriteLog("PrivacyManager", "Revoke", $"{done}/{toRevoke.Count} entries revoked");
            LoadAll();
        };

        btnOpenSettings.Click += (_, _) =>
        {
            string cap = "general";
            if (grid.SelectedRows.Count > 0 && grid.SelectedRows[0].Tag is PrivacyAppEntry e) cap = e.Capability;
            PrivacyManagerService.OpenPrivacySettings(cap);
        };

        UiHelpers.StackTop(root, lblNote, toolbar, gridCard);
        return root;
    }
}
