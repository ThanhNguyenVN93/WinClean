using frm_cleanup.Core;
using frm_cleanup.UI;
using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace frm_cleanup.Tabs;

public sealed class TabArchive : Panel
{
    public static Action<string, bool>? RequestAction { get; set; }

    private readonly TextBox _txtSource;
    private readonly TextBox _txtOutput;
    private readonly ComboBox _cboFormat;
    private readonly ComboBox _cboLevel;
    private readonly TextBox _txtPassword;
    private readonly CheckBox _chkExtractMode;
    private readonly CheckBox _chkOverwrite;
    private readonly Button _btnRun;
    private readonly Button _btnTest;
    private readonly Button _btnList;
    private readonly Button _btnCancel;
    private readonly TextBox _txtLog;
    private readonly Label _lblStatus;
    private CancellationTokenSource? _cts;

    public TabArchive()
    {
        Dock = DockStyle.Fill;
        BackColor = Theme.MainBg;
        Padding = new Padding(16);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            BackColor = Theme.MainBg
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var lblTitle = new Label
        {
            Text = Strings.T("🗜️ Nén & Giải nén (7-Zip)", "🗜️ Compress & Extract (7-Zip)"),
            Font = new Font("Segoe UI", 13f, FontStyle.Bold),
            ForeColor = Theme.TitleText,
            UseMnemonic = false,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 10)
        };
        root.Controls.Add(lblTitle, 0, 0);

        var form = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 4,
            AutoSize = true,
            BackColor = Theme.CardBg,
            Padding = new Padding(12)
        };
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _chkExtractMode = new CheckBox
        {
            Text = Strings.T("Chế độ Giải nén (Extract)", "Extract Mode"),
            ForeColor = Theme.TitleText,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 8)
        };
        _chkExtractMode.CheckedChanged += (_, _) => UpdateModeUI();
        form.Controls.Add(_chkExtractMode, 1, 0);

        _chkOverwrite = new CheckBox
        {
            Text = Strings.T("Ghi đè file trùng", "Overwrite existing"),
            ForeColor = Theme.DescText,
            Checked = true,
            AutoSize = true,
            Visible = false,
            Margin = new Padding(8, 0, 0, 8)
        };
        form.Controls.Add(_chkOverwrite, 2, 0);

        form.Controls.Add(MakeLabel(Strings.T("Nguồn (File/Thư mục):", "Source (File/Folder):")), 0, 1);
        _txtSource = MakeTextBox();
        _txtSource.TextChanged += (_, _) => ResetFeedback();
        form.Controls.Add(_txtSource, 1, 1);

        var btnBrowseFile = MakeButton(Strings.T("Chọn File", "File"));
        btnBrowseFile.Click += (_, _) => BrowseSourceFile();
        form.Controls.Add(btnBrowseFile, 2, 1);

        var btnBrowseFolder = MakeButton(Strings.T("Chọn Thư mục", "Folder"));
        btnBrowseFolder.Click += (_, _) => BrowseSourceFolder();
        form.Controls.Add(btnBrowseFolder, 3, 1);

        form.Controls.Add(MakeLabel(Strings.T("Đích lưu:", "Destination:")), 0, 2);
        _txtOutput = MakeTextBox();
        form.Controls.Add(_txtOutput, 1, 2);

        var btnBrowseOut = MakeButton(Strings.T("Chọn đích...", "Browse..."));
        btnBrowseOut.Click += (_, _) => BrowseOutput();
        form.Controls.Add(btnBrowseOut, 2, 2);

        form.Controls.Add(MakeLabel(Strings.T("Định dạng / Mức nén:", "Format / Level:")), 0, 3);
        var fmtPanel = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0) };
        _cboFormat = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
        _cboFormat.Items.AddRange(new object[] { "7z", "zip", "tar" });
        _cboFormat.SelectedIndex = 0;
        _cboFormat.SelectedIndexChanged += (_, _) => SyncOutputExtension();

        _cboLevel = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
        _cboLevel.Items.AddRange(new object[]
        {
            "0 - Store",
            "1 - Fastest",
            "3 - Fast",
            "5 - Normal",
            "7 - Maximum",
            "9 - Ultra"
        });
        _cboLevel.SelectedIndex = 3;

        fmtPanel.Controls.Add(_cboFormat);
        fmtPanel.Controls.Add(_cboLevel);
        form.Controls.Add(fmtPanel, 1, 3);

        form.Controls.Add(MakeLabel(Strings.T("Mật khẩu (tùy chọn):", "Password (optional):")), 0, 4);
        _txtPassword = MakeTextBox();
        _txtPassword.UseSystemPasswordChar = true;
        form.Controls.Add(_txtPassword, 1, 4);

        root.Controls.Add(form, 0, 1);

        var actionPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(0, 10, 0, 10)
        };
        _btnRun = new Button
        {
            Text = Strings.T("▶ Bắt đầu nén", "▶ Start Compress"),
            BackColor = Theme.Primary,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            AutoSize = true,
            Padding = new Padding(12, 6, 12, 6)
        };
        _btnRun.FlatAppearance.BorderSize = 0;
        _btnRun.Click += async (_, _) => await RunAsync();

        _btnTest = MakeButton(Strings.T("🔍 Kiểm tra (Test)", "🔍 Test Archive"));
        _btnTest.Padding = new Padding(10, 6, 10, 6);
        _btnTest.Click += async (_, _) => await TestOrListAsync(isTest: true);

        _btnList = MakeButton(Strings.T("📋 Xem nội dung", "📋 List Contents"));
        _btnList.Padding = new Padding(10, 6, 10, 6);
        _btnList.Click += async (_, _) => await TestOrListAsync(isTest: false);

        _btnCancel = MakeButton(Strings.T("Hủy", "Cancel"));
        _btnCancel.Enabled = false;
        _btnCancel.Click += (_, _) => _cts?.Cancel();

        _lblStatus = new Label
        {
            AutoSize = true,
            Margin = new Padding(12, 8, 0, 0)
        };
        ResetStatusLabel();

        actionPanel.Controls.Add(_btnRun);
        actionPanel.Controls.Add(_btnTest);
        actionPanel.Controls.Add(_btnList);
        actionPanel.Controls.Add(_btnCancel);
        actionPanel.Controls.Add(_lblStatus);
        root.Controls.Add(actionPanel, 0, 2);

        _txtLog = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            Font = new Font("Consolas", 9.5f),
            BorderStyle = BorderStyle.FixedSingle
        };
        root.Controls.Add(_txtLog, 0, 3);

        Controls.Add(root);

        RequestAction = (path, isExtract) =>
        {
            if (InvokeRequired)
            {
                BeginInvoke(() => ApplyExternalRequest(path, isExtract));
            }
            else
            {
                ApplyExternalRequest(path, isExtract);
            }
        };
    }

    private void ApplyExternalRequest(string path, bool isExtract)
    {
        _chkExtractMode.Checked = isExtract;
        _txtSource.Text = path;
        _txtPassword.Clear();
        ResetFeedback();
        if (isExtract)
        {
            string dir = Path.GetDirectoryName(path) ?? "";
            string name = Path.GetFileNameWithoutExtension(path);
            _txtOutput.Text = Path.Combine(dir, name);
        }
        else
        {
            string ext = _cboFormat.SelectedItem?.ToString() ?? "7z";
            _txtOutput.Text = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + "." + ext;
        }
    }

    private void ResetStatusLabel()
    {
        bool has7Zip = ArchiveService.Is7ZipAvailable();
        _lblStatus.Text = has7Zip
            ? Strings.T($"Nhân 7-Zip: {ArchiveService.Get7ZipPath()}", $"7-Zip engine: {ArchiveService.Get7ZipPath()}")
            : Strings.T("⚠ Không tìm thấy 7z.exe / 7za.exe!", "⚠ 7z.exe / 7za.exe not found!");
        _lblStatus.ForeColor = has7Zip ? Theme.DescText : Color.OrangeRed;
    }

    private void ResetFeedback()
    {
        if (_cts != null) return;
        _txtLog.Clear();
        ResetStatusLabel();
    }

    private void UpdateModeUI()
    {
        bool extract = _chkExtractMode.Checked;
        _cboFormat.Enabled = !extract;
        _cboLevel.Enabled = !extract;
        _chkOverwrite.Visible = extract;
        _btnRun.Text = extract
            ? Strings.T("▶ Bắt đầu giải nén", "▶ Start Extract")
            : Strings.T("▶ Bắt đầu nén", "▶ Start Compress");
        ResetFeedback();
    }

    private void SyncOutputExtension()
    {
        if (_chkExtractMode.Checked || string.IsNullOrWhiteSpace(_txtOutput.Text)) return;
        string ext = "." + (_cboFormat.SelectedItem?.ToString() ?? "7z");
        _txtOutput.Text = Path.ChangeExtension(_txtOutput.Text, ext);
    }

    private void BrowseSourceFile()
    {
        using var dlg = new OpenFileDialog();
        if (dlg.ShowDialog() == DialogResult.OK)
            ApplyExternalRequest(dlg.FileName, _chkExtractMode.Checked);
    }

    private void BrowseSourceFolder()
    {
        using var dlg = new FolderBrowserDialog();
        if (dlg.ShowDialog() == DialogResult.OK)
            ApplyExternalRequest(dlg.SelectedPath, false);
    }

    private void BrowseOutput()
    {
        if (_chkExtractMode.Checked)
        {
            using var dlg = new FolderBrowserDialog();
            if (dlg.ShowDialog() == DialogResult.OK)
                _txtOutput.Text = dlg.SelectedPath;
        }
        else
        {
            using var dlg = new SaveFileDialog
            {
                Filter = "7-Zip (*.7z)|*.7z|Zip (*.zip)|*.zip|Tar (*.tar)|*.tar|All files (*.*)|*.*"
            };
            if (dlg.ShowDialog() == DialogResult.OK)
                _txtOutput.Text = dlg.FileName;
        }
    }

    private async System.Threading.Tasks.Task RunAsync()
    {
        string src = _txtSource.Text.Trim().Trim('"');
        string dst = _txtOutput.Text.Trim().Trim('"');
        if (string.IsNullOrEmpty(src) || string.IsNullOrEmpty(dst))
        {
            MessageBox.Show(Strings.T("Vui lòng chọn đầy đủ nguồn và đích.", "Please select source and destination."),
                "WinClean", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string? pwd = string.IsNullOrEmpty(_txtPassword.Text) ? null : _txtPassword.Text;
        bool isExtract = _chkExtractMode.Checked;
        bool overwrite = _chkOverwrite.Checked;
        string fmt = _cboFormat.SelectedItem?.ToString() ?? "7z";
        int level = int.Parse((_cboLevel.SelectedItem?.ToString() ?? "5")[..1]);

        await ExecuteOperationAsync((progress, ct) => isExtract
            ? ArchiveService.ExtractAsync(src, dst, pwd, overwrite, progress, ct)
            : ArchiveService.CompressAsync(new[] { src }, dst, fmt, level, pwd, progress, ct));
    }

    private async System.Threading.Tasks.Task TestOrListAsync(bool isTest)
    {
        string src = _txtSource.Text.Trim().Trim('"');
        if (string.IsNullOrEmpty(src) || !File.Exists(src))
        {
            MessageBox.Show(Strings.T("Vui lòng chọn file nén hợp lệ ở mục Nguồn.", "Please select a valid archive file in Source."),
                "WinClean", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string? pwd = string.IsNullOrEmpty(_txtPassword.Text) ? null : _txtPassword.Text;
        await ExecuteOperationAsync((progress, ct) => isTest
            ? ArchiveService.TestArchiveAsync(src, pwd, progress, ct)
            : ArchiveService.ListArchiveAsync(src, pwd, progress, ct));
    }

    private async System.Threading.Tasks.Task ExecuteOperationAsync(
        Func<IProgress<string>, CancellationToken, System.Threading.Tasks.Task<(bool Success, string Message)>> operation)
    {
        _txtLog.Clear();
        SetBusyState(true);
        _cts = new CancellationTokenSource();

        var progress = new Progress<string>(line => _txtLog.AppendText(line + Environment.NewLine));
        _lblStatus.Text = Strings.T("Đang xử lý ngầm...", "Running in background...");
        _lblStatus.ForeColor = Theme.DescText;

        try
        {
            var result = await operation(progress, _cts.Token);
            _lblStatus.Text = result.Message;
            _lblStatus.ForeColor = result.Success ? Color.LightGreen : Color.OrangeRed;
            _txtLog.AppendText(Environment.NewLine + result.Message + Environment.NewLine);
        }
        finally
        {
            SetBusyState(false);
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void SetBusyState(bool busy)
    {
        _btnRun.Enabled = !busy;
        _btnTest.Enabled = !busy;
        _btnList.Enabled = !busy;
        _btnCancel.Enabled = busy;
    }

    private static Label MakeLabel(string text) => new()
    {
        Text = text,
        ForeColor = Theme.DescText,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(0, 6, 8, 6)
    };

    private static TextBox MakeTextBox() => new()
    {
        Dock = DockStyle.Fill,
        BackColor = Theme.MainBg,
        ForeColor = Theme.TitleText,
        BorderStyle = BorderStyle.FixedSingle,
        Margin = new Padding(0, 4, 6, 4)
    };

    private static Button MakeButton(string text) => new()
    {
        Text = text,
        BackColor = Theme.MainBg,
        ForeColor = Theme.TitleText,
        FlatStyle = FlatStyle.Flat,
        AutoSize = true,
        Margin = new Padding(2, 3, 2, 3)
    };
}
