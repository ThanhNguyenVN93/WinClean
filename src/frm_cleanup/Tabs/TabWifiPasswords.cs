using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Drawing;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabWifiPasswords
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };

        var btnRescan = Button(Strings.T("🔄 Quét lại", "🔄 Rescan"), ButtonKind.Primary);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 0, 0, 8) };
        toolbar.Controls.Add(btnRescan);

        var lblNote = SectionLabel(Strings.T(
            "Chỉ hiện các mạng Wi-Fi mà CHÍNH máy này đã từng kết nối và lưu lại — tiện khi cần chia sẻ Wi-Fi cho người khác mà quên mật khẩu.",
            "Only shows Wi-Fi networks THIS PC has connected to and saved — handy when you need to share your Wi-Fi password and forgot it."));

        var cardsPanel = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var lblStatus = SectionLabel("");

        bool isRefreshing = false;
        async void RefreshNow()
        {
            if (root.IsDisposed || isRefreshing) return;
            isRefreshing = true;
            btnRescan.Enabled = false;
            lblStatus.Text = Strings.T("Đang quét...", "Scanning...");

            try
            {
                var profiles = await WifiPasswordService.GetProfilesAsync();
                if (root.IsDisposed) return;

                var oldCards = cardsPanel.Controls.Cast<Control>().ToList();
                cardsPanel.Controls.Clear();
                foreach (var c in oldCards) c.Dispose();
            var cards = new Guna2Panel[profiles.Count];
            for (int i = 0; i < profiles.Count; i++)
            {
                var p = profiles[i];
                var card = new Guna2Panel
                {
                    Dock = DockStyle.Top,
                    Height = 64,
                    BorderThickness = 0,
                    BorderRadius = 8,
                    FillColor = Theme.CardBg,
                    Padding = new Padding(14, 8, 14, 8),
                    Margin = new Padding(0, 0, 0, 10),
                };

                var btnCopy = Button(Strings.T("📋 Copy", "📋 Copy"), ButtonKind.Default);
                btnCopy.Dock = DockStyle.Right;
                btnCopy.Width = 90;
                btnCopy.Margin = new Padding(8, 0, 0, 0);
                btnCopy.Enabled = !string.IsNullOrEmpty(p.Password);

                var lblPassword = new Label
                {
                    Dock = DockStyle.Right,
                    Width = 160,
                    Font = Theme.FontBase,
                    ForeColor = Theme.MutedText,
                    TextAlign = ContentAlignment.MiddleRight,
                    Text = "••••••••",
                    Tag = p.Password,
                    Cursor = Cursors.Hand,
                };
                bool revealed = false;
                void ToggleReveal()
                {
                    if (string.IsNullOrEmpty(p.Password)) return;
                    revealed = !revealed;
                    lblPassword.Text = revealed ? p.Password : "••••••••";
                    lblPassword.ForeColor = revealed ? Theme.TitleText : Theme.MutedText;
                }
                lblPassword.Click += (_, _) => ToggleReveal();
                if (string.IsNullOrEmpty(p.Password)) lblPassword.Text = Strings.T("(mạng mở)", "(open network)");

                var infoPanel = new Panel { Dock = DockStyle.Fill };
                var lblName = new Label { Dock = DockStyle.Top, Height = 24, Font = Theme.FontCardTitle, ForeColor = Theme.TitleText, Text = "📶 " + p.Name, AutoEllipsis = true };
                var lblAuth = new Label { Dock = DockStyle.Top, Height = 20, Font = Theme.FontSmall, ForeColor = Theme.MutedText, Text = p.Authentication, AutoEllipsis = true };
                infoPanel.Controls.Add(lblAuth);
                infoPanel.Controls.Add(lblName);

                card.Controls.Add(infoPanel);
                card.Controls.Add(lblPassword);
                card.Controls.Add(btnCopy);

                btnCopy.Click += (_, _) =>
                {
                    if (string.IsNullOrEmpty(p.Password)) return;
                    try
                    {
                        Clipboard.SetText(p.Password);
                        AppDataService.WriteLog("WifiPasswords", "CopyPassword", p.Name);
                    }
                    catch { /* clipboard có thể đang bị app khác khóa tạm thời */ }
                };

                cards[i] = card;
            }
            UiHelpers.StackTop(cardsPanel, cards);

                lblStatus.Text = profiles.Count == 0
                    ? Strings.T("Không tìm thấy mạng Wi-Fi nào đã lưu.", "No saved Wi-Fi networks found.")
                    : Strings.T($"Tìm thấy {profiles.Count} mạng Wi-Fi đã lưu. Bấm vào mật khẩu để hiện/ẩn.", $"Found {profiles.Count} saved Wi-Fi networks. Click the password to show/hide it.");
                AppDataService.WriteLog("WifiPasswords", "Scan", $"count={profiles.Count}");
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    lblStatus.Text = Strings.T($"Lỗi khi quét: {ex.Message}", $"Scan error: {ex.Message}");
            }
            finally
            {
                isRefreshing = false;
                if (!root.IsDisposed) btnRescan.Enabled = true;
            }
        }

        btnRescan.Click += (_, _) => RefreshNow();
        root.VisibleChanged += (_, _) => { if (root.Visible && cardsPanel.Controls.Count == 0) RefreshNow(); };

        root.Controls.Add(cardsPanel);
        root.Controls.Add(lblStatus);
        root.Controls.Add(lblNote);
        root.Controls.Add(toolbar);
        return root;
    }
}
