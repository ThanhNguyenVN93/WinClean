using frm_cleanup.Core;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace frm_cleanup.UI;

public sealed class ArchiveStatsForm : Form
{
    public ArchiveStatsForm(string archiveName, List<ArchiveEntry> entries)
    {
        Text = $"📊 {Strings.T("Thống kê dung lượng", "Archive Statistics")} — {archiveName}";
        Size = new Size(760, 520);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.MainBg;
        ForeColor = Theme.TitleText;

        var files = entries.Where(e => !e.IsDirectory).ToList();
        int folderCount = entries.Count(e => e.IsDirectory);
        long totalSize = files.Sum(f => f.Size);
        long totalPacked = files.Sum(f => f.PackedSize);
        double ratio = totalSize > 0 ? (double)totalPacked / totalSize * 100.0 : 0;

        var lblHeader = new Label
        {
            Dock = DockStyle.Top,
            Height = 36,
            Padding = new Padding(12, 8, 12, 4),
            BackColor = Theme.TopbarBg,
            ForeColor = Theme.TitleText,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            UseMnemonic = false,
            Text = Strings.T(
                $"Tổng: {files.Count:N0} tệp, {folderCount:N0} thư mục | Gốc: {FormatSize(totalSize)} | Nén: {FormatSize(totalPacked)} ({ratio:F1}%)",
                $"Total: {files.Count:N0} files, {folderCount:N0} folders | Size: {FormatSize(totalSize)} | Packed: {FormatSize(totalPacked)} ({ratio:F1}%)")
        };

        var tabs = new TabControl { Dock = DockStyle.Fill };

        // Tab 1: By Extension
        var tpExt = new TabPage(Strings.T("Theo loại tệp", "By File Type"));
        var dgvExt = MakeGrid();
        dgvExt.Columns.Add("Ext", Strings.T("Đuôi tệp", "Extension"));
        dgvExt.Columns.Add("Count", Strings.T("Số lượng", "Count"));
        dgvExt.Columns.Add("Size", Strings.T("Dung lượng gốc", "Uncompressed"));
        dgvExt.Columns.Add("Packed", Strings.T("Dung lượng nén", "Packed"));
        dgvExt.Columns.Add("Share", Strings.T("Tỉ lệ", "Share"));

        var byExt = files
            .GroupBy(f =>
            {
                string e = Path.GetExtension(f.FullPath).ToLowerInvariant();
                return string.IsNullOrEmpty(e) ? "(none)" : e;
            })
            .Select(g => new
            {
                Ext = g.Key,
                Count = g.Count(),
                Size = g.Sum(x => x.Size),
                Packed = g.Sum(x => x.PackedSize)
            })
            .OrderByDescending(x => x.Size);

        foreach (var item in byExt)
        {
            double pct = totalSize > 0 ? (double)item.Size / totalSize * 100.0 : 0;
            dgvExt.Rows.Add(item.Ext, item.Count.ToString("N0"), FormatSize(item.Size), FormatSize(item.Packed), $"{pct:F1}%");
        }
        tpExt.Controls.Add(dgvExt);

        // Tab 2: By Root Folder
        var tpRoot = new TabPage(Strings.T("Theo thư mục gốc", "By Root Folder"));
        var dgvRoot = MakeGrid();
        dgvRoot.Columns.Add("Folder", Strings.T("Thư mục gốc", "Root Folder"));
        dgvRoot.Columns.Add("Count", Strings.T("Số tệp", "Files"));
        dgvRoot.Columns.Add("Size", Strings.T("Dung lượng gốc", "Uncompressed"));
        dgvRoot.Columns.Add("Packed", Strings.T("Dung lượng nén", "Packed"));

        var byRoot = files
            .GroupBy(f =>
            {
                string norm = f.FullPath.Replace('\\', '/').Trim('/');
                int idx = norm.IndexOf('/');
                return idx >= 0 ? norm[..idx] : "(Root)";
            })
            .Select(g => new { Folder = g.Key, Count = g.Count(), Size = g.Sum(x => x.Size), Packed = g.Sum(x => x.PackedSize) })
            .OrderByDescending(x => x.Size);

        foreach (var item in byRoot)
            dgvRoot.Rows.Add(item.Folder, item.Count.ToString("N0"), FormatSize(item.Size), FormatSize(item.Packed));
        tpRoot.Controls.Add(dgvRoot);

        // Tab 3: Top 50 Largest Files
        var tpTop = new TabPage(Strings.T("Top 50 tệp nặng nhất", "Top 50 Largest Files"));
        var dgvTop = MakeGrid();
        dgvTop.Columns.Add("Path", Strings.T("Đường dẫn", "Path"));
        dgvTop.Columns.Add("Size", Strings.T("Dung lượng gốc", "Size"));
        dgvTop.Columns.Add("Packed", Strings.T("Dung lượng nén", "Packed"));
        dgvTop.Columns[0].Width = 380;

        foreach (var f in files.OrderByDescending(x => x.Size).Take(50))
            dgvTop.Rows.Add(f.FullPath, FormatSize(f.Size), FormatSize(f.PackedSize));
        tpTop.Controls.Add(dgvTop);

        tabs.TabPages.AddRange(new[] { tpExt, tpRoot, tpTop });
        Controls.Add(tabs);
        Controls.Add(lblHeader);
    }

    private static DataGridView MakeGrid()
    {
        var dgv = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BackgroundColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            GridColor = Theme.CardBorder,
            BorderStyle = BorderStyle.None,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect
        };
        dgv.DefaultCellStyle.BackColor = Theme.CardBg;
        dgv.DefaultCellStyle.ForeColor = Theme.TitleText;
        dgv.DefaultCellStyle.SelectionBackColor = Color.FromArgb(30, 52, 88);
        dgv.DefaultCellStyle.SelectionForeColor = Color.White;
        ShellIconHelper.EnableDoubleBuffering(dgv);
        return dgv;
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024):F2} MB";
        return $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
    }
}
