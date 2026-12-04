using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabGameMode
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };

        var lblStatus = SectionLabel(Strings.T("Đang kiểm tra Power Plan hiện tại...", "Checking current Power Plan..."));

        var card = Card();
        card.Dock = DockStyle.Top;
        card.AutoSize = true;

        var toggle = new Guna2ToggleSwitch { Enabled = false };
        var row = SettingRow(
            Strings.T("🎮 Chế độ Hiệu năng cao", "🎮 High Performance Mode"),
            Strings.T("Bật để chuyển Power Plan sang Hiệu năng cao (chơi game, làm nặng). Tắt để về Cân bằng (tiết kiệm điện, mát máy hơn).",
                      "Turn on to switch to the High Performance power plan (gaming, heavy work). Turn off for Balanced (power saving, cooler)."),
            toggle);
        row.Height = 70;
        card.Controls.Add(row);

        bool syncing = false;

        void ApplyModeToUi(PowerModeKind mode)
        {
            syncing = true;
            toggle.Checked = mode == PowerModeKind.HighPerformance;
            lblStatus.Text = mode switch
            {
                PowerModeKind.HighPerformance => Strings.T("🚀 Đang bật: Hiệu năng cao", "🚀 Currently: High Performance"),
                PowerModeKind.Balanced => Strings.T("⚖️ Đang bật: Cân bằng", "⚖️ Currently: Balanced"),
                _ => Strings.T("❓ Đang dùng Power Plan khác (không phải Hiệu năng cao / Cân bằng)", "❓ Using a different Power Plan (not High Performance / Balanced)")
            };
            syncing = false;
        }

        async void RefreshState()
        {
            toggle.Enabled = false;
            var mode = await PerformanceModeService.GetCurrentModeAsync();
            if (root.IsDisposed) return;
            ApplyModeToUi(mode);
            toggle.Enabled = true;
        }

        toggle.CheckedChanged += async (_, _) =>
        {
            if (syncing) return;
            toggle.Enabled = false;
            var target = toggle.Checked ? PowerModeKind.HighPerformance : PowerModeKind.Balanced;
            bool ok = await PerformanceModeService.SetModeAsync(target);
            if (root.IsDisposed) return;

            if (ok)
            {
                AppDataService.WriteLog("PerformanceMode", "Switch", target.ToString());
            }
            else
            {
                MessageBox.Show(
                    Strings.T("Không thể chuyển chế độ (có thể cần quyền Admin).", "Could not switch mode (Administrator privileges may be required)."),
                    "Game/Performance Mode", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            RefreshState();
        };

        // ---- Game Booster: tự phát hiện game chạy toàn màn hình, không cần người dùng tự bấm bắt đầu ----
        var boosterCard = Card();
        boosterCard.Dock = DockStyle.Top;
        boosterCard.AutoSize = true;
        boosterCard.Margin = new Padding(0, 12, 0, 0);

        var boosterToggle = new Guna2ToggleSwitch();
        var boosterRow = SettingRow(
            Strings.T("🚀 Game Booster tự động", "🚀 Automatic Game Booster"),
            Strings.T("Tự phát hiện khi có game chạy toàn màn hình: tạm hạ độ ưu tiên + dọn RAM app nền, chuyển Hiệu năng cao. Tự khôi phục khi thoát game, không cần thao tác gì thêm.",
                      "Auto-detects a fullscreen game: temporarily lowers priority + trims RAM of background apps, switches to High Performance. Auto-restores everything when the game exits - no extra steps."),
            boosterToggle);
        boosterRow.Height = 70;
        boosterCard.Controls.Add(boosterRow);

        var lblBoostStatus = SectionLabel(Strings.T("⚪ Đang tắt - bật lên để tự động theo dõi", "⚪ Off - turn on to start auto-monitoring"));

        var boosterTimer = new System.Windows.Forms.Timer { Interval = 3000 };
        bool isBoosted = false;
        bool tickRunning = false;
        string? boostedGameName = null;
        PowerModeKind? previousMode = null;
        var originalPriorities = new Dictionary<int, ProcessPriorityClass>();

        async System.Threading.Tasks.Task StopBoostIfActiveAsync()
        {
            if (!isBoosted) return;
            isBoosted = false;
            string? oldGame = boostedGameName;
            boostedGameName = null;
            GameBoosterService.RevertBoost(originalPriorities);
            if (previousMode is { } mode and not PowerModeKind.Unknown)
                await PerformanceModeService.SetModeAsync(mode);
            if (root.IsDisposed) return;
            AppDataService.WriteLog("GameBooster", "Revert", oldGame ?? "");
            lblBoostStatus.Text = Strings.T($"⚪ Đã thoát {oldGame} - đã khôi phục bình thường", $"⚪ {oldGame} exited - restored to normal");
        }

        boosterTimer.Tick += async (_, _) =>
        {
            if (tickRunning || root.IsDisposed) return;
            tickRunning = true;
            try
            {
                var candidate = GameBoosterService.DetectFullscreenGame();

                if (candidate == null)
                {
                    await StopBoostIfActiveAsync();
                    return;
                }

                if (isBoosted && candidate.Value.ProcessName.Equals(boostedGameName, System.StringComparison.OrdinalIgnoreCase))
                    return; // vẫn đang chơi cùng 1 game, không cần làm lại

                if (isBoosted)
                    await StopBoostIfActiveAsync(); // đổi sang game/app toàn màn hình khác -> khôi phục trước rồi đánh giá lại
                if (root.IsDisposed || !boosterToggle.Checked) return;

                previousMode = await PerformanceModeService.GetCurrentModeAsync();
                if (root.IsDisposed || !boosterToggle.Checked) return;
                var result = GameBoosterService.ApplyBoost(candidate.Value.Pid, candidate.Value.ProcessName, originalPriorities);
                isBoosted = true;
                boostedGameName = candidate.Value.ProcessName;
                await PerformanceModeService.SetModeAsync(PowerModeKind.HighPerformance);
                if (root.IsDisposed) return;
                if (!boosterToggle.Checked)
                {
                    await StopBoostIfActiveAsync();
                    if (!root.IsDisposed && !boosterToggle.Checked)
                        lblBoostStatus.Text = Strings.T("⚪ Đang tắt - bật lên để tự động theo dõi", "⚪ Off - turn on to start auto-monitoring");
                    return;
                }
                AppDataService.WriteLog("GameBooster", "Boost", $"{result.GameProcessName}: {result.TrimmedProcesses} tiến trình, ~{result.FreedMb}MB");
                lblBoostStatus.Text = Strings.T(
                    $"🟢 Đang tăng tốc cho {result.GameProcessName} - hạ ưu tiên {result.TrimmedProcesses} tiến trình nền, giải phóng ~{result.FreedMb}MB RAM",
                    $"🟢 Boosting {result.GameProcessName} - lowered priority of {result.TrimmedProcesses} background processes, freed ~{result.FreedMb}MB RAM");
            }
            finally
            {
                tickRunning = false;
            }
        };

        boosterToggle.CheckedChanged += async (_, _) =>
        {
            if (boosterToggle.Checked)
            {
                boosterTimer.Start();
                lblBoostStatus.Text = Strings.T("👀 Đang theo dõi - chưa phát hiện game toàn màn hình", "👀 Watching - no fullscreen game detected yet");
            }
            else
            {
                boosterTimer.Stop();
                await StopBoostIfActiveAsync();
                if (!root.IsDisposed && !boosterToggle.Checked)
                    lblBoostStatus.Text = Strings.T("⚪ Đang tắt - bật lên để tự động theo dõi", "⚪ Off - turn on to start auto-monitoring");
            }

            var settings = AppDataService.LoadSettings();
            settings.GameBoosterEnabled = boosterToggle.Checked;
            AppDataService.SaveSettings(settings);
        };

        // Khôi phục trạng thái bật/tắt đã lưu từ lần trước - CheckedChanged ở trên sẽ tự Start() timer nếu cần.
        boosterToggle.Checked = AppDataService.LoadSettings().GameBoosterEnabled;

        root.Controls.Add(boosterCard);
        root.Controls.Add(lblBoostStatus);
        root.Controls.Add(card);
        root.Controls.Add(lblStatus);
        root.VisibleChanged += (_, _) => { if (root.Visible) RefreshState(); };
        root.Disposed += (_, _) => { boosterTimer.Stop(); boosterTimer.Dispose(); };

        return root;
    }
}
