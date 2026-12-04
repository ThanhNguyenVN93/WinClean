using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabClipboardHistory
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var items = ClipboardHistoryService.Load();
        string? lastSeenText = items.Count > 0 ? items[0].Text : null;
        bool suppressNextCapture = false;

        var toggleMonitor = Toggle(AppDataService.LoadSettings().ClipboardHistoryEnabled);
        var toggleRow = SettingRow(
            Strings.T("📋 Theo dõi Clipboard", "📋 Monitor Clipboard"),
            Strings.T("Tự động lưu lại văn bản bạn copy để xem/dán lại sau. Dữ liệu chỉ lưu trên máy này.",
                      "Automatically saves text you copy so you can view/paste it again later. Data stays on this PC only."),
            toggleMonitor);
        toggleRow.Height = 54;

        var btnClear = Button(Strings.T("🧹 Xóa mục chưa ghim", "🧹 Clear Unpinned"), ButtonKind.Danger);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 10, 0, 8) };
        toolbar.Controls.Add(btnClear);

        var lblStatus = SectionLabel("");

        var cardsPanel = new Panel { Dock = DockStyle.Fill, AutoScroll = true };

        static string Preview(string text)
        {
            string flat = text.Replace("\r\n", " ⏎ ").Replace("\n", " ⏎ ");
            return flat.Length > 220 ? flat[..220] + "…" : flat;
        }

        void RenderList()
        {
            if (root.IsDisposed) return;
            var oldCards = cardsPanel.Controls.Cast<Control>().ToList();
            cardsPanel.Controls.Clear();
            foreach (var c in oldCards) c.Dispose();

            var cards = new Guna2Panel[items.Count];
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var card = new Guna2Panel
                {
                    Dock = DockStyle.Top,
                    Height = 54,
                    BorderThickness = 0,
                    BorderRadius = 8,
                    FillColor = item.Pinned ? Theme.NavActiveBg : Theme.CardBg,
                    Padding = new Padding(14, 10, 14, 10),
                    Margin = new Padding(0, 0, 0, 10),
                    Cursor = Cursors.Hand,
                };

                var btnPin = new Label
                {
                    Dock = DockStyle.Right,
                    Width = 30,
                    Text = item.Pinned ? "📌" : "📍",
                    Font = Theme.FontEmojiLarge,
                    TextAlign = ContentAlignment.MiddleCenter,
                    Cursor = Cursors.Hand,
                    BackColor = Color.Transparent,
                };
                var btnDelete = new Label
                {
                    Dock = DockStyle.Right,
                    Width = 30,
                    Text = "🗑",
                    Font = Theme.FontEmojiLarge,
                    TextAlign = ContentAlignment.MiddleCenter,
                    Cursor = Cursors.Hand,
                    BackColor = Color.Transparent,
                };
                var lblTime = new Label
                {
                    Dock = DockStyle.Right,
                    Width = 110,
                    Text = item.CapturedAt.ToString("HH:mm dd/MM"),
                    Font = Theme.FontSmall,
                    ForeColor = Theme.MutedText,
                    TextAlign = ContentAlignment.MiddleRight,
                    BackColor = Color.Transparent,
                };
                var lblContent = new Label
                {
                    Dock = DockStyle.Fill,
                    Text = Preview(item.Text),
                    Font = Theme.FontBase,
                    ForeColor = Theme.TitleText,
                    AutoSize = false,
                    AutoEllipsis = true,
                    TextAlign = ContentAlignment.MiddleLeft,
                    BackColor = Color.Transparent,
                };

                card.Controls.Add(lblContent);
                card.Controls.Add(lblTime);
                card.Controls.Add(btnDelete);
                card.Controls.Add(btnPin);

                void CopyBack()
                {
                    try
                    {
                        suppressNextCapture = true;
                        Clipboard.SetText(item.Text);
                        lastSeenText = item.Text;
                        AppDataService.WriteLog("ClipboardHistory", "CopyAgain", Preview(item.Text));
                    }
                    catch { /* clipboard có thể đang bị app khác khóa tạm thời */ }
                }
                card.Click += (_, _) => CopyBack();
                lblContent.Click += (_, _) => CopyBack();

                btnPin.Click += (_, _) =>
                {
                    item.Pinned = !item.Pinned;
                    ClipboardHistoryService.Save(items);
                    RenderList();
                };
                btnDelete.Click += (_, _) =>
                {
                    items.Remove(item);
                    ClipboardHistoryService.Save(items);
                    RenderList();
                };

                cards[i] = card;
            }

            UiHelpers.StackTop(cardsPanel, cards);

            lblStatus.Text = items.Count == 0
                ? Strings.T("Chưa có mục nào trong lịch sử — copy văn bản bất kỳ để bắt đầu.", "No history yet — copy any text to get started.")
                : Strings.T($"Đang có {items.Count} mục. Bấm vào nội dung để copy lại, 📍 để ghim, 🗑 để xóa.", $"{items.Count} items. Click content to copy again, 📍 to pin, 🗑 to delete.");
        }

        RenderList();

        btnClear.Click += (_, _) =>
        {
            var confirm = MessageBox.Show(
                Strings.T("Xóa toàn bộ mục chưa ghim trong lịch sử clipboard?", "Clear all unpinned clipboard history items?"),
                "Clipboard History", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;

            items = items.Where(i => i.Pinned).ToList();
            ClipboardHistoryService.Save(items);
            RenderList();
        };

        var monitorTimer = new System.Windows.Forms.Timer { Interval = 900 };
        monitorTimer.Tick += (_, _) =>
        {
            if (root.IsDisposed) return;
            if (suppressNextCapture) { suppressNextCapture = false; return; }
            if (!toggleMonitor.Checked) return;

            string? text;
            try { text = Clipboard.ContainsText() ? Clipboard.GetText() : null; }
            catch { return; } // clipboard đang bị app khác khóa tạm thời - bỏ qua lần quét này

            if (string.IsNullOrEmpty(text) || text == lastSeenText) return;
            lastSeenText = text;

            items = ClipboardHistoryService.AddIfNew(items, text!);
            ClipboardHistoryService.Save(items);
            RenderList();
        };
        monitorTimer.Start();

        toggleMonitor.CheckedChanged += (_, _) =>
        {
            var settings = AppDataService.LoadSettings();
            settings.ClipboardHistoryEnabled = toggleMonitor.Checked;
            AppDataService.SaveSettings(settings);
        };

        root.Disposed += (_, _) =>
        {
            monitorTimer.Stop();
            monitorTimer.Dispose();
        };

        root.Controls.Add(cardsPanel);
        root.Controls.Add(lblStatus);
        root.Controls.Add(toolbar);
        root.Controls.Add(toggleRow);
        return root;
    }
}
