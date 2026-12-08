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

internal static class TabOneClick
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };

        List<RegistryIssue> scannedIssues = new();
        List<TrackItem> scannedTracks = new();
        List<TempItem> scannedTemps = new();

        var healthCard = BuildHealthScoreCard(root);

        var modulesCard = new Guna2Panel
        {
            Dock = DockStyle.Top,
            Height = 165,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 8,
            FillColor = Theme.CardBg,
            Padding = new Padding(16, 12, 16, 12)
        };

        (CheckBox chk, Label badge) AddModuleRow(Panel parent, string text, int top)
        {
            var row = new Panel { Location = new Point(16, top), Height = 36, Width = parent.Width - 32, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            var chk = new CheckBox { Text = text, Checked = true, AutoSize = true, Font = Theme.FontBase, Location = new Point(6, 6) };
            var badge = new Label
            {
                Text = Strings.T("Sẵn sàng", "Ready"),
                Font = Theme.FontSmall,
                ForeColor = Theme.MutedText,
                AutoSize = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            row.Resize += (_, _) => badge.Location = new Point(row.Width - badge.PreferredWidth, 8);
            badge.Location = new Point(row.Width - badge.PreferredWidth, 8);
            row.Controls.Add(chk);
            row.Controls.Add(badge);
            parent.Controls.Add(row);
            return (chk, badge);
        }

        var (chkReg, badgeReg) = AddModuleRow(modulesCard, "🗂️ Registry Cleaner (MUI Cache, App Paths, SharedDLLs, Unused Software)", 16);
        var (chkTracks, badgeTracks) = AddModuleRow(modulesCard, "👁️ Tracks Eraser (Windows Recent, Browser History/Cache, Plug-in MRU)", 60);
        var (chkTemp, badgeTemp) = AddModuleRow(modulesCard, "🗑️ " + Strings.T("Dọn file tạm (Temp hệ thống/người dùng, Cache trình duyệt & ứng dụng)", "Temporary Files Cleaner (System/User Temp, Browser & App Cache)"), 104);

        var actionBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 56,
            FlowDirection = FlowDirection.LeftToRight,
            Padding = new Padding(0, 10, 0, 6)
        };
        var btnScan = Button("🔍 Scan for Issues", ButtonKind.Primary);
        btnScan.Size = new Size(170, 38);
        var btnRepair = Button("🔧 Repair Problems", ButtonKind.Danger, enabled: false);
        btnRepair.Size = new Size(170, 38);
        actionBar.Controls.AddRange(new Control[] { btnScan, btnRepair });

        var lblSummary = SectionLabel(Strings.T("Bấm Scan for Issues để kiểm tra hệ thống trước khi sửa.", "Click Scan for Issues to check your system before repairing."));

        var logBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.CardBg,
            Font = Theme.FontSmall
        };

        var logCard = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 8,
            FillColor = Theme.CardBg,
            Padding = new Padding(10)
        };
        logCard.Controls.Add(logBox);

        void Log(string msg) => logBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {msg}{Environment.NewLine}");

        void SetBadge(Label badge, string text, Color color)
        {
            badge.Text = text;
            badge.ForeColor = color;
            if (badge.Parent != null)
                badge.Location = new Point(badge.Parent.Width - badge.PreferredWidth, 8);
        }

        btnScan.Click += async (_, _) =>
        {
            btnScan.Enabled = false;
            btnRepair.Enabled = false;
            logBox.Clear();
            scannedIssues.Clear();
            scannedTracks.Clear();
            scannedTemps.Clear();

            int totalFound = 0;

            try
            {
                if (chkReg.Checked)
                {
                    SetBadge(badgeReg, Strings.T("Đang quét...", "Scanning..."), Theme.Primary);
                    Log(Strings.T("Đang quét Registry...", "Scanning Registry..."));
                    var sections = RegistryCleanerService.AllSections.Select(s => s.Section);
                    scannedIssues = await RegistryCleanerService.ScanAsync(sections);
                    if (root.IsDisposed) return;
                    totalFound += scannedIssues.Count;
                    SetBadge(badgeReg, Strings.T($"{scannedIssues.Count} vấn đề", $"{scannedIssues.Count} issues"), scannedIssues.Count > 0 ? Theme.Danger : Theme.Success);
                    Log(Strings.T($"Registry Cleaner: tìm thấy {scannedIssues.Count} vấn đề.", $"Registry Cleaner: found {scannedIssues.Count} issues."));
                }
                else SetBadge(badgeReg, Strings.T("Bỏ qua", "Skipped"), Theme.MutedText);

                if (chkTracks.Checked)
                {
                    SetBadge(badgeTracks, Strings.T("Đang quét...", "Scanning..."), Theme.Primary);
                    Log(Strings.T("Đang quét Tracks...", "Scanning Tracks..."));
                    scannedTracks = TracksEraserService.GetAllItems();
                    await TracksEraserService.ScanAsync(scannedTracks);
                    if (root.IsDisposed) return;
                    int trackCount = scannedTracks.Where(t => t.IsSelected).Sum(t => t.FoundItems);
                    long trackBytes = scannedTracks.Where(t => t.IsSelected).Sum(t => t.FoundBytes);
                    totalFound += trackCount;
                    SetBadge(badgeTracks, Strings.T($"{trackCount} mục ({trackBytes / 1024.0:F1} KB)", $"{trackCount} items ({trackBytes / 1024.0:F1} KB)"), trackCount > 0 ? Theme.Danger : Theme.Success);
                    Log(Strings.T($"Tracks Eraser: tìm thấy {trackCount} mục ({trackBytes / 1024.0:F1} KB).", $"Tracks Eraser: found {trackCount} items ({trackBytes / 1024.0:F1} KB)."));
                }
                else SetBadge(badgeTracks, Strings.T("Bỏ qua", "Skipped"), Theme.MutedText);

                if (chkTemp.Checked)
                {
                    SetBadge(badgeTemp, Strings.T("Đang quét...", "Scanning..."), Theme.Primary);
                    Log(Strings.T("Đang quét Temp Files...", "Scanning Temp Files..."));
                    scannedTemps = TempCleanerService.GetAllItems();
                    await TempCleanerService.ScanAsync(scannedTemps);
                    if (root.IsDisposed) return;
                    int tempCount = scannedTemps.Where(t => t.IsSelected).Sum(t => t.FoundFiles);
                    long tempBytes = scannedTemps.Where(t => t.IsSelected).Sum(t => t.FoundBytes);
                    totalFound += tempCount;
                    SetBadge(badgeTemp, $"{tempCount} files ({tempBytes / (1024.0 * 1024.0):F1} MB)", tempCount > 0 ? Theme.Danger : Theme.Success);
                    Log(Strings.T($"Temp Files: tìm thấy {tempCount} files ({tempBytes / (1024.0 * 1024.0):F1} MB).", $"Temp Files: found {tempCount} files ({tempBytes / (1024.0 * 1024.0):F1} MB)."));
                }
                else SetBadge(badgeTemp, Strings.T("Bỏ qua", "Skipped"), Theme.MutedText);

                lblSummary.Text = totalFound > 0
                    ? Strings.T($"Tìm thấy tổng cộng {totalFound} vấn đề. Bấm Repair Problems để dọn dẹp.", $"Found a total of {totalFound} issues. Click Repair Problems to clean up.")
                    : Strings.T("Hệ thống sạch sẽ, không phát hiện vấn đề nào.", "Your system is clean, no issues detected.");
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    Log(Strings.T($"Lỗi khi quét: {ex.Message}", $"Scan error: {ex.Message}"));
            }
            finally
            {
                if (!root.IsDisposed)
                {
                    btnScan.Enabled = true;
                    btnRepair.Enabled = totalFound > 0;
                }
            }
        };

        btnRepair.Click += async (_, _) =>
        {
            if ((chkTracks.Checked || chkTemp.Checked) && !BrowserProcessHelper.PromptAndCloseIfRunning(root.FindForm()))
                return;

            btnScan.Enabled = false;
            btnRepair.Enabled = false;
            Log(Strings.T("Bắt đầu Repair Problems...", "Starting Repair Problems..."));

            try
            {
                if (chkReg.Checked && scannedIssues.Count > 0)
                {
                    var res = await RegistryCleanerService.CleanAsync(scannedIssues);
                    if (root.IsDisposed) return;
                    SetBadge(badgeReg, res.FailedCount > 0
                        ? Strings.T($"Fix {res.FixedCount} (lỗi {res.FailedCount})", $"Fixed {res.FixedCount} (failed {res.FailedCount})")
                        : Strings.T($"Đã fix {res.FixedCount}", $"Fixed {res.FixedCount}"), Theme.Success);
                    Log(Strings.T($"Registry: đã fix {res.FixedCount} mục, không thể xóa {res.FailedCount} mục (Backup: {res.BackupFilePath}).", $"Registry: fixed {res.FixedCount} items, could not remove {res.FailedCount} items (Backup: {res.BackupFilePath})."));
                    AppDataService.WriteLog("1-Click", "Registry", $"Fixed {res.FixedCount}, Failed {res.FailedCount}");
                }

                if (chkTracks.Checked && scannedTracks.Count > 0)
                {
                    if (scannedTracks.Any(t => t.IsSelected && t.IsSpecialClipboard))
                    {
                        try { Clipboard.Clear(); } catch { }
                    }
                    var (cleaned, freed) = await TracksEraserService.CleanAsync(scannedTracks);
                    if (root.IsDisposed) return;
                    SetBadge(badgeTracks, Strings.T($"Đã xóa {cleaned}", $"Cleaned {cleaned}"), Theme.Success);
                    Log(Strings.T($"Tracks: đã xóa {cleaned} dấu vết ({freed / 1024.0:F1} KB).", $"Tracks: cleaned {cleaned} traces ({freed / 1024.0:F1} KB)."));
                    AppDataService.WriteLog("1-Click", "Tracks", $"Cleaned {cleaned} items");
                }

                if (chkTemp.Checked && scannedTemps.Count > 0)
                {
                    var (deleted, freed, skipped) = await TempCleanerService.CleanAsync(scannedTemps);
                    if (root.IsDisposed) return;
                    string skipText = skipped > 0 ? Strings.T($" (bỏ qua {skipped} đang khóa)", $" (skipped {skipped} in use)") : "";
                    SetBadge(badgeTemp, Strings.T($"Đã xóa {deleted}{skipText}", $"Deleted {deleted}{skipText}"), Theme.Success);
                    Log(Strings.T($"Temp Files: đã xóa {deleted} files ({freed / (1024.0 * 1024.0):F1} MB){skipText}.", $"Temp Files: deleted {deleted} files ({freed / (1024.0 * 1024.0):F1} MB){skipText}."));
                    AppDataService.WriteLog("1-Click", "Temp", $"Deleted {deleted} files, Skipped {skipped} in-use");
                }

                lblSummary.Text = Strings.T("Hoàn tất Repair Problems!", "Repair Problems complete!");
                Log(Strings.T("Hoàn tất!", "Done!"));
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    Log(Strings.T($"Lỗi khi sửa: {ex.Message}", $"Repair error: {ex.Message}"));
            }
            finally
            {
                if (!root.IsDisposed) btnScan.Enabled = true;
            }
        };

        root.Controls.Add(logCard);
        root.Controls.Add(lblSummary);
        root.Controls.Add(actionBar);
        root.Controls.Add(modulesCard);
        root.Controls.Add(healthCard);
        return root;
    }

    private static Guna2Panel BuildHealthScoreCard(Panel root)
    {
        var card = new Guna2Panel
        {
            Dock = DockStyle.Top,
            Height = 150,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 8,
            FillColor = Theme.CardBg,
            Padding = new Padding(16, 12, 16, 12),
            Margin = new Padding(0, 0, 0, 12),
        };

        var lblTitle = CardTitle(Strings.T("💯 Điểm sức khỏe hệ thống", "💯 System Health Score"));

        var scorePanel = new Panel { Dock = DockStyle.Left, Width = 110, Padding = new Padding(6, 2, 6, 8) };
        var lblScore = new Label
        {
            Text = "--",
            Font = Theme.FontScoreNumber,
            ForeColor = Theme.Primary,
            Dock = DockStyle.Top,
            Height = 46,
            TextAlign = ContentAlignment.BottomCenter,
        };
        var lblScoreCaption = new Label
        {
            Text = Strings.T("Đang tính...", "Calculating..."),
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            Dock = DockStyle.Top,
            Height = 20,
            Margin = new Padding(0, 2, 0, 0),
            TextAlign = ContentAlignment.MiddleCenter,
        };
        var btnRefresh = Button(Strings.T("🔄 Làm mới", "🔄 Refresh"));
        btnRefresh.Dock = DockStyle.Top;
        btnRefresh.Height = 24;
        var btnSpacer = new Panel { Dock = DockStyle.Top, Height = 2 };

        StackTop(scorePanel, lblScore, lblScoreCaption, btnSpacer, btnRefresh);

        Label MiniBar(string caption)
        {
            return new Label
            {
                Text = $"{caption}: --",
                Font = Theme.FontSmall,
                ForeColor = Theme.TitleText,
                Dock = DockStyle.Top,
                Height = 22,
            };
        }

        var lblRam = MiniBar(Strings.T("🧠 RAM", "🧠 RAM"));
        var lblDisk = MiniBar(Strings.T("💾 Ổ đĩa", "💾 Disk"));
        var lblStartup = MiniBar(Strings.T("🚀 Khởi động", "🚀 Startup"));
        var lblServices = MiniBar(Strings.T("🛠️ Service", "🛠️ Services"));

        var detailPanel = new Panel { Dock = DockStyle.Left, Width = 170, Padding = new Padding(12, 0, 0, 0) };
        StackTop(detailPanel, lblRam, lblDisk, lblStartup, lblServices);

        var tipsBox = new Label
        {
            Dock = DockStyle.Fill,
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            Text = Strings.T("Đang phân tích hệ thống...", "Analyzing your system..."),
            TextAlign = ContentAlignment.TopLeft,
        };

        var bodyRow = new Panel { Dock = DockStyle.Fill };
        bodyRow.Controls.Add(tipsBox);
        bodyRow.Controls.Add(detailPanel);
        bodyRow.Controls.Add(scorePanel);

        StackTop(card, lblTitle, bodyRow);

        async void RefreshHealth()
        {
            if (card.IsDisposed) return;
            btnRefresh.Enabled = false;
            try
            {
                var report = await HealthScoreService.ComputeAsync();
                if (root.IsDisposed) return;

                lblScore.Text = report.Score.ToString();
                var (color, caption) = report.Score switch
                {
                    >= 80 => (Theme.Success, Strings.T("Tốt", "Good")),
                    >= 50 => (Theme.Warning, Strings.T("Trung bình", "Fair")),
                    _ => (Theme.Danger, Strings.T("Cần tối ưu", "Needs attention")),
                };
                lblScore.ForeColor = color;
                lblScoreCaption.Text = caption;

                lblRam.Text = Strings.T($"🧠 RAM: {report.RamUsedPercent}% đang dùng", $"🧠 RAM: {report.RamUsedPercent}% used");
                lblDisk.Text = Strings.T($"💾 Ổ đĩa: {report.DiskFreePercent:F0}% trống", $"💾 Disk: {report.DiskFreePercent:F0}% free");
                lblStartup.Text = Strings.T($"🚀 Khởi động: {report.StartupEnabledCount} mục", $"🚀 Startup: {report.StartupEnabledCount} items");
                lblServices.Text = Strings.T($"🛠️ Service: {report.ServicesOptimizable} chưa tối ưu", $"🛠️ Services: {report.ServicesOptimizable} unoptimized");

                tipsBox.Text = string.Join(Environment.NewLine, report.Tips.Select(t => "• " + t));
            }
            catch { }
            finally
            {
                if (!root.IsDisposed) btnRefresh.Enabled = true;
            }
        }

        RefreshHealth();
        btnRefresh.Click += (_, _) => RefreshHealth();

        return card;
    }
}
