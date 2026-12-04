using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace frm_cleanup.Core;

public sealed class ClipItem
{
    public string Text { get; set; } = "";
    public DateTime CapturedAt { get; set; } = DateTime.Now;
    public bool Pinned { get; set; }
}

/// <summary>Lịch sử clipboard dạng gọn nhẹ (lấy ý tưởng từ SmartClipVault của cùng tác giả, nhưng viết lại
/// bằng WinForms + lưu JSON đơn giản thay vì SQLite - đủ cho nhu cầu xem lại/dán lại văn bản đã copy, không
/// cần OCR/QR/global hotkey). Theo dõi bằng polling Timer ở tab UI thay vì hook WM_CLIPBOARDUPDATE để tránh
/// phải tạo NativeWindow riêng - đơn giản, đủ nhanh (khoảng 1s) cho việc xem lại lịch sử.</summary>
public static class ClipboardHistoryService
{
    private const int MaxItems = 200;
    private const int MaxTextLength = 10_000;
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    private static readonly object IoLock = new();

    private static string FilePath => Path.Combine(AppDataService.AppDir, "clipboard_history.json");

    public static List<ClipItem> Load()
    {
        lock (IoLock)
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var json = File.ReadAllText(FilePath);
                    return JsonSerializer.Deserialize<List<ClipItem>>(json) ?? new List<ClipItem>();
                }
            }
            catch { }
            return new List<ClipItem>();
        }
    }

    public static void Save(List<ClipItem> items)
    {
        lock (IoLock)
        {
            try
            {
                Directory.CreateDirectory(AppDataService.AppDir);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(items, JsonOpts));
            }
            catch { }
        }
    }

    /// <summary>Thêm 1 mục mới vào đầu danh sách (bỏ qua nếu trùng với mục gần nhất), rồi cắt bớt các mục
    /// cũ chưa ghim khi vượt quá MaxItems. Trả về danh sách đã cập nhật (chưa tự Save, gọi Save riêng).</summary>
    public static List<ClipItem> AddIfNew(List<ClipItem> items, string text)
    {
        if (string.IsNullOrEmpty(text)) return items;
        if (items.Count > 0 && items[0].Text == text) return items;
        if (text.Length > MaxTextLength) text = text[..MaxTextLength];

        items.Insert(0, new ClipItem { Text = text, CapturedAt = DateTime.Now, Pinned = false });

        var pinned = items.Where(i => i.Pinned).ToList();
        var unpinned = items.Where(i => !i.Pinned).Take(MaxItems).ToList();
        return pinned.Concat(unpinned).OrderByDescending(i => i.CapturedAt).ToList();
    }
}
