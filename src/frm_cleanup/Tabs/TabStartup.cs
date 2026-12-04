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

        var btnRefresh = Button(Strings.T("🔄 Làm mới", "🔄 Refresh"), ButtonKind.Primary);
        var btnToggle = Button(Strings.T("⏯ Bật / Tắt", "⏯ Enable / Disable"));
        var btnDelete = Button(Strings.T("🗑 Xóa", "🗑 Delete"), ButtonKind.Danger);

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

        root.Controls.Add(card);
        root.Controls.Add(lblStatus);
        root.Controls.Add(toolbar);
        return root;
    }
}
