using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabNetwork
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };

        var btnFlushDns = Button("🌐 Flush DNS", ButtonKind.Primary);
        var btnResetWinsock = Button(Strings.T("🔌 Reset Winsock", "🔌 Reset Winsock"));
        var btnResetTcpIp = Button(Strings.T("🧷 Reset TCP/IP", "🧷 Reset TCP/IP"));
        var btnDnsCloudflare = Button(Strings.T("☁️ DNS Cloudflare", "☁️ Cloudflare DNS"));
        var btnDnsGoogle = Button(Strings.T("🔎 DNS Google", "🔎 Google DNS"));
        var btnDnsRestore = Button(Strings.T("↩️ Khôi phục DNS (DHCP)", "↩️ Restore DNS (DHCP)"));

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Padding = new Padding(0, 0, 0, 8)
        };
        toolbar.Controls.AddRange(new Control[] { btnFlushDns, btnResetWinsock, btnResetTcpIp, btnDnsCloudflare, btnDnsGoogle, btnDnsRestore });

        var lblStatus = SectionLabel(Strings.T(
            "Tối ưu mạng: làm mới DNS cache, reset Winsock/TCP-IP khi mạng chập chờn, hoặc đổi nhanh sang DNS công cộng.",
            "Optimize network: flush DNS cache, reset Winsock/TCP-IP when the connection is flaky, or quickly switch to a public DNS."));

        var card = Card();
        card.Dock = DockStyle.Fill;

        var info = new Label
        {
            Dock = DockStyle.Top,
            Text = Strings.T(
                "• Flush DNS: xóa cache DNS cũ, hữu ích khi trang web không load được đúng địa chỉ mới.\n" +
                "• Reset Winsock / TCP-IP: sửa lỗi mất mạng, không vào được Internet dù Wi-Fi vẫn kết nối (cần khởi động lại máy sau khi reset).\n" +
                "• DNS Cloudflare / Google: đổi sang DNS công cộng thường nhanh và ổn định hơn DNS mặc định của nhà mạng.\n" +
                "• Khôi phục DNS (DHCP): trả DNS về chế độ tự động nhận từ router/nhà mạng.",
                "• Flush DNS: clears the old DNS cache, useful when a site won't load its new address.\n" +
                "• Reset Winsock / TCP-IP: fixes lost internet access even though Wi-Fi is still connected (restart your PC afterwards).\n" +
                "• Cloudflare / Google DNS: switch to a public DNS that is often faster and more stable than your ISP's default.\n" +
                "• Restore DNS (DHCP): sets DNS back to automatic, assigned by your router/ISP."),
            Font = Theme.FontBase,
            ForeColor = Theme.MutedText,
            AutoSize = false,
            Height = 110,
        };
        card.Controls.Add(info);

        async Task RunNetworkAction(Func<Task<(bool Success, string Output)>> action, string logName, string runningMsg, string okMsg)
        {
            var allBtns = new[] { btnFlushDns, btnResetWinsock, btnResetTcpIp, btnDnsCloudflare, btnDnsGoogle, btnDnsRestore };
            foreach (var b in allBtns) b.Enabled = false;
            lblStatus.Text = runningMsg;

            var (ok, output) = await action();
            if (root.IsDisposed) return;

            AppDataService.WriteLog("Network", logName, ok ? "Success" : output, ok ? LogLevel.Info : LogLevel.Error);
            lblStatus.Text = ok ? okMsg : (string.IsNullOrWhiteSpace(output) ? Strings.T("Thất bại.", "Failed.") : output);

            if (!ok)
                MessageBox.Show(Strings.T("Thao tác có thể cần quyền Administrator.", "This action may require Administrator privileges."), "Network Optimizer", MessageBoxButtons.OK, MessageBoxIcon.Warning);

            foreach (var b in allBtns) b.Enabled = true;
        }

        btnFlushDns.Click += async (_, _) => await RunNetworkAction(SystemToolsService.FlushDnsAsync,
            "FlushDNS",
            Strings.T("Đang làm mới DNS cache...", "Flushing DNS cache..."),
            Strings.T("Đã Flush DNS thành công!", "Successfully flushed the DNS Resolver Cache!"));

        btnResetWinsock.Click += async (_, _) => await RunNetworkAction(SystemToolsService.ResetWinsockAsync,
            "ResetWinsock",
            Strings.T("Đang reset Winsock...", "Resetting Winsock..."),
            Strings.T("Đã reset Winsock! Hãy khởi động lại máy để áp dụng.", "Winsock reset! Please restart your computer to apply."));

        btnResetTcpIp.Click += async (_, _) => await RunNetworkAction(SystemToolsService.ResetTcpIpAsync,
            "ResetTcpIp",
            Strings.T("Đang reset TCP/IP...", "Resetting TCP/IP..."),
            Strings.T("Đã reset TCP/IP! Hãy khởi động lại máy để áp dụng.", "TCP/IP reset! Please restart your computer to apply."));

        btnDnsCloudflare.Click += async (_, _) => await RunNetworkAction(() => SystemToolsService.SetDnsAsync("1.1.1.1", "1.0.0.1"),
            "SetDnsCloudflare",
            Strings.T("Đang đổi DNS sang Cloudflare...", "Switching DNS to Cloudflare..."),
            Strings.T("Đã đổi DNS sang Cloudflare (1.1.1.1 / 1.0.0.1).", "DNS switched to Cloudflare (1.1.1.1 / 1.0.0.1)."));

        btnDnsGoogle.Click += async (_, _) => await RunNetworkAction(() => SystemToolsService.SetDnsAsync("8.8.8.8", "8.8.4.4"),
            "SetDnsGoogle",
            Strings.T("Đang đổi DNS sang Google...", "Switching DNS to Google..."),
            Strings.T("Đã đổi DNS sang Google (8.8.8.8 / 8.8.4.4).", "DNS switched to Google (8.8.8.8 / 8.8.4.4)."));

        btnDnsRestore.Click += async (_, _) => await RunNetworkAction(SystemToolsService.ResetDnsToDhcpAsync,
            "RestoreDnsDhcp",
            Strings.T("Đang khôi phục DNS tự động (DHCP)...", "Restoring automatic DNS (DHCP)..."),
            Strings.T("Đã khôi phục DNS về tự động (DHCP).", "DNS restored to automatic (DHCP)."));

        root.Controls.Add(card);
        root.Controls.Add(lblStatus);
        root.Controls.Add(toolbar);
        return root;
    }
}
