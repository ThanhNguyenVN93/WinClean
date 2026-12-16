using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Linq;

namespace frm_cleanup.UI;

public sealed class FileViewerForm : Form
{
    private readonly string _filePath;
    private readonly byte[] _rawBytes;
    private readonly TextBox _txtContent;
    private readonly DataGridView _dgvCsv;
    private readonly PictureBox _picImage;
    private readonly Panel _viewHost;
    private readonly ComboBox _cboMode;
    private readonly ComboBox _cboEncoding;
    private readonly CheckBox _chkWrap;
    private readonly CheckBox _chkPretty;
    private readonly Panel _searchBar;
    private readonly TextBox _txtSearch;
    private readonly Label _lblSha256;
    private int _lastSearchIdx = 0;

    private static readonly HashSet<string> ImageExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".ico"
    };

    private static readonly HashSet<string> CsvExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".csv", ".tsv"
    };

    public FileViewerForm(string filePath, string? displayName = null)
    {
        _filePath = filePath;
        _rawBytes = File.Exists(filePath) ? File.ReadAllBytes(filePath) : Array.Empty<byte>();
        string name = displayName ?? Path.GetFileName(filePath);
        string ext = Path.GetExtension(name);

        Text = $"👁 {name} — {Strings.T("Trình xem nhanh (F3)", "Quick Viewer (F3)")}";
        Size = new Size(920, 640);
        MinimumSize = new Size(680, 440);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.MainBg;
        ForeColor = Theme.TitleText;
        KeyPreview = true;

        var topBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            Padding = new Padding(8, 6, 8, 6),
            BackColor = Theme.TopbarBg
        };

        _cboMode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
        _cboMode.Items.AddRange(new object[] { "Text / Code", "Bảng CSV", "Ảnh", "Hex" });

        _cboEncoding = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
        _cboEncoding.Items.AddRange(new object[] { "UTF-8", "UTF-16 LE", "ANSI" });
        _cboEncoding.SelectedIndex = 0;
        _cboEncoding.SelectedIndexChanged += (_, _) => RenderCurrentMode();

        _chkWrap = new CheckBox
        {
            Text = Strings.T("Xuống dòng", "Word wrap"),
            AutoSize = true,
            Checked = true,
            ForeColor = Theme.TitleText,
            Margin = new Padding(8, 5, 4, 0)
        };
        _chkWrap.CheckedChanged += (_, _) => { if (_txtContent != null) _txtContent.WordWrap = _chkWrap.Checked; };

        _chkPretty = new CheckBox
        {
            Text = "Pretty JSON/XML",
            AutoSize = true,
            Checked = true,
            ForeColor = Theme.TitleText,
            Margin = new Padding(6, 5, 8, 0)
        };
        _chkPretty.CheckedChanged += (_, _) => RenderCurrentMode();

        var btnFind = MakeToolbarBtn(Strings.T("🔍 Tìm (Ctrl+F)", "🔍 Find (Ctrl+F)"));
        btnFind.Click += (_, _) => ToggleSearch(true);

        var btnOpenDefault = MakeToolbarBtn(Strings.T("Mở bằng App mặc định", "Open with Default App"));
        btnOpenDefault.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(_filePath) { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "WinClean", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        };

        var btnSaveAs = MakeToolbarBtn(Strings.T("💾 Lưu ra ngoài...", "💾 Save As..."));
        btnSaveAs.Click += (_, _) =>
        {
            using var dlg = new SaveFileDialog { FileName = Path.GetFileName(name) };
            if (dlg.ShowDialog() == DialogResult.OK)
            {
                File.WriteAllBytes(dlg.FileName, _rawBytes);
                MessageBox.Show(Strings.T("Đã lưu thành công.", "Saved successfully."), "WinClean", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        };

        topBar.Controls.AddRange(new Control[] { _cboMode, _cboEncoding, _chkWrap, _chkPretty, btnFind, btnOpenDefault, btnSaveAs });

        _searchBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 36,
            Visible = false,
            BackColor = Theme.CardBg,
            Padding = new Padding(8, 5, 8, 5)
        };
        _txtSearch = new TextBox
        {
            Width = 260,
            Location = new Point(8, 6),
            BackColor = Theme.MainBg,
            ForeColor = Theme.TitleText,
            PlaceholderText = Strings.T("Nhập từ khóa tìm kiếm...", "Search text...")
        };
        _txtSearch.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; FindNext(); }
            else if (e.KeyCode == Keys.Escape) { ToggleSearch(false); }
        };
        var btnNext = new Button
        {
            Text = Strings.T("Tìm tiếp", "Find Next"),
            Location = new Point(276, 5),
            Size = new Size(84, 25),
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Primary,
            ForeColor = Color.White,
            UseMnemonic = false
        };
        btnNext.FlatAppearance.BorderSize = 0;
        btnNext.Click += (_, _) => FindNext();
        var btnCloseSearch = new Button
        {
            Text = "✕",
            Location = new Point(366, 5),
            Size = new Size(28, 25),
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.BtnBg,
            ForeColor = Theme.BtnText,
            UseMnemonic = false
        };
        btnCloseSearch.Click += (_, _) => ToggleSearch(false);
        _searchBar.Controls.AddRange(new Control[] { _txtSearch, btnNext, btnCloseSearch });

        var bottomBar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 28,
            BackColor = Theme.TopbarBg,
            Padding = new Padding(10, 5, 10, 4)
        };
        _lblSha256 = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = Theme.DescText,
            Font = new Font("Consolas", 8.5f),
            Text = $"Size: {_rawBytes.Length:N0} bytes | SHA256: ...",
            UseMnemonic = false
        };
        bottomBar.Controls.Add(_lblSha256);

        _viewHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.CardBg };

        _txtContent = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            WordWrap = true,
            ScrollBars = ScrollBars.Both,
            BackColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            Font = new Font("Consolas", 10f),
            BorderStyle = BorderStyle.None
        };

        _dgvCsv = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells,
            BackgroundColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            GridColor = Theme.CardBorder,
            BorderStyle = BorderStyle.None,
            RowHeadersVisible = false
        };
        ShellIconHelper.EnableDoubleBuffering(_dgvCsv);

        _picImage = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Theme.CardBg
        };

        _viewHost.Controls.Add(_txtContent);
        _viewHost.Controls.Add(_dgvCsv);
        _viewHost.Controls.Add(_picImage);

        Controls.Add(_viewHost);
        Controls.Add(_searchBar);
        Controls.Add(topBar);
        Controls.Add(bottomBar);

        if (ImageExts.Contains(ext)) _cboMode.SelectedIndex = 2;
        else if (CsvExts.Contains(ext)) _cboMode.SelectedIndex = 1;
        else if (LooksBinary(_rawBytes)) _cboMode.SelectedIndex = 3;
        else _cboMode.SelectedIndex = 0;

        _cboMode.SelectedIndexChanged += (_, _) => RenderCurrentMode();
        RenderCurrentMode();
        _ = ComputeSha256Async();

        KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.F)
            {
                e.SuppressKeyPress = true;
                ToggleSearch(true);
            }
            else if (e.KeyCode == Keys.Escape)
            {
                if (_searchBar.Visible) ToggleSearch(false);
                else Close();
            }
        };
    }

    private async Task ComputeSha256Async()
    {
        string hash = await Task.Run(() =>
        {
            using var sha = SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(_rawBytes)).ToLowerInvariant();
        });
        if (!IsDisposed)
            _lblSha256.Text = $"Size: {_rawBytes.Length:N0} bytes | SHA256: {hash}";
    }

    private void ToggleSearch(bool show)
    {
        _searchBar.Visible = show;
        if (show)
        {
            _txtSearch.Focus();
            _txtSearch.SelectAll();
        }
    }

    private void FindNext()
    {
        string q = _txtSearch.Text;
        if (string.IsNullOrEmpty(q) || !_txtContent.Visible) return;
        string text = _txtContent.Text;
        int idx = text.IndexOf(q, Math.Min(_lastSearchIdx, text.Length), StringComparison.OrdinalIgnoreCase);
        if (idx < 0 && _lastSearchIdx > 0)
            idx = text.IndexOf(q, 0, StringComparison.OrdinalIgnoreCase);

        if (idx >= 0)
        {
            _txtContent.Select(idx, q.Length);
            _txtContent.ScrollToCaret();
            _txtContent.Focus();
            _lastSearchIdx = idx + q.Length;
        }
        else
        {
            MessageBox.Show(Strings.T("Không tìm thấy.", "Not found."), "WinClean", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private void RenderCurrentMode()
    {
        _txtContent.Visible = false;
        _dgvCsv.Visible = false;
        _picImage.Visible = false;

        int mode = _cboMode.SelectedIndex;
        if (mode == 2) // Image
        {
            try
            {
                using var ms = new MemoryStream(_rawBytes);
                _picImage.Image?.Dispose();
                _picImage.Image = Image.FromStream(ms);
                _picImage.Visible = true;
                return;
            }
            catch
            {
                mode = 3; // fallback hex
            }
        }

        if (mode == 1) // CSV
        {
            RenderCsv();
            _dgvCsv.Visible = true;
            return;
        }

        if (mode == 3) // Hex
        {
            _txtContent.Text = FormatHexDump(_rawBytes, maxBytes: 256 * 1024);
            _txtContent.Visible = true;
            return;
        }

        // Text / Code
        Encoding enc = _cboEncoding.SelectedIndex switch
        {
            1 => Encoding.Unicode,
            2 => Encoding.Default,
            _ => Encoding.UTF8
        };
        string text = enc.GetString(_rawBytes);
        string ext = Path.GetExtension(_filePath);
        if (_chkPretty.Checked)
        {
            if (ext.Equals(".json", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using var doc = JsonDocument.Parse(text);
                    text = JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true });
                }
                catch { }
            }
            else if (ext.Equals(".xml", StringComparison.OrdinalIgnoreCase) || ext.Equals(".config", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    text = XDocument.Parse(text).ToString();
                }
                catch { }
            }
        }

        if (text.Length > 1_500_000)
            text = text[..1_500_000] + "\n\n[... Đã cắt bớt vì tệp quá lớn ...]";

        _txtContent.Text = text;
        _txtContent.SelectionStart = 0;
        _txtContent.Visible = true;
    }

    private void RenderCsv()
    {
        _dgvCsv.Columns.Clear();
        _dgvCsv.Rows.Clear();
        char sep = Path.GetExtension(_filePath).Equals(".tsv", StringComparison.OrdinalIgnoreCase) ? '\t' : ',';
        string text = Encoding.UTF8.GetString(_rawBytes);
        var lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries).Take(2000).ToList();
        if (lines.Count == 0) return;

        var headers = ParseCsvLine(lines[0], sep);
        for (int i = 0; i < headers.Count; i++)
            _dgvCsv.Columns.Add($"c{i}", headers[i]);

        foreach (var line in lines.Skip(1))
        {
            var cells = ParseCsvLine(line, sep);
            while (cells.Count < headers.Count) cells.Add("");
            _dgvCsv.Rows.Add(cells.Take(headers.Count).Cast<object>().ToArray());
        }
    }

    private static List<string> ParseCsvLine(string line, char sep)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        bool inQuotes = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else inQuotes = !inQuotes;
            }
            else if (c == sep && !inQuotes)
            {
                result.Add(sb.ToString());
                sb.Clear();
            }
            else sb.Append(c);
        }
        result.Add(sb.ToString());
        return result;
    }

    private static bool LooksBinary(byte[] bytes)
    {
        int check = Math.Min(bytes.Length, 4096);
        int nulls = 0;
        for (int i = 0; i < check; i++)
        {
            if (bytes[i] == 0) nulls++;
        }
        return nulls > 4;
    }

    private static string FormatHexDump(byte[] bytes, int maxBytes)
    {
        int len = Math.Min(bytes.Length, maxBytes);
        var sb = new StringBuilder(len * 4);
        for (int i = 0; i < len; i += 16)
        {
            sb.Append($"{i:X8}  ");
            for (int j = 0; j < 16; j++)
            {
                if (i + j < len) sb.Append($"{bytes[i + j]:X2} ");
                else sb.Append("   ");
                if (j == 7) sb.Append(' ');
            }
            sb.Append(" |");
            for (int j = 0; j < 16 && i + j < len; j++)
            {
                byte b = bytes[i + j];
                sb.Append(b >= 32 && b < 127 ? (char)b : '.');
            }
            sb.AppendLine("|");
        }
        if (bytes.Length > maxBytes)
            sb.AppendLine($"\n[... Hiển thị {maxBytes:N0} / {bytes.Length:N0} bytes ...]");
        return sb.ToString();
    }

    private static Button MakeToolbarBtn(string text) => new()
    {
        Text = text,
        AutoSize = true,
        FlatStyle = FlatStyle.Flat,
        BackColor = Theme.BtnBg,
        ForeColor = Theme.BtnText,
        UseMnemonic = false,
        Margin = new Padding(4, 2, 4, 2)
    };
}
