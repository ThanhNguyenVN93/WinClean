using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.Linq;
using System.ServiceProcess;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabAutoruns
{
    private static readonly (AutorunCategory Category, string ViLabel, string EnLabel, bool CanDisable, bool CanDelete)[] Tabs =
    {
        (AutorunCategory.RunKey, "Registry Run Key", "Registry Run Key", true, true),
        (AutorunCategory.StartupFolder, "Thư mục khởi động", "Startup Folder", false, true),
        (AutorunCategory.Service, "Dịch vụ tự động", "Automatic Services", true, false),
        (AutorunCategory.ScheduledTask, "Lịch tác vụ", "Scheduled Tasks", true, false),
        (AutorunCategory.ShellExtension, "Menu chuột phải", "Shell Extensions", false, true),
    };

    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var entries = new List<AutorunEntry>();

        var btnScan = Button(Strings.T("• Quét tất cả", "• Scan All"), ButtonKind.Primary);
        var chkUnsignedOnly = CheckBox(Strings.T("Chỉ hiện mục chưa ký số", "Show unsigned items only"), false);

        var topToolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Padding = new Padding(0, 0, 0, 8)
        };
        topToolbar.Controls.AddRange(new Control[] { btnScan, chkUnsignedOnly });

        var lblOverallStatus = SectionLabel(Strings.T(
            "5 bảng dưới đây gộp mọi nơi phần mềm có thể tự khởi động, giống Sysinternals Autoruns. ❓ = chưa ký số, cần cẩn trọng.",
            "The 5 tables below combine every place software can auto-start, like Sysinternals Autoruns. ❓ = unsigned, be cautious."));

        var subTabBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 36,
            AutoSize = false,
            Padding = new Padding(0, 0, 0, 4)
        };

        var contentHost = new Panel { Dock = DockStyle.Fill };

        var panes = new Dictionary<AutorunCategory, (Panel Pane, DataGridView Grid, Label Status)>();
        var subTabButtons = new Dictionary<AutorunCategory, Guna2Button>();

        string SignedLabel(bool? signed) => signed switch { true => "✓", false => "❓", _ => "—" };

        void ShowCategory(AutorunCategory category)
        {
            foreach (var (cat, pane) in panes.Select(p => (p.Key, p.Value.Pane)))
                pane.Visible = cat == category;
            foreach (var (cat, btn) in subTabButtons)
                btn.FillColor = cat == category ? Theme.Primary : Theme.BtnBg;
            foreach (var (cat, btn) in subTabButtons)
                btn.ForeColor = cat == category ? System.Drawing.Color.White : Theme.BtnText;
        }

        void PopulatePane(AutorunCategory category)
        {
            var (_, grid, status) = panes[category];
            grid.Rows.Clear();
            var list = entries.Where(e => e.Category == category);
            if (chkUnsignedOnly.Checked) list = list.Where(e => e.IsSigned != true);
            var items = list.ToList();

            foreach (var e in items)
            {
                int idx = grid.Rows.Add(SignedLabel(e.IsSigned), e.Name, e.Publisher, e.Location);
                grid.Rows[idx].Tag = e;
                if (e.IsSigned == false)
                    foreach (DataGridViewCell cell in grid.Rows[idx].Cells)
                        cell.Style.ForeColor = Theme.Warning;
            }
            status.Text = Strings.T($"{items.Count} mục ({items.Count(x => x.IsSigned == false)} chưa ký số).",
                $"{items.Count} item(s) ({items.Count(x => x.IsSigned == false)} unsigned).");
        }

        void PopulateAll()
        {
            foreach (var (category, _, _, _, _) in Tabs)
                PopulatePane(category);
            lblOverallStatus.Text = Strings.T(
                $"Tổng {entries.Count} mục tự khởi động ({entries.Count(x => x.IsSigned == false)} chưa ký số).",
                $"Total {entries.Count} autostart items ({entries.Count(x => x.IsSigned == false)} unsigned).");
        }

        async void RefreshAll()
        {
            btnScan.Enabled = false;
            lblOverallStatus.Text = Strings.T("Đang quét toàn bộ nguồn tự khởi động...", "Scanning all autostart sources...");
            try
            {
                entries = await AutorunsService.GetAllAsync();
                if (root.IsDisposed) return;
                PopulateAll();
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    lblOverallStatus.Text = Strings.T($"Lỗi khi quét: {ex.Message}", $"Scan error: {ex.Message}");
            }
            finally
            {
                if (!root.IsDisposed) btnScan.Enabled = true;
            }
        }

        foreach (var (category, viLabel, enLabel, canDisable, canDelete) in Tabs)
        {
            var pane = new Panel { Dock = DockStyle.Fill, Visible = false };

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
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Ký số", "Signed"), ReadOnly = true, FillWeight = 8 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tên", "Name"), ReadOnly = true, FillWeight = 26 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Nhà phát hành", "Publisher"), ReadOnly = true, FillWeight = 22 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Vị trí / Lệnh", "Location / Command"), ReadOnly = true, FillWeight = 44 });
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

            var status = SectionLabel("");
            var paneToolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(0, 0, 0, 6)
            };

            List<AutorunEntry> SelectedInPane() =>
                grid.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Tag as AutorunEntry).Where(e => e != null).Select(e => e!).ToList();

            if (canDisable)
            {
                var btnDisable = Button(Strings.T("• Tắt mục đã chọn", "• Disable Selected"));
                btnDisable.Click += async (_, _) =>
                {
                    var sel = SelectedInPane();
                    if (sel.Count == 0) return;

                    var confirm = MessageBox.Show(
                        Strings.T($"Tắt {sel.Count} mục đã chọn? Có thể bật lại bất cứ lúc nào.", $"Disable {sel.Count} selected items? You can re-enable them anytime."),
                        "Autoruns", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    if (confirm != DialogResult.Yes) return;

                    int done = 0;
                    foreach (var e in sel)
                    {
                        bool ok = e.Category switch
                        {
                            AutorunCategory.RunKey => e.Source is StartupEntry se && StartupManagerService.SetEnabled(se, false),
                            AutorunCategory.Service => e.Source is ServiceController sc && await ServiceOptimizerService.SetStartModeAsync(sc.ServiceName, ServiceStartMode.Disabled),
                            AutorunCategory.ScheduledTask => e.Source is ScheduledTaskItem ti && await ScheduledTaskService.SetEnabledAsync(ti.Path, false),
                            _ => false,
                        };
                        if (ok)
                        {
                            done++;
                            AppDataService.WriteLog("Autoruns", "Disable", $"{e.CategoryLabel}: {e.Name}");
                        }
                    }
                    if (!root.IsDisposed)
                    {
                        status.Text = Strings.T($"Đã tắt {done}/{sel.Count} mục.", $"Disabled {done}/{sel.Count} items.");
                        RefreshAll();
                    }
                };
                paneToolbar.Controls.Add(btnDisable);
            }

            if (canDelete)
            {
                var btnDelete = Button(Strings.T("✕ Xóa mục đã chọn", "✕ Delete Selected"), ButtonKind.Danger);
                btnDelete.Click += (_, _) =>
                {
                    var sel = SelectedInPane();
                    if (sel.Count == 0) return;

                    var confirm = MessageBox.Show(
                        Strings.T($"Xóa vĩnh viễn {sel.Count} mục đã chọn? Không thể hoàn tác.", $"Permanently delete {sel.Count} selected items? This cannot be undone."),
                        "Autoruns", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (confirm != DialogResult.Yes) return;

                    int done = 0;
                    foreach (var e in sel)
                    {
                        bool ok = e.Category switch
                        {
                            AutorunCategory.RunKey or AutorunCategory.StartupFolder => e.Source is StartupEntry se && StartupManagerService.DeleteEntry(se),
                            AutorunCategory.ShellExtension => e.Source is ContextMenuEntry cme && ContextMenuCleanerService.BackupAndDelete(cme) != null,
                            _ => false,
                        };
                        if (ok)
                        {
                            done++;
                            AppDataService.WriteLog("Autoruns", "Delete", $"{e.CategoryLabel}: {e.Name}");
                        }
                    }
                    if (!root.IsDisposed)
                    {
                        status.Text = Strings.T($"Đã xóa {done}/{sel.Count} mục.", $"Deleted {done}/{sel.Count} items.");
                        RefreshAll();
                    }
                };
                paneToolbar.Controls.Add(btnDelete);
            }

            UiHelpers.StackTop(pane, status, paneToolbar, card);
            contentHost.Controls.Add(pane);
            panes[category] = (pane, grid, status);

            var subBtn = Button(Strings.T(viLabel, enLabel));
            subBtn.Width = 150;
            subBtn.Margin = new Padding(0, 0, 6, 0);
            subBtn.Click += (_, _) => ShowCategory(category);
            subTabBar.Controls.Add(subBtn);
            subTabButtons[category] = subBtn;
        }

        chkUnsignedOnly.CheckedChanged += (_, _) => PopulateAll();
        btnScan.Click += (_, _) => RefreshAll();

        RefreshAll();
        ShowCategory(Tabs[0].Category);

        UiHelpers.StackTop(root, topToolbar, lblOverallStatus, subTabBar, contentHost);
        return root;
    }
}
