using frm_cleanup.Core;
using frm_cleanup.UI;
using System;
using System.Drawing;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabHotkeyManager
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };

        var btnRescan = Button(Strings.T("↻ Quét lại", "↻ Rescan"), ButtonKind.Primary);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 0, 0, 8) };
        toolbar.Controls.Add(btnRescan);

        var lblNote = SectionLabel(Strings.T(
            "Windows không có cách để liệt kê mọi hotkey mà các app tự đăng ký (vd Alt+Space của một app nào đó) - " +
            "danh sách dưới đây chỉ gồm hotkey gán trên shortcut (.lnk) ở Desktop/Start Menu và hotkey các module PowerToys, " +
            "cộng với hotkey riêng của WinClean. Không đầy đủ 100% nhưng là những gì có thể dò được một cách an toàn.",
            "Windows has no way to list every hotkey an app registers for itself (e.g. some app's Alt+Space) - " +
            "the list below only covers hotkeys assigned on Desktop/Start Menu shortcuts (.lnk) and PowerToys module hotkeys, " +
            "plus WinClean's own hotkey. Not 100% complete, but it's what can be safely detected."));

        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            ReadOnly = true,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BackgroundColor = Theme.CardBg,
            BorderStyle = BorderStyle.None,
        };
        grid.Columns.Add("hotkey", Strings.T("Hotkey", "Hotkey"));
        grid.Columns.Add("target", Strings.T("Gọi app / chức năng", "Opens app / function"));
        grid.Columns.Add("source", Strings.T("Nguồn", "Source"));
        grid.Columns[0].FillWeight = 25;
        grid.Columns[1].FillWeight = 50;
        grid.Columns[2].FillWeight = 25;

        var lblStatus = SectionLabel("");

        async void RefreshNow()
        {
            if (root.IsDisposed) return;
            btnRescan.Enabled = false;
            lblStatus.Text = Strings.T("Đang quét...", "Scanning...");

            var entries = await HotkeyManagerService.ScanAsync();
            if (root.IsDisposed) return;

            grid.Rows.Clear();
            foreach (var e in entries)
                grid.Rows.Add(e.Hotkey, e.Target, e.Source);

            lblStatus.Text = Strings.T($"Tìm thấy {entries.Count} hotkey.", $"Found {entries.Count} hotkeys.");
            AppDataService.WriteLog("HotkeyManager", "Scan", $"count={entries.Count}");
            btnRescan.Enabled = true;
        }

        btnRescan.Click += (_, _) => RefreshNow();
        root.VisibleChanged += (_, _) => { if (root.Visible && grid.Rows.Count == 0) RefreshNow(); };

        root.Controls.Add(grid);
        root.Controls.Add(lblStatus);
        root.Controls.Add(lblNote);
        root.Controls.Add(toolbar);
        return root;
    }
}
