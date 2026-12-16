using frm_cleanup.Core;
using frm_cleanup.UI;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace frm_cleanup.Tabs;

public sealed class TabArchive : Panel
{
    public static Action<string, bool>? RequestAction { get; set; }
    public static Action<string>? RequestSmartExtract { get; set; }

    private sealed class ArchiveFrame
    {
        public string ArchivePath { get; init; } = "";
        public string? Password { get; set; }
        public string CurrentSubPath { get; set; } = "";
        public List<ArchiveEntry> Entries { get; set; } = new();
    }

    private sealed class BrowserRowTag
    {
        public bool IsParent { get; init; }
        public bool IsFolder { get; init; }
        public string DisplayName { get; init; } = "";
        public string InternalPath { get; init; } = "";
        public ArchiveEntry? Entry { get; init; }
    }

    private readonly ArchivePrefs _prefs;
    private readonly string _tempRoot;
    private readonly Stack<ArchiveFrame> _nestedStack = new();
    private readonly List<FileSystemWatcher> _watchers = new();
    private ArchiveFrame? _currentFrame;
    private CancellationTokenSource? _cts;

    // Sub-tab navigation
    private readonly Button _btnTabBrowse;
    private readonly Button _btnTabCompress;
    private readonly Button _btnTabTools;
    private readonly Panel _pnlBrowse;
    private readonly Panel _pnlCompress;
    private readonly Panel _pnlTools;

    // Tab 1: Browse & Extract
    private readonly TextBox _txtArchivePath;
    private readonly Button _btnPrevArchive;
    private readonly FlowLayoutPanel _pnlBreadcrumb;
    private readonly TextBox _txtFilter;
    private readonly DataGridView _dgvBrowser;
    private readonly TextBox _txtExtractOut;
    private readonly CheckBox _chkOverwrite;
    private readonly CheckBox _chkOpenAfterExtract;
    private readonly CheckBox _chkDeleteAfterExtract;
    private readonly CheckBox _chkBgExtract;
    private readonly CheckBox _chkShutdownExtract;
    private readonly Button _btnExtractSmart;
    private readonly Button _btnExtractAll;
    private readonly Button _btnTest;
    private readonly Button _btnRescue;
    private readonly Button _btnCancelExtract;
    private readonly TextBox _txtLogExtract;
    private readonly Label _lblStatusExtract;

    private string _sortCol = "Name";
    private bool _sortAsc = true;
    private Point _dragStartPoint;
    private bool _isDraggingOut;

    // Tab 2: Compress
    private readonly ListBox _lstCompressSources;
    private readonly TextBox _txtCompressOut;
    private readonly ComboBox _cboPreset;
    private readonly ComboBox _cboFormat;
    private readonly ComboBox _cboLevel;
    private readonly ComboBox _cboSplitVolume;
    private readonly TextBox _txtCompressPwd;
    private readonly CheckBox _chkEncryptNames;
    private readonly CheckBox _chkSolid;
    private readonly CheckBox _chkSfx;
    private readonly CheckBox _chkExcludeDev;
    private readonly TextBox _txtExtraExcludes;
    private readonly CheckBox _chkBgCompress;
    private readonly CheckBox _chkShutdownCompress;
    private readonly Button _btnStartCompress;
    private readonly Button _btnCancelCompress;
    private readonly TextBox _txtLogCompress;
    private readonly Label _lblStatusCompress;

    // Tab 3: Compare, Split/Merge & Batch
    private readonly TextBox _txtDiffA;
    private readonly TextBox _txtDiffB;
    private readonly DataGridView _dgvDiff;
    private readonly TextBox _txtSplitSrc;
    private readonly NumericUpDown _numSplitMb;
    private readonly TextBox _txtSplitOut;
    private readonly ListBox _lstBatchArchives;
    private readonly TextBox _txtBatchOut;
    private readonly Label _lblStatusTools;

    public TabArchive()
    {
        _prefs = ArchivePrefs.Load();
        _tempRoot = Path.Combine(Path.GetTempPath(), "WinClean7z_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tempRoot);

        Application.ApplicationExit += OnAppExitCleanup;
        Disposed += (_, _) => CleanupTempAndWatchers();

        Dock = DockStyle.Fill;
        BackColor = Theme.MainBg;
        Font = Theme.FontBase;
        Padding = new Padding(10, 6, 10, 6);

        // Sub-tabs bar (Dock=Top)
        var headerPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            Padding = new Padding(0, 0, 0, 5)
        };

        _btnTabBrowse = MakeSubTabBtn(Strings.T("📂 Giải nén & Test", "📂 Browse & Extract"), true);
        _btnTabCompress = MakeSubTabBtn(Strings.T("🗜️ Nén tệp & Thư mục", "🗜️ Compress"), false);
        _btnTabTools = MakeSubTabBtn(Strings.T("⚖️ So sánh & Tách/Ghép", "⚖️ Compare & Split/Batch"), false);

        _btnTabBrowse.Click += (_, _) => SwitchSubTab(0);
        _btnTabCompress.Click += (_, _) => SwitchSubTab(1);
        _btnTabTools.Click += (_, _) => SwitchSubTab(2);

        headerPanel.Controls.AddRange(new Control[] { _btnTabBrowse, _btnTabCompress, _btnTabTools });

        var bodyHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.MainBg };

        // Initialize all 3 panels
        _pnlBrowse = new Panel { Dock = DockStyle.Fill, BackColor = Theme.MainBg };
        _pnlCompress = new Panel { Dock = DockStyle.Fill, BackColor = Theme.MainBg, Visible = false };
        _pnlTools = new Panel { Dock = DockStyle.Fill, BackColor = Theme.MainBg, Visible = false };

        // ==================== TAB 1: BROWSE & EXTRACT ====================
        // Top 1: Archive selector + Prev + Password Store + Stats
        var topBar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 38,
            ColumnCount = 5,
            BackColor = Theme.CardBg,
            Padding = new Padding(6, 4, 6, 4)
        };
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _btnPrevArchive = MakeActionBtn(Strings.T("⬅ Archive trước", "⬅ Prev Archive"));
        _btnPrevArchive.Enabled = false;
        _btnPrevArchive.Click += (_, _) => GoBackNestedArchive();

        _txtArchivePath = MakeTextBox();
        _txtArchivePath.PlaceholderText = Strings.T("Chọn hoặc kéo thả tệp nén (.zip, .7z, .rar, .iso...) vào đây...", "Select or drop an archive...");
        _txtArchivePath.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await OpenArchiveAsync(_txtArchivePath.Text.Trim().Trim('"'));
            }
        };

        var btnOpenArc = MakeActionBtn(Strings.T("Mở Archive...", "Open..."));
        btnOpenArc.Click += async (_, _) => await BrowseAndOpenArchiveAsync();

        var btnPwdMgr = MakeActionBtn("🔑");
        btnPwdMgr.Click += (_, _) => { using var f = new PasswordManagerForm(); f.ShowDialog(this); };

        var btnStats = MakeActionBtn(Strings.T("📊 Thống kê", "📊 Stats"));
        btnStats.Click += (_, _) => ShowStats();

        topBar.Controls.Add(_btnPrevArchive, 0, 0);
        topBar.Controls.Add(_txtArchivePath, 1, 0);
        topBar.Controls.Add(btnOpenArc, 2, 0);
        topBar.Controls.Add(btnPwdMgr, 3, 0);
        topBar.Controls.Add(btnStats, 4, 0);

        // Top 2: Breadcrumb + Filter
        var navBar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 32,
            ColumnCount = 2,
            BackColor = Theme.MainBg,
            Padding = new Padding(0, 3, 0, 3)
        };
        navBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        navBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 220));

        _pnlBreadcrumb = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            WrapContents = false,
            AutoScroll = true,
            BackColor = Theme.CardBg,
            Padding = new Padding(8, 5, 8, 3)
        };
        _txtFilter = MakeTextBox();
        _txtFilter.PlaceholderText = Strings.T("🔍 Lọc nhanh...", "🔍 Quick filter...");
        _txtFilter.TextChanged += (_, _) => RenderCurrentFolder();

        navBar.Controls.Add(_pnlBreadcrumb, 0, 0);
        navBar.Controls.Add(_txtFilter, 1, 0);

        // Top 3: File Operations Toolbar (Dock=Top, AutoSize=true)
        var fileBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            BackColor = Theme.CardBg,
            Padding = new Padding(4, 2, 4, 2)
        };
        var btnTbView = MakeCompactBtn(Strings.T("👁 Xem (F3)", "👁 View (F3)"));
        btnTbView.Click += async (_, _) => await QuickViewSelectedAsync();
        var btnTbEdit = MakeCompactBtn(Strings.T("✎ Sửa (F4)", "✎ Edit (F4)"));
        btnTbEdit.Click += async (_, _) => await EditSelectedAndWatchAsync();
        var btnTbExtSel = MakeCompactBtn(Strings.T("📤 Giải nén chọn", "📤 Extract Sel."));
        btnTbExtSel.Click += async (_, _) => await ExtractSelectedToPromptAsync();
        var btnTbMkdir = MakeCompactBtn(Strings.T("📁 Thư mục (F7)", "📁 New Dir (F7)"));
        btnTbMkdir.Click += async (_, _) => await CreateNewFolderAsync();
        var btnTbRename = MakeCompactBtn(Strings.T("✏ Đổi tên (F2)", "✏ Rename (F2)"));
        btnTbRename.Click += async (_, _) => await RenameSelectedAsync();
        var btnTbDelete = MakeCompactBtn(Strings.T("🗑 Xóa (Del)", "🗑 Delete (Del)"));
        btnTbDelete.Click += async (_, _) => await DeleteSelectedAsync();
        var btnTbScan = MakeCompactBtn(Strings.T("🛡 Quét Virus", "🛡 Defender Scan"));
        btnTbScan.Click += async (_, _) => await ScanSelectedWithDefenderAsync();
        var btnTbProps = MakeCompactBtn(Strings.T("ℹ Thuộc tính", "ℹ Properties"));
        btnTbProps.Click += (_, _) => ShowSelectedProperties();
        fileBar.Controls.AddRange(new Control[] { btnTbView, btnTbEdit, btnTbExtSel, btnTbMkdir, btnTbRename, btnTbDelete, btnTbScan, btnTbProps });

        // Middle: DataGridView Browser (Dock=Fill)
        _dgvBrowser = CreateBrowserGrid();

        // Bottom: Extract controls + Log
        var extractCard = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            ColumnCount = 3,
            RowCount = 3,
            AutoSize = true,
            BackColor = Theme.CardBg,
            Padding = new Padding(8, 8, 8, 6)
        };
        extractCard.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        extractCard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        extractCard.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        extractCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        extractCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        extractCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        extractCard.Controls.Add(MakeLabel(Strings.T("Thư mục giải nén:", "Extract to:")), 0, 0);
        _txtExtractOut = MakeTextBox();
        _txtExtractOut.Text = _prefs.LastOutputDir;
        extractCard.Controls.Add(_txtExtractOut, 1, 0);
        var btnBrowseOut = MakeActionBtn(Strings.T("Chọn đích...", "Browse..."));
        btnBrowseOut.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog();
            if (dlg.ShowDialog() == DialogResult.OK)
            {
                _txtExtractOut.Text = dlg.SelectedPath;
                SavePrefs();
            }
        };
        extractCard.Controls.Add(btnBrowseOut, 2, 0);

        var optsFlow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(0, 2, 0, 2) };
        _chkOverwrite = MakeCheck(Strings.T("Ghi đè", "Overwrite"), _prefs.Overwrite);
        _chkOpenAfterExtract = MakeCheck(Strings.T("Mở thư mục sau giải nén", "Open folder after"), _prefs.OpenAfterExtract);
        _chkDeleteAfterExtract = MakeCheck(Strings.T("Xóa Archive sau giải nén", "Delete archive after"), _prefs.DeleteArchiveAfterExtract);
        _chkBgExtract = MakeCheck(Strings.T("Chạy nền (CPU thấp)", "Background (Low CPU)"), _prefs.RunInBackground);
        _chkShutdownExtract = MakeCheck(Strings.T("Tắt máy sau khi xong", "Shutdown when done"), _prefs.ShutdownAfterDone);

        foreach (var c in new[] { _chkOverwrite, _chkOpenAfterExtract, _chkDeleteAfterExtract, _chkBgExtract, _chkShutdownExtract })
        {
            c.CheckedChanged += (_, _) => SavePrefs();
            optsFlow.Controls.Add(c);
        }
        extractCard.Controls.Add(optsFlow, 0, 1);
        extractCard.SetColumnSpan(optsFlow, 3);

        var actionFlow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(0, 4, 0, 0) };
        _btnExtractSmart = MakePrimaryBtn(Strings.T("⚡ Thông minh", "⚡ Smart Extract"));
        _btnExtractSmart.Click += async (_, _) => await RunExtractAsync(smart: true);

        _btnExtractAll = MakeActionBtn(Strings.T("📤 Giải nén tất cả", "📤 Extract All"));
        _btnExtractAll.Click += async (_, _) => await RunExtractAsync(smart: false);

        _btnTest = MakeActionBtn(Strings.T("🔍 Test", "🔍 Test"));
        _btnTest.Click += async (_, _) => await RunTestArchiveAsync();

        _btnRescue = MakeActionBtn(Strings.T("🚑 Cứu dữ liệu", "🚑 Rescue Data"));
        _btnRescue.Click += async (_, _) => await RunRescueExtractAsync();

        _btnCancelExtract = MakeActionBtn(Strings.T("Hủy", "Cancel"));
        _btnCancelExtract.Enabled = false;
        _btnCancelExtract.Click += (_, _) => _cts?.Cancel();

        _lblStatusExtract = new Label { AutoSize = true, Margin = new Padding(8, 7, 0, 0), UseMnemonic = false, ForeColor = Theme.DescText };
        UpdateEngineStatusLabel();

        actionFlow.Controls.AddRange(new Control[] { _btnExtractSmart, _btnExtractAll, _btnTest, _btnRescue, _btnCancelExtract, _lblStatusExtract });
        extractCard.Controls.Add(actionFlow, 0, 2);
        extractCard.SetColumnSpan(actionFlow, 3);

        _txtLogExtract = MakeLogBox();
        _txtLogExtract.Dock = DockStyle.Bottom;
        _txtLogExtract.Height = 56;

        // Dock order for _pnlBrowse: Fill first, then Bottom (inner to outer), then Top (inner to outer)
        _pnlBrowse.Controls.Add(_dgvBrowser);
        _pnlBrowse.Controls.Add(extractCard);
        _pnlBrowse.Controls.Add(_txtLogExtract);
        _pnlBrowse.Controls.Add(fileBar);
        _pnlBrowse.Controls.Add(navBar);
        _pnlBrowse.Controls.Add(topBar);

        // ==================== TAB 2: COMPRESS ====================
        var compLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        compLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        compLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        compLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        compLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 55));

        // Source list card
        var srcCard = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Theme.CardBg, Padding = new Padding(8) };
        srcCard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        srcCard.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _lstCompressSources = new ListBox
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.MainBg,
            ForeColor = Theme.TitleText,
            AllowDrop = true,
            SelectionMode = SelectionMode.MultiExtended
        };
        _lstCompressSources.DragEnter += (_, e) =>
        {
            if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy;
        };
        _lstCompressSources.DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] files)
                AddCompressSources(files);
        };

        var srcBtns = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        var btnAddFile = MakeActionBtn(Strings.T("+ Thêm File", "+ Add File"));
        btnAddFile.Click += (_, _) =>
        {
            using var dlg = new OpenFileDialog { Multiselect = true };
            if (dlg.ShowDialog() == DialogResult.OK) AddCompressSources(dlg.FileNames);
        };
        var btnAddDir = MakeActionBtn(Strings.T("+ Thêm Thư mục", "+ Add Folder"));
        btnAddDir.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog();
            if (dlg.ShowDialog() == DialogResult.OK) AddCompressSources(new[] { dlg.SelectedPath });
        };
        var btnRemSrc = MakeActionBtn(Strings.T("- Bỏ chọn", "- Remove"));
        btnRemSrc.Click += (_, _) =>
        {
            for (int i = _lstCompressSources.SelectedIndices.Count - 1; i >= 0; i--)
                _lstCompressSources.Items.RemoveAt(_lstCompressSources.SelectedIndices[i]);
        };
        var btnClearSrc = MakeActionBtn(Strings.T("Xóa hết", "Clear"));
        btnClearSrc.Click += (_, _) => _lstCompressSources.Items.Clear();

        srcBtns.Controls.AddRange(new Control[] { btnAddFile, btnAddDir, btnRemSrc, btnClearSrc });
        srcCard.Controls.Add(_lstCompressSources, 0, 0);
        srcCard.Controls.Add(srcBtns, 1, 0);
        compLayout.Controls.Add(srcCard, 0, 0);

        // Compress Options Card
        var compOpts = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 4,
            AutoSize = true,
            BackColor = Theme.CardBg,
            Padding = new Padding(10),
            Margin = new Padding(0, 6, 0, 6)
        };
        compOpts.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 145));
        compOpts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        compOpts.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        compOpts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        compOpts.Controls.Add(MakeLabel(Strings.T("Tệp nén đầu ra:", "Output archive:")), 0, 0);
        _txtCompressOut = MakeTextBox();
        compOpts.Controls.Add(_txtCompressOut, 1, 0);
        compOpts.SetColumnSpan(_txtCompressOut, 2);
        var btnBrowseCompOut = MakeActionBtn(Strings.T("Chọn đích...", "Browse..."));
        btnBrowseCompOut.Click += (_, _) =>
        {
            using var dlg = new SaveFileDialog
            {
                Filter = "7-Zip (*.7z)|*.7z|Zip (*.zip)|*.zip|Tar (*.tar)|*.tar|SFX Executable (*.exe)|*.exe"
            };
            if (dlg.ShowDialog() == DialogResult.OK) _txtCompressOut.Text = dlg.FileName;
        };
        compOpts.Controls.Add(btnBrowseCompOut, 3, 0);

        compOpts.Controls.Add(MakeLabel(Strings.T("Hồ sơ nén nhanh:", "Preset:")), 0, 1);
        _cboPreset = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        _cboPreset.Items.AddRange(new object[]
        {
            Strings.T("Tùy chỉnh (Custom)", "Custom"),
            Strings.T("Siêu nén (7z Ultra + Solid)", "Ultra (7z Ultra + Solid)"),
            Strings.T("Tương thích tối đa (ZIP)", "Max Compatibility (ZIP)"),
            Strings.T("Chia 25MB gửi Mail/Zalo", "Split 25MB (Mail/Zalo)"),
            Strings.T("Backup nhanh (Fastest)", "Fast Backup (Fastest)")
        });
        _cboPreset.SelectedIndex = 0;
        _cboPreset.SelectedIndexChanged += (_, _) => ApplyPreset();
        compOpts.Controls.Add(_cboPreset, 1, 1);

        compOpts.Controls.Add(MakeLabel(Strings.T("Định dạng / Mức:", "Format / Level:")), 2, 1);
        var fmtFlow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0) };
        _cboFormat = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 80 };
        _cboFormat.Items.AddRange(new object[] { "7z", "zip", "tar", "wim" });
        _cboFormat.SelectedItem = _prefs.Format;
        if (_cboFormat.SelectedIndex < 0) _cboFormat.SelectedIndex = 0;
        _cboFormat.SelectedIndexChanged += (_, _) => { SyncCompressOutputExt(); SavePrefs(); };

        _cboLevel = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 125 };
        _cboLevel.Items.AddRange(new object[] { "0 - Store", "1 - Fastest", "3 - Fast", "5 - Normal", "7 - Maximum", "9 - Ultra" });
        _cboLevel.SelectedIndex = Math.Clamp(Array.IndexOf(new[] { 0, 1, 3, 5, 7, 9 }, _prefs.Level), 0, 5);
        _cboLevel.SelectedIndexChanged += (_, _) => SavePrefs();
        fmtFlow.Controls.AddRange(new Control[] { _cboFormat, _cboLevel });
        compOpts.Controls.Add(fmtFlow, 3, 1);

        compOpts.Controls.Add(MakeLabel(Strings.T("Mật khẩu:", "Password:")), 0, 2);
        var pwdFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0) };
        _txtCompressPwd = new TextBox { Width = 170, UseSystemPasswordChar = true, BackColor = Theme.MainBg, ForeColor = Theme.TitleText };
        var btnCompPwdMgr = MakeActionBtn("🔑");
        btnCompPwdMgr.Click += (_, _) => { using var f = new PasswordManagerForm(); f.ShowDialog(this); };
        _chkEncryptNames = MakeCheck(Strings.T("Mã hóa tên tệp (-mhe)", "Encrypt names (-mhe)"), _prefs.EncryptFileNames);
        pwdFlow.Controls.AddRange(new Control[] { _txtCompressPwd, btnCompPwdMgr, _chkEncryptNames });
        compOpts.Controls.Add(pwdFlow, 1, 2);
        compOpts.SetColumnSpan(pwdFlow, 2);

        var sfxFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0) };
        _chkSolid = MakeCheck("Solid", _prefs.SolidMode);
        _chkSfx = MakeCheck(Strings.T("Tự giải nén (.exe SFX)", "Self-extract (.exe SFX)"), _prefs.CreateSfx);
        _chkSfx.CheckedChanged += (_, _) => { SyncCompressOutputExt(); SavePrefs(); };
        sfxFlow.Controls.AddRange(new Control[] { _chkSolid, _chkSfx });
        compOpts.Controls.Add(sfxFlow, 3, 2);

        compOpts.Controls.Add(MakeLabel(Strings.T("Chia nhỏ (Volume):", "Split volume:")), 0, 3);
        _cboSplitVolume = new ComboBox { Width = 120, DropDownStyle = ComboBoxStyle.DropDown };
        _cboSplitVolume.Items.AddRange(new object[] { "", "10m", "25m", "100m", "700m", "4g" });
        _cboSplitVolume.Text = _prefs.SplitVolume;
        compOpts.Controls.Add(_cboSplitVolume, 1, 3);

        compOpts.Controls.Add(MakeLabel(Strings.T("Loại trừ thêm:", "Extra excludes:")), 2, 3);
        _txtExtraExcludes = MakeTextBox();
        _txtExtraExcludes.PlaceholderText = "*.log;*.tmp";
        _txtExtraExcludes.Text = _prefs.ExtraExcludes;
        compOpts.Controls.Add(_txtExtraExcludes, 3, 3);

        var compFlags = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
        _chkExcludeDev = MakeCheck(Strings.T("Loại trừ Dev (node_modules, .git, bin, obj, .vs, __pycache__)", "Exclude Dev (node_modules, .git, bin, obj...)"), _prefs.ExcludeDev);
        _chkBgCompress = MakeCheck(Strings.T("Chạy nền (CPU thấp)", "Background (Low CPU)"), _prefs.RunInBackground);
        _chkShutdownCompress = MakeCheck(Strings.T("Tắt máy sau khi xong", "Shutdown when done"), _prefs.ShutdownAfterDone);
        compFlags.Controls.AddRange(new Control[] { _chkExcludeDev, _chkBgCompress, _chkShutdownCompress });
        compOpts.Controls.Add(compFlags, 0, 4);
        compOpts.SetColumnSpan(compFlags, 4);

        compLayout.Controls.Add(compOpts, 0, 1);

        var compActions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(0, 4, 0, 4) };
        _btnStartCompress = MakePrimaryBtn(Strings.T("▶ Bắt đầu nén", "▶ Start Compress"));
        _btnStartCompress.Click += async (_, _) => await RunCompressAsync();
        _btnCancelCompress = MakeActionBtn(Strings.T("Hủy", "Cancel"));
        _btnCancelCompress.Enabled = false;
        _btnCancelCompress.Click += (_, _) => _cts?.Cancel();
        _lblStatusCompress = new Label { AutoSize = true, Margin = new Padding(10, 6, 0, 0), UseMnemonic = false, ForeColor = Theme.DescText };
        compActions.Controls.AddRange(new Control[] { _btnStartCompress, _btnCancelCompress, _lblStatusCompress });
        compLayout.Controls.Add(compActions, 0, 2);

        _txtLogCompress = MakeLogBox();
        compLayout.Controls.Add(_txtLogCompress, 0, 3);
        _pnlCompress.Controls.Add(compLayout);

        // ==================== TAB 3: COMPARE, SPLIT/MERGE & BATCH ====================
        var toolsLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        toolsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 48));
        toolsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        toolsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 52));
        toolsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // Section A: Compare 2 Archives
        var diffGroup = new GroupBox
        {
            Text = Strings.T("⚖️ So sánh 2 Archive (Diff)", "⚖️ Compare 2 Archives (Diff)"),
            Dock = DockStyle.Fill,
            ForeColor = Theme.TitleText,
            BackColor = Theme.CardBg,
            Padding = new Padding(8)
        };
        var diffLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 2 };
        diffLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        diffLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        diffLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        diffLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        diffLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        diffLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        diffLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        _txtDiffA = MakeTextBox();
        _txtDiffA.PlaceholderText = "Archive A...";
        var btnDiffA = MakeActionBtn("A...");
        btnDiffA.Click += (_, _) => { using var d = new OpenFileDialog(); if (d.ShowDialog() == DialogResult.OK) _txtDiffA.Text = d.FileName; };
        _txtDiffB = MakeTextBox();
        _txtDiffB.PlaceholderText = "Archive B...";
        var btnDiffB = MakeActionBtn("B...");
        btnDiffB.Click += (_, _) => { using var d = new OpenFileDialog(); if (d.ShowDialog() == DialogResult.OK) _txtDiffB.Text = d.FileName; };
        var btnCompare = MakePrimaryBtn(Strings.T("So sánh", "Compare"));
        btnCompare.Click += async (_, _) => await RunCompareAsync();

        diffLayout.Controls.Add(btnDiffA, 0, 0);
        diffLayout.Controls.Add(_txtDiffA, 1, 0);
        diffLayout.Controls.Add(btnDiffB, 2, 0);
        diffLayout.Controls.Add(_txtDiffB, 3, 0);
        diffLayout.Controls.Add(btnCompare, 4, 0);

        _dgvDiff = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            BackgroundColor = Theme.MainBg,
            ForeColor = Theme.TitleText,
            GridColor = Theme.CardBorder,
            BorderStyle = BorderStyle.None,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect
        };
        _dgvDiff.DefaultCellStyle.BackColor = Theme.CardBg;
        _dgvDiff.DefaultCellStyle.ForeColor = Theme.TitleText;
        _dgvDiff.DefaultCellStyle.SelectionBackColor = Color.FromArgb(30, 52, 88);
        _dgvDiff.DefaultCellStyle.SelectionForeColor = Color.White;
        ShellIconHelper.EnableDoubleBuffering(_dgvDiff);
        _dgvDiff.Columns.Add("Status", Strings.T("Trạng thái", "Status"));
        _dgvDiff.Columns.Add("Path", Strings.T("Đường dẫn", "Path"));
        _dgvDiff.Columns.Add("SizeA", "Size A");
        _dgvDiff.Columns.Add("SizeB", "Size B");
        _dgvDiff.Columns[0].Width = 100;
        _dgvDiff.Columns[1].Width = 340;
        diffLayout.Controls.Add(_dgvDiff, 0, 1);
        diffLayout.SetColumnSpan(_dgvDiff, 5);
        diffGroup.Controls.Add(diffLayout);
        toolsLayout.Controls.Add(diffGroup, 0, 0);

        // Section B: Split / Merge Binary (.001)
        var splitGroup = new GroupBox
        {
            Text = Strings.T("✂️ Tách / Ghép tệp lớn (.001, .002...)", "✂️ Split / Merge Large File (.001, .002...)"),
            Dock = DockStyle.Top,
            AutoSize = true,
            ForeColor = Theme.TitleText,
            BackColor = Theme.CardBg,
            Padding = new Padding(8)
        };
        var splitFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
        _txtSplitSrc = new TextBox { Width = 240, BackColor = Theme.MainBg, ForeColor = Theme.TitleText, PlaceholderText = Strings.T("Tệp gốc hoặc tệp .001...", "Source file or .001...") };
        var btnBrowseSplitSrc = MakeActionBtn(Strings.T("Chọn tệp...", "Browse..."));
        btnBrowseSplitSrc.Click += (_, _) =>
        {
            using var d = new OpenFileDialog();
            if (d.ShowDialog() == DialogResult.OK)
            {
                _txtSplitSrc.Text = d.FileName;
                if (_txtSplitOut != null && string.IsNullOrWhiteSpace(_txtSplitOut.Text))
                    _txtSplitOut.Text = Path.GetDirectoryName(d.FileName) ?? "";
            }
        };
        _numSplitMb = new NumericUpDown { Minimum = 1, Maximum = 102400, Value = 25, Width = 70 };
        _txtSplitOut = new TextBox { Width = 180, BackColor = Theme.MainBg, ForeColor = Theme.TitleText, PlaceholderText = Strings.T("Thư mục đích...", "Output folder...") };
        var btnSplit = MakeActionBtn(Strings.T("✂ Tách tệp", "✂ Split"));
        btnSplit.Click += async (_, _) => await RunSplitBinaryAsync();
        var btnMerge = MakeActionBtn(Strings.T("🔗 Ghép từ .001", "🔗 Merge .001"));
        btnMerge.Click += async (_, _) => await RunMergeBinaryAsync();

        splitFlow.Controls.AddRange(new Control[]
        {
            _txtSplitSrc, btnBrowseSplitSrc,
            MakeLabel("MB:"), _numSplitMb,
            _txtSplitOut, btnSplit, btnMerge
        });
        splitGroup.Controls.Add(splitFlow);
        toolsLayout.Controls.Add(splitGroup, 0, 1);

        // Section C: Batch Operations
        var batchGroup = new GroupBox
        {
            Text = Strings.T("📦 Xử lý hàng loạt (Batch Extract / Convert to .7z)", "📦 Batch Extract / Convert to .7z"),
            Dock = DockStyle.Fill,
            ForeColor = Theme.TitleText,
            BackColor = Theme.CardBg,
            Padding = new Padding(8)
        };
        var batchLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
        batchLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        batchLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        batchLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        batchLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _lstBatchArchives = new ListBox { Dock = DockStyle.Fill, BackColor = Theme.MainBg, ForeColor = Theme.TitleText };
        var batchBtns = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true };
        var btnAddBatch = MakeActionBtn(Strings.T("+ Thêm Archive...", "+ Add Archives..."));
        btnAddBatch.Click += (_, _) =>
        {
            using var d = new OpenFileDialog { Multiselect = true };
            if (d.ShowDialog() == DialogResult.OK)
            {
                foreach (var f in d.FileNames)
                    if (!_lstBatchArchives.Items.Contains(f)) _lstBatchArchives.Items.Add(f);
            }
        };
        var btnClearBatch = MakeActionBtn(Strings.T("Xóa DS", "Clear"));
        btnClearBatch.Click += (_, _) => _lstBatchArchives.Items.Clear();
        batchBtns.Controls.AddRange(new Control[] { btnAddBatch, btnClearBatch });

        var batchBottom = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
        _txtBatchOut = new TextBox { Width = 240, BackColor = Theme.MainBg, ForeColor = Theme.TitleText, PlaceholderText = Strings.T("Thư mục đích (trống = cạnh file gốc)", "Output folder (empty = beside source)") };
        var btnBatchExtract = MakePrimaryBtn(Strings.T("📤 Giải nén hàng loạt", "📤 Batch Extract"));
        btnBatchExtract.Click += async (_, _) => await RunBatchAsync(convertTo7z: false);
        var btnBatchConvert = MakeActionBtn(Strings.T("🔄 Đổi hàng loạt sang .7z", "🔄 Batch Convert to .7z"));
        btnBatchConvert.Click += async (_, _) => await RunBatchAsync(convertTo7z: true);
        batchBottom.Controls.AddRange(new Control[] { _txtBatchOut, btnBatchExtract, btnBatchConvert });

        batchLayout.Controls.Add(_lstBatchArchives, 0, 0);
        batchLayout.Controls.Add(batchBtns, 1, 0);
        batchLayout.Controls.Add(batchBottom, 0, 1);
        batchLayout.SetColumnSpan(batchBottom, 2);
        batchGroup.Controls.Add(batchLayout);
        toolsLayout.Controls.Add(batchGroup, 0, 2);

        _lblStatusTools = new Label { AutoSize = true, ForeColor = Theme.DescText, Padding = new Padding(0, 4, 0, 0), UseMnemonic = false };
        toolsLayout.Controls.Add(_lblStatusTools, 0, 3);
        _pnlTools.Controls.Add(toolsLayout);

        bodyHost.Controls.AddRange(new Control[] { _pnlBrowse, _pnlCompress, _pnlTools });
        Controls.Add(bodyHost);
        Controls.Add(headerPanel);

        RequestAction = (path, isExtract) =>
        {
            void Handle()
            {
                if (isExtract)
                {
                    SwitchSubTab(0);
                    _ = OpenArchiveAsync(path);
                }
                else
                {
                    SwitchSubTab(1);
                    _lstCompressSources.Items.Clear();
                    _lstCompressSources.Items.Add(path);
                    string ext = _chkSfx.Checked ? "exe" : (_cboFormat.SelectedItem?.ToString() ?? "7z");
                    _txtCompressOut.Text = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + "." + ext;
                }
            }
            if (InvokeRequired) BeginInvoke(Handle); else Handle();
        };

        RequestSmartExtract = path =>
        {
            void Handle()
            {
                SwitchSubTab(0);
                _ = HandleCliSmartExtractAsync(path);
            }
            if (InvokeRequired) BeginInvoke(Handle); else Handle();
        };
    }

    private async Task HandleCliSmartExtractAsync(string path)
    {
        await OpenArchiveAsync(path);
        if (_currentFrame != null)
        {
            string dir = Path.GetDirectoryName(path) ?? _prefs.LastOutputDir;
            _txtExtractOut.Text = dir;
            await RunExtractAsync(smart: true);
        }
    }

    private DataGridView CreateBrowserGrid()
    {
        var dgv = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowDrop = true,
            BackgroundColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            GridColor = Theme.CardBorder,
            BorderStyle = BorderStyle.FixedSingle,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = true,
            AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None,
            RowTemplate = { Height = 24 }
        };
        ShellIconHelper.EnableDoubleBuffering(dgv);
        dgv.DefaultCellStyle.BackColor = Theme.CardBg;
        dgv.DefaultCellStyle.ForeColor = Theme.TitleText;
        dgv.DefaultCellStyle.SelectionBackColor = Color.FromArgb(30, 52, 88);
        dgv.DefaultCellStyle.SelectionForeColor = Color.White;
        dgv.ColumnHeadersDefaultCellStyle.BackColor = Theme.TopbarBg;
        dgv.ColumnHeadersDefaultCellStyle.ForeColor = Theme.TitleText;
        dgv.EnableHeadersVisualStyles = false;

        var colIcon = new DataGridViewImageColumn { Name = "Icon", HeaderText = "", Width = 28, ImageLayout = DataGridViewImageCellLayout.Normal };
        var colName = new DataGridViewTextBoxColumn { Name = "Name", HeaderText = Strings.T("Tên", "Name"), AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill };
        var colSize = new DataGridViewTextBoxColumn { Name = "Size", HeaderText = Strings.T("Kích thước", "Size"), Width = 100 };
        var colPacked = new DataGridViewTextBoxColumn { Name = "Packed", HeaderText = Strings.T("Đã nén", "Packed"), Width = 100 };
        var colMod = new DataGridViewTextBoxColumn { Name = "Modified", HeaderText = Strings.T("Ngày sửa", "Modified"), Width = 135 };
        var colEnc = new DataGridViewTextBoxColumn { Name = "Encrypted", HeaderText = Strings.T("Mã hóa", "Encrypted"), Width = 70, MinimumWidth = 64 };

        dgv.Columns.AddRange(colIcon, colName, colSize, colPacked, colMod, colEnc);
        foreach (DataGridViewColumn c in dgv.Columns)
            c.SortMode = DataGridViewColumnSortMode.Programmatic;

        dgv.ColumnHeaderMouseClick += (_, e) =>
        {
            string col = dgv.Columns[e.ColumnIndex].Name;
            if (col == "Icon") return;
            if (_sortCol == col) _sortAsc = !_sortAsc;
            else { _sortCol = col; _sortAsc = true; }
            RenderCurrentFolder();
        };

        dgv.CellDoubleClick += async (_, e) =>
        {
            if (e.RowIndex >= 0) await ActivateSelectedRowAsync();
        };

        dgv.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && !e.Alt)
            {
                e.SuppressKeyPress = true;
                await ActivateSelectedRowAsync();
            }
            else if (e.KeyCode == Keys.Enter && e.Alt)
            {
                e.SuppressKeyPress = true;
                ShowSelectedProperties();
            }
            else if (e.KeyCode == Keys.Back)
            {
                e.SuppressKeyPress = true;
                NavigateUpOrPrev();
            }
            else if (e.KeyCode == Keys.F3)
            {
                e.SuppressKeyPress = true;
                await QuickViewSelectedAsync();
            }
            else if (e.KeyCode == Keys.F4)
            {
                e.SuppressKeyPress = true;
                await EditSelectedAndWatchAsync();
            }
            else if (e.KeyCode == Keys.F2)
            {
                e.SuppressKeyPress = true;
                await RenameSelectedAsync();
            }
            else if (e.KeyCode == Keys.F7)
            {
                e.SuppressKeyPress = true;
                await CreateNewFolderAsync();
            }
            else if (e.KeyCode == Keys.Delete)
            {
                e.SuppressKeyPress = true;
                await DeleteSelectedAsync();
            }
        };

        // 2-way Drag & Drop
        dgv.MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                _dragStartPoint = e.Location;
        };
        dgv.MouseMove += async (_, e) =>
        {
            if (e.Button == MouseButtons.Left && !_isDraggingOut && _currentFrame != null && _dgvBrowser.SelectedRows.Count > 0)
            {
                if (Math.Abs(e.X - _dragStartPoint.X) > SystemInformation.DragSize.Width ||
                    Math.Abs(e.Y - _dragStartPoint.Y) > SystemInformation.DragSize.Height)
                {
                    await StartDragOutAsync();
                }
            }
        };
        dgv.DragEnter += (_, e) =>
        {
            if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
                e.Effect = DragDropEffects.Copy;
        };
        dgv.DragDrop += async (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
                await HandleDropOnBrowserAsync(files);
        };

        // Context Menu
        var ctx = new ContextMenuStrip();
        ctx.Items.Add(Strings.T("📂 Mở (Enter)", "📂 Open (Enter)"), null, async (_, _) => await ActivateSelectedRowAsync());
        ctx.Items.Add(Strings.T("👁 Xem nhanh (F3)", "👁 Quick View (F3)"), null, async (_, _) => await QuickViewSelectedAsync());
        ctx.Items.Add(Strings.T("✎ Sửa & Tự cập nhật (F4)", "✎ Edit & Auto-Update (F4)"), null, async (_, _) => await EditSelectedAndWatchAsync());
        ctx.Items.Add(new ToolStripSeparator());
        ctx.Items.Add(Strings.T("📤 Giải nén mục chọn...", "📤 Extract Selected..."), null, async (_, _) => await ExtractSelectedToPromptAsync());
        ctx.Items.Add(Strings.T("🛡 Quét Virus (Windows Defender)", "🛡 Scan Virus (Windows Defender)"), null, async (_, _) => await ScanSelectedWithDefenderAsync());
        ctx.Items.Add(new ToolStripSeparator());
        ctx.Items.Add(Strings.T("📁 Tạo thư mục mới (F7)", "📁 New Folder (F7)"), null, async (_, _) => await CreateNewFolderAsync());
        ctx.Items.Add(Strings.T("✏ Đổi tên (F2)", "✏ Rename (F2)"), null, async (_, _) => await RenameSelectedAsync());
        ctx.Items.Add(Strings.T("🗑 Xóa (Del)", "🗑 Delete (Del)"), null, async (_, _) => await DeleteSelectedAsync());
        ctx.Items.Add(new ToolStripSeparator());
        ctx.Items.Add(Strings.T("ℹ Thuộc tính (Alt+Enter)", "ℹ Properties (Alt+Enter)"), null, (_, _) => ShowSelectedProperties());
        dgv.ContextMenuStrip = ctx;

        return dgv;
    }

    private void SwitchSubTab(int idx)
    {
        _pnlBrowse.Visible = idx == 0;
        _pnlCompress.Visible = idx == 1;
        _pnlTools.Visible = idx == 2;
        StyleSubTab(_btnTabBrowse, idx == 0);
        StyleSubTab(_btnTabCompress, idx == 1);
        StyleSubTab(_btnTabTools, idx == 2);
    }

    private static void StyleSubTab(Button btn, bool active)
    {
        btn.BackColor = active ? Theme.Primary : Theme.BtnBg;
        btn.ForeColor = active ? Color.White : Theme.BtnText;
        btn.FlatAppearance.BorderSize = active ? 0 : 1;
    }

    private async Task BrowseAndOpenArchiveAsync()
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "Archives (*.zip;*.7z;*.rar;*.tar;*.iso;*.gz;*.xz;*.cab;*.wim)|*.zip;*.7z;*.rar;*.tar;*.iso;*.gz;*.xz;*.cab;*.wim;*.001|All files (*.*)|*.*"
        };
        if (dlg.ShowDialog() == DialogResult.OK)
        {
            _nestedStack.Clear();
            await OpenArchiveAsync(dlg.FileName);
        }
    }

    private async Task OpenArchiveAsync(string archivePath, string? explicitPassword = null, bool pushCurrentToStack = false)
    {
        if (string.IsNullOrWhiteSpace(archivePath) || !File.Exists(archivePath))
        {
            _lblStatusExtract.Text = Strings.T("Tệp nén không tồn tại.", "Archive not found.");
            _lblStatusExtract.ForeColor = Color.OrangeRed;
            return;
        }

        if (pushCurrentToStack && _currentFrame != null)
            _nestedStack.Push(_currentFrame);

        _btnPrevArchive.Enabled = _nestedStack.Count > 0;
        _txtArchivePath.Text = archivePath;
        if (string.IsNullOrWhiteSpace(_txtExtractOut.Text))
            _txtExtractOut.Text = Path.GetDirectoryName(archivePath) ?? "";

        _lblStatusExtract.Text = Strings.T("Đang đọc cấu trúc Archive...", "Reading archive...");
        _lblStatusExtract.ForeColor = Theme.DescText;

        string? usedPwd = explicitPassword;
        var res = await ArchiveService.ListEntriesAsync(archivePath, usedPwd);

        // Try saved DPAPI passwords automatically
        if (!res.Success && res.NeedsPassword && string.IsNullOrEmpty(usedPwd))
        {
            foreach (var savedPwd in PasswordStore.LoadPasswords())
            {
                res = await ArchiveService.ListEntriesAsync(archivePath, savedPwd);
                if (res.Success)
                {
                    usedPwd = savedPwd;
                    break;
                }
            }
        }

        // Prompt user if still needed
        while (!res.Success && res.NeedsPassword)
        {
            using var prompt = new PasswordPromptForm(
                Strings.T("Nhập mật khẩu Archive", "Archive Password Required"),
                Strings.T($"Archive \"{Path.GetFileName(archivePath)}\" được mã hóa.\nVui lòng nhập mật khẩu:", $"Enter password for \"{Path.GetFileName(archivePath)}\":"));
            if (prompt.ShowDialog(this) != DialogResult.OK)
            {
                _lblStatusExtract.Text = Strings.T("Đã hủy mở Archive.", "Cancelled.");
                return;
            }
            usedPwd = prompt.Password;
            res = await ArchiveService.ListEntriesAsync(archivePath, usedPwd);
            if (res.Success && prompt.SaveToStore)
                PasswordStore.AddPassword(usedPwd);
        }

        if (!res.Success)
        {
            _lblStatusExtract.Text = res.Message;
            _lblStatusExtract.ForeColor = Color.OrangeRed;
            return;
        }

        _currentFrame = new ArchiveFrame
        {
            ArchivePath = archivePath,
            Password = usedPwd,
            CurrentSubPath = "",
            Entries = res.Entries
        };
        _lblStatusExtract.Text = res.Message;
        _lblStatusExtract.ForeColor = Color.LightGreen;
        RenderCurrentFolder();
    }

    private void GoBackNestedArchive()
    {
        if (_nestedStack.Count == 0) return;
        _currentFrame = _nestedStack.Pop();
        _btnPrevArchive.Enabled = _nestedStack.Count > 0;
        _txtArchivePath.Text = _currentFrame.ArchivePath;
        RenderCurrentFolder();
    }

    private void NavigateUpOrPrev()
    {
        if (_currentFrame == null) return;
        if (!string.IsNullOrEmpty(_currentFrame.CurrentSubPath))
        {
            string p = _currentFrame.CurrentSubPath.TrimEnd('/');
            int slash = p.LastIndexOf('/');
            _currentFrame.CurrentSubPath = slash >= 0 ? p[..slash] : "";
            RenderCurrentFolder();
        }
        else if (_nestedStack.Count > 0)
        {
            GoBackNestedArchive();
        }
    }

    private void RenderCurrentFolder()
    {
        _dgvBrowser.Rows.Clear();
        RenderBreadcrumb();
        if (_currentFrame == null) return;

        string sub = _currentFrame.CurrentSubPath.Trim('/');
        string prefix = string.IsNullOrEmpty(sub) ? "" : sub + "/";
        string filter = _txtFilter.Text.Trim();

        if (!string.IsNullOrEmpty(sub))
        {
            int idx = _dgvBrowser.Rows.Add(ShellIconHelper.GetFolderIcon(), "..", "", "", "", "");
            _dgvBrowser.Rows[idx].Tag = new BrowserRowTag { IsParent = true, IsFolder = true, DisplayName = ".." };
        }

        var folders = new Dictionary<string, ArchiveEntry?>(StringComparer.OrdinalIgnoreCase);
        var files = new List<ArchiveEntry>();

        foreach (var e in _currentFrame.Entries)
        {
            string norm = e.FullPath.Replace('\\', '/').Trim('/');
            if (string.IsNullOrEmpty(norm)) continue;
            if (!string.IsNullOrEmpty(prefix) && !norm.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                continue;

            string rel = norm[prefix.Length..];
            if (string.IsNullOrEmpty(rel)) continue;

            int slash = rel.IndexOf('/');
            if (slash >= 0)
            {
                string folderName = rel[..slash];
                if (!folders.ContainsKey(folderName))
                    folders[folderName] = null;
            }
            else if (e.IsDirectory)
            {
                folders[rel] = e;
            }
            else
            {
                files.Add(e);
            }
        }

        var items = new List<BrowserRowTag>();
        foreach (var kv in folders)
        {
            if (!string.IsNullOrEmpty(filter) && !kv.Key.Contains(filter, StringComparison.OrdinalIgnoreCase))
                continue;
            items.Add(new BrowserRowTag
            {
                IsFolder = true,
                DisplayName = kv.Key,
                InternalPath = prefix + kv.Key,
                Entry = kv.Value
            });
        }
        foreach (var f in files)
        {
            if (!string.IsNullOrEmpty(filter) && !f.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                continue;
            items.Add(new BrowserRowTag
            {
                IsFolder = false,
                DisplayName = f.Name,
                InternalPath = f.FullPath,
                Entry = f
            });
        }

        // Folders always first, then sort by column
        items = items
            .OrderByDescending(i => i.IsFolder)
            .ThenBy(i => _sortCol switch
            {
                "Size" => (object)(i.Entry?.Size ?? 0L),
                "Packed" => i.Entry?.PackedSize ?? 0L,
                "Modified" => i.Entry?.Modified ?? DateTime.MinValue,
                "Encrypted" => i.Entry?.Encrypted ?? false,
                _ => i.DisplayName
            }, _sortAsc ? Comparer<object>.Default : Comparer<object>.Create((a, b) => Comparer<object>.Default.Compare(b, a)))
            .ToList();

        foreach (var item in items)
        {
            var icon = item.IsFolder ? ShellIconHelper.GetFolderIcon() : ShellIconHelper.GetFileIcon(item.DisplayName);
            string sizeStr = item.IsFolder ? "<DIR>" : FormatSize(item.Entry?.Size ?? 0);
            string packedStr = item.IsFolder ? "" : FormatSize(item.Entry?.PackedSize ?? 0);
            string modStr = item.Entry?.Modified?.ToString("yyyy-MM-dd HH:mm") ?? "";
            string encStr = (item.Entry?.Encrypted ?? false) ? "🔒 Có" : "";

            int rowIdx = _dgvBrowser.Rows.Add(icon, item.DisplayName, sizeStr, packedStr, modStr, encStr);
            _dgvBrowser.Rows[rowIdx].Tag = item;
        }
    }

    private void RenderBreadcrumb()
    {
        _pnlBreadcrumb.Controls.Clear();
        if (_currentFrame == null)
        {
            _pnlBreadcrumb.Controls.Add(new Label { Text = Strings.T("Chưa mở Archive", "No archive open"), AutoSize = true, ForeColor = Theme.DescText, UseMnemonic = false });
            return;
        }

        void AddCrumb(string label, string targetPath)
        {
            var lnk = new LinkLabel
            {
                Text = label,
                AutoSize = true,
                LinkColor = Theme.AccentBlue,
                ActiveLinkColor = Theme.Primary,
                LinkBehavior = LinkBehavior.HoverUnderline,
                Margin = new Padding(2, 2, 2, 2),
                UseMnemonic = false
            };
            lnk.Click += (_, _) => { _currentFrame.CurrentSubPath = targetPath; RenderCurrentFolder(); };
            _pnlBreadcrumb.Controls.Add(lnk);
        }

        AddCrumb("📦 " + Path.GetFileName(_currentFrame.ArchivePath), "");
        if (!string.IsNullOrEmpty(_currentFrame.CurrentSubPath))
        {
            string acc = "";
            foreach (var part in _currentFrame.CurrentSubPath.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                _pnlBreadcrumb.Controls.Add(new Label { Text = "›", AutoSize = true, ForeColor = Theme.DescText, Margin = new Padding(1, 2, 1, 2) });
                acc = string.IsNullOrEmpty(acc) ? part : acc + "/" + part;
                string captured = acc;
                AddCrumb(part, captured);
            }
        }
    }

    private async Task<string?> ExtractSingleToTempAsync(ArchiveEntry entry)
    {
        if (_currentFrame == null) return null;
        string sessionDir = Path.Combine(_tempRoot, Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(sessionDir);

        string? pwd = _currentFrame.Password;
        var (ok, msg) = await ArchiveService.ExtractSelectedAsync(
            _currentFrame.ArchivePath, new[] { entry.FullPath }, sessionDir, pwd, true);

        if (!ok && entry.Encrypted)
        {
            foreach (var saved in PasswordStore.LoadPasswords())
            {
                (ok, msg) = await ArchiveService.ExtractSelectedAsync(
                    _currentFrame.ArchivePath, new[] { entry.FullPath }, sessionDir, saved, true);
                if (ok) { _currentFrame.Password = saved; break; }
            }
            if (!ok)
            {
                using var p = new PasswordPromptForm(Strings.T("Nhập mật khẩu", "Password"), Strings.T($"Nhập mật khẩu cho \"{entry.Name}\":", $"Password for \"{entry.Name}\":"));
                if (p.ShowDialog(this) == DialogResult.OK)
                {
                    (ok, msg) = await ArchiveService.ExtractSelectedAsync(
                        _currentFrame.ArchivePath, new[] { entry.FullPath }, sessionDir, p.Password, true);
                    if (ok)
                    {
                        _currentFrame.Password = p.Password;
                        if (p.SaveToStore) PasswordStore.AddPassword(p.Password);
                    }
                }
            }
        }

        if (!ok)
        {
            MessageBox.Show(msg, "WinClean", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return null;
        }

        string candidate = Path.Combine(sessionDir, entry.FullPath.Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(candidate) ? candidate : Directory.EnumerateFiles(sessionDir, "*", SearchOption.AllDirectories).FirstOrDefault();
    }

    private BrowserRowTag? GetPrimarySelectedTag()
    {
        if (_dgvBrowser.SelectedRows.Count == 0) return null;
        return _dgvBrowser.SelectedRows[0].Tag as BrowserRowTag;
    }

    private async Task ActivateSelectedRowAsync()
    {
        var tag = GetPrimarySelectedTag();
        if (tag == null || _currentFrame == null) return;

        if (tag.IsParent)
        {
            NavigateUpOrPrev();
            return;
        }
        if (tag.IsFolder)
        {
            _currentFrame.CurrentSubPath = tag.InternalPath;
            RenderCurrentFolder();
            return;
        }
        if (tag.Entry == null) return;

        string? localFile = await ExtractSingleToTempAsync(tag.Entry);
        if (localFile == null) return;

        if (ArchiveService.IsArchiveExtension(localFile))
        {
            await OpenArchiveAsync(localFile, pushCurrentToStack: true);
            return;
        }

        // Security check for executables/scripts
        if (DefenderScanner.IsDangerousExecutable(localFile))
        {
            _lblStatusExtract.Text = Strings.T("🛡 Đang quét bảo mật Windows Defender...", "🛡 Scanning with Windows Defender...");
            var (avail, clean, msg) = await DefenderScanner.ScanFileAsync(localFile);
            if (!clean)
            {
                MessageBox.Show(msg, Strings.T("Cảnh báo bảo mật!", "Security Warning!"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var confirm = MessageBox.Show(
                Strings.T($"Tệp \"{tag.DisplayName}\" là tệp thực thi/script.\n{(avail ? "Windows Defender: An toàn." : "Không có Defender.")}\n\nBạn có chắc chắn muốn chạy tệp này?",
                          $"\"{tag.DisplayName}\" is an executable/script.\nRun this file?"),
                Strings.T("Cảnh báo thực thi", "Execution Warning"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(localFile) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "WinClean", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task QuickViewSelectedAsync()
    {
        var tag = GetPrimarySelectedTag();
        if (tag?.Entry == null || tag.IsFolder) return;
        string? localFile = await ExtractSingleToTempAsync(tag.Entry);
        if (localFile == null) return;
        using var viewer = new FileViewerForm(localFile, tag.DisplayName);
        viewer.ShowDialog(this);
    }

    private async Task EditSelectedAndWatchAsync()
    {
        var tag = GetPrimarySelectedTag();
        if (tag?.Entry == null || tag.IsFolder || _currentFrame == null) return;
        string? localFile = await ExtractSingleToTempAsync(tag.Entry);
        if (localFile == null) return;

        string archivePath = _currentFrame.ArchivePath;
        string internalPath = tag.Entry.FullPath;
        string? pwd = _currentFrame.Password;

        string? dir = Path.GetDirectoryName(localFile);
        string file = Path.GetFileName(localFile);
        if (!string.IsNullOrEmpty(dir))
        {
            var watcher = new FileSystemWatcher(dir, file) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size };
            DateTime lastPrompt = DateTime.MinValue;
            watcher.Changed += (_, _) =>
            {
                if ((DateTime.UtcNow - lastPrompt).TotalSeconds < 2) return;
                lastPrompt = DateTime.UtcNow;
                BeginInvoke(async () =>
                {
                    await Task.Delay(300);
                    var r = MessageBox.Show(
                        Strings.T($"Tệp \"{file}\" đã thay đổi.\nCập nhật ngược lại vào Archive \"{Path.GetFileName(archivePath)}\"?",
                                  $"\"{file}\" was modified. Update back into archive?"),
                        "WinClean 7-Zip", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    if (r == DialogResult.Yes)
                    {
                        var (ok, msg) = await ArchiveService.UpdateFileInArchiveAsync(archivePath, internalPath, localFile, pwd);
                        _lblStatusExtract.Text = ok ? Strings.T("✓ Đã cập nhật tệp vào Archive.", "✓ Updated file in archive.") : msg;
                        _lblStatusExtract.ForeColor = ok ? Color.LightGreen : Color.OrangeRed;
                        if (ok && _currentFrame?.ArchivePath == archivePath)
                            await OpenArchiveAsync(archivePath, pwd);
                    }
                });
            };
            watcher.EnableRaisingEvents = true;
            _watchers.Add(watcher);
        }

        try
        {
            Process.Start(new ProcessStartInfo(localFile) { UseShellExecute = true });
        }
        catch
        {
            Process.Start("notepad.exe", $"\"{localFile}\"");
        }
    }

    private async Task ScanSelectedWithDefenderAsync()
    {
        var tag = GetPrimarySelectedTag();
        if (tag?.Entry == null || tag.IsFolder) return;
        string? localFile = await ExtractSingleToTempAsync(tag.Entry);
        if (localFile == null) return;

        _lblStatusExtract.Text = Strings.T("🛡 Đang quét Windows Defender...", "🛡 Scanning with Windows Defender...");
        var (avail, clean, msg) = await DefenderScanner.ScanFileAsync(localFile);
        _lblStatusExtract.Text = clean ? Strings.T("🛡 An toàn.", "🛡 Clean.") : Strings.T("⚠ Phát hiện mối đe dọa!", "⚠ Threat detected!");
        MessageBox.Show(msg, "Windows Defender", MessageBoxButtons.OK, clean ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    private async Task ExtractSelectedToPromptAsync()
    {
        if (_currentFrame == null || _dgvBrowser.SelectedRows.Count == 0) return;
        var paths = _dgvBrowser.SelectedRows.Cast<DataGridViewRow>()
            .Select(r => r.Tag as BrowserRowTag)
            .Where(t => t != null && !t.IsParent && !string.IsNullOrEmpty(t.InternalPath))
            .Select(t => t!.InternalPath)
            .ToList();
        if (paths.Count == 0) return;

        using var dlg = new FolderBrowserDialog();
        if (dlg.ShowDialog() != DialogResult.OK) return;

        await RunExtractOperationAsync((p, ct) =>
            ArchiveService.ExtractSelectedAsync(_currentFrame.ArchivePath, paths, dlg.SelectedPath, _currentFrame.Password, _chkOverwrite.Checked, _chkBgExtract.Checked, p, ct),
            dlg.SelectedPath, allowDeleteArchive: false);
    }

    private async Task CreateNewFolderAsync()
    {
        if (_currentFrame == null) return;
        using var dlg = new InputPromptForm(Strings.T("Tạo thư mục mới (F7)", "New Folder (F7)"), Strings.T("Tên thư mục:", "Folder name:"));
        if (dlg.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(dlg.InputText)) return;

        string sub = _currentFrame.CurrentSubPath.Trim('/');
        string full = string.IsNullOrEmpty(sub) ? dlg.InputText.Trim() : $"{sub}/{dlg.InputText.Trim()}";
        var (ok, msg) = await ArchiveService.CreateFolderInArchiveAsync(_currentFrame.ArchivePath, full, _currentFrame.Password);
        _lblStatusExtract.Text = ok ? Strings.T("✓ Đã tạo thư mục.", "✓ Folder created.") : msg;
        if (ok) await OpenArchiveAsync(_currentFrame.ArchivePath, _currentFrame.Password);
    }

    private async Task RenameSelectedAsync()
    {
        var tag = GetPrimarySelectedTag();
        if (tag == null || tag.IsParent || _currentFrame == null) return;

        using var dlg = new InputPromptForm(Strings.T("Đổi tên (F2)", "Rename (F2)"), Strings.T("Tên mới:", "New name:"), tag.DisplayName);
        if (dlg.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(dlg.InputText)) return;

        string oldPath = tag.InternalPath.TrimEnd('/');
        int slash = oldPath.LastIndexOf('/');
        string newPath = slash >= 0 ? oldPath[..(slash + 1)] + dlg.InputText.Trim() : dlg.InputText.Trim();

        var (ok, msg) = await ArchiveService.RenameEntryInArchiveAsync(_currentFrame.ArchivePath, oldPath, newPath, _currentFrame.Password);
        _lblStatusExtract.Text = ok ? Strings.T("✓ Đã đổi tên.", "✓ Renamed.") : msg;
        if (ok) await OpenArchiveAsync(_currentFrame.ArchivePath, _currentFrame.Password);
    }

    private async Task DeleteSelectedAsync()
    {
        if (_currentFrame == null || _dgvBrowser.SelectedRows.Count == 0) return;
        var paths = _dgvBrowser.SelectedRows.Cast<DataGridViewRow>()
            .Select(r => r.Tag as BrowserRowTag)
            .Where(t => t != null && !t.IsParent && !string.IsNullOrEmpty(t.InternalPath))
            .Select(t => t!.InternalPath)
            .ToList();
        if (paths.Count == 0) return;

        if (MessageBox.Show(Strings.T($"Xóa {paths.Count} mục khỏi Archive?", $"Delete {paths.Count} item(s) from archive?"),
            "WinClean 7-Zip", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

        var (ok, msg) = await ArchiveService.DeleteEntriesInArchiveAsync(_currentFrame.ArchivePath, paths, _currentFrame.Password);
        _lblStatusExtract.Text = ok ? Strings.T("✓ Đã xóa mục chọn.", "✓ Deleted.") : msg;
        if (ok) await OpenArchiveAsync(_currentFrame.ArchivePath, _currentFrame.Password);
    }

    private void ShowSelectedProperties()
    {
        var tag = GetPrimarySelectedTag();
        if (tag?.Entry == null) return;
        using var f = new ArchiveEntryPropsForm(tag.Entry);
        f.ShowDialog(this);
    }

    private void ShowStats()
    {
        if (_currentFrame == null)
        {
            MessageBox.Show(Strings.T("Vui lòng mở một Archive trước.", "Please open an archive first."), "WinClean", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        using var f = new ArchiveStatsForm(Path.GetFileName(_currentFrame.ArchivePath), _currentFrame.Entries);
        f.ShowDialog(this);
    }

    private async Task StartDragOutAsync()
    {
        if (_currentFrame == null) return;
        var paths = _dgvBrowser.SelectedRows.Cast<DataGridViewRow>()
            .Select(r => r.Tag as BrowserRowTag)
            .Where(t => t != null && !t.IsParent && !string.IsNullOrEmpty(t.InternalPath))
            .Select(t => t!.InternalPath)
            .ToList();
        if (paths.Count == 0) return;

        _isDraggingOut = true;
        try
        {
            string dragDir = Path.Combine(_tempRoot, "Drag_" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dragDir);
            var (ok, _) = await ArchiveService.ExtractSelectedAsync(_currentFrame.ArchivePath, paths, dragDir, _currentFrame.Password, true);
            if (!ok) return;

            var topItems = Directory.GetFileSystemEntries(dragDir);
            if (topItems.Length > 0)
            {
                var dataObj = new DataObject(DataFormats.FileDrop, topItems);
                _dgvBrowser.DoDragDrop(dataObj, DragDropEffects.Copy);
            }
        }
        finally
        {
            _isDraggingOut = false;
        }
    }

    private async Task HandleDropOnBrowserAsync(string[] dropped)
    {
        if (_currentFrame == null || (dropped.Length == 1 && File.Exists(dropped[0]) && ArchiveService.IsArchiveExtension(dropped[0])))
        {
            if (dropped.Length == 1 && File.Exists(dropped[0]))
            {
                _nestedStack.Clear();
                await OpenArchiveAsync(dropped[0]);
                return;
            }
        }

        if (_currentFrame == null) return;

        var res = MessageBox.Show(
            Strings.T($"Thêm {dropped.Length} mục vào thư mục \"/{_currentFrame.CurrentSubPath}\" trong Archive?",
                      $"Add {dropped.Length} item(s) into \"/{_currentFrame.CurrentSubPath}\" in archive?"),
            "WinClean 7-Zip", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (res != DialogResult.Yes) return;

        var (ok, msg) = await ArchiveService.AddFilesToArchiveAsync(
            _currentFrame.ArchivePath, dropped, _currentFrame.CurrentSubPath, _currentFrame.Password);
        _lblStatusExtract.Text = ok ? Strings.T("✓ Đã thêm vào Archive.", "✓ Added to archive.") : msg;
        if (ok) await OpenArchiveAsync(_currentFrame.ArchivePath, _currentFrame.Password);
    }

    private async Task RunExtractAsync(bool smart)
    {
        string arc = _txtArchivePath.Text.Trim().Trim('"');
        string outDir = _txtExtractOut.Text.Trim().Trim('"');
        if (string.IsNullOrEmpty(arc) || !File.Exists(arc))
        {
            MessageBox.Show(Strings.T("Vui lòng chọn Archive hợp lệ.", "Please select a valid archive."), "WinClean", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (string.IsNullOrEmpty(outDir))
            outDir = Path.GetDirectoryName(arc) ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop);

        string? pwd = _currentFrame?.ArchivePath == arc ? _currentFrame.Password : null;
        string finalOut = outDir;

        await RunExtractOperationAsync(async (prog, ct) =>
        {
            if (smart)
            {
                var r = await ArchiveService.ExtractSmartAsync(arc, outDir, pwd, _chkOverwrite.Checked, _chkBgExtract.Checked, prog, ct);
                finalOut = r.FinalOutputDir;
                if (!r.Success)
                {
                    var rescuePrompt = MessageBox.Show(
                        Strings.T($"Giải nén gặp lỗi ({r.Message}).\nBạn có muốn chạy \"🚑 Cứu dữ liệu\" từng tệp một?",
                                  $"Extraction error ({r.Message}). Run Rescue Extract file-by-file?"),
                        "WinClean 7-Zip", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (rescuePrompt == DialogResult.Yes)
                        return await ArchiveService.RescueExtractAsync(arc, finalOut, pwd, _chkOverwrite.Checked, _chkBgExtract.Checked, prog, ct);
                }
                return (r.Success, r.Message);
            }
            else
            {
                var r = await ArchiveService.ExtractAsync(arc, outDir, pwd, _chkOverwrite.Checked, prog, ct, _chkBgExtract.Checked);
                if (!r.Success)
                {
                    var rescuePrompt = MessageBox.Show(
                        Strings.T($"Giải nén gặp lỗi ({r.Message}).\nBạn có muốn chạy \"🚑 Cứu dữ liệu\" từng tệp một?",
                                  $"Extraction error ({r.Message}). Run Rescue Extract file-by-file?"),
                        "WinClean 7-Zip", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (rescuePrompt == DialogResult.Yes)
                        return await ArchiveService.RescueExtractAsync(arc, outDir, pwd, _chkOverwrite.Checked, _chkBgExtract.Checked, prog, ct);
                }
                return r;
            }
        }, finalOut, allowDeleteArchive: true, archiveToDelete: arc);
    }

    private async Task RunTestArchiveAsync()
    {
        string arc = _txtArchivePath.Text.Trim().Trim('"');
        if (!File.Exists(arc)) return;
        string? pwd = _currentFrame?.ArchivePath == arc ? _currentFrame.Password : null;
        await RunExtractOperationAsync((p, ct) => ArchiveService.TestArchiveAsync(arc, pwd, p, ct), "", allowDeleteArchive: false);
    }

    private async Task RunRescueExtractAsync()
    {
        string arc = _txtArchivePath.Text.Trim().Trim('"');
        string outDir = _txtExtractOut.Text.Trim().Trim('"');
        if (!File.Exists(arc)) return;
        if (string.IsNullOrEmpty(outDir)) outDir = Path.Combine(Path.GetDirectoryName(arc) ?? "", Path.GetFileNameWithoutExtension(arc) + "_Rescued");
        string? pwd = _currentFrame?.ArchivePath == arc ? _currentFrame.Password : null;
        await RunExtractOperationAsync((p, ct) => ArchiveService.RescueExtractAsync(arc, outDir, pwd, _chkOverwrite.Checked, _chkBgExtract.Checked, p, ct), outDir, allowDeleteArchive: false);
    }

    private async Task RunExtractOperationAsync(
        Func<IProgress<string>, CancellationToken, Task<(bool Success, string Message)>> op,
        string openFolderTarget,
        bool allowDeleteArchive,
        string? archiveToDelete = null)
    {
        _txtLogExtract.Clear();
        SetExtractBusy(true);
        _cts = new CancellationTokenSource();
        var prog = new Progress<string>(s => _txtLogExtract.AppendText(s + Environment.NewLine));
        _lblStatusExtract.Text = Strings.T("Đang xử lý...", "Processing...");
        _lblStatusExtract.ForeColor = Theme.DescText;

        try
        {
            var (ok, msg) = await op(prog, _cts.Token);
            _lblStatusExtract.Text = msg;
            _lblStatusExtract.ForeColor = ok ? Color.LightGreen : Color.OrangeRed;
            _txtLogExtract.AppendText(Environment.NewLine + msg + Environment.NewLine);

            if (ok)
            {
                if (allowDeleteArchive && _chkDeleteAfterExtract.Checked && !string.IsNullOrEmpty(archiveToDelete) && File.Exists(archiveToDelete))
                {
                    try { File.Delete(archiveToDelete); } catch { }
                }
                if (_chkOpenAfterExtract.Checked && !string.IsNullOrEmpty(openFolderTarget) && Directory.Exists(openFolderTarget))
                {
                    try { Process.Start("explorer.exe", $"\"{openFolderTarget}\""); } catch { }
                }
                if (_chkShutdownExtract.Checked)
                    TriggerShutdown();
            }
        }
        finally
        {
            SetExtractBusy(false);
            _cts?.Dispose();
            _cts = null;
        }
    }

    // ==================== TAB 2: COMPRESS LOGIC ====================
    private void AddCompressSources(IEnumerable<string> paths)
    {
        foreach (var p in paths)
        {
            if ((File.Exists(p) || Directory.Exists(p)) && !_lstCompressSources.Items.Contains(p))
                _lstCompressSources.Items.Add(p);
        }
        if (string.IsNullOrWhiteSpace(_txtCompressOut.Text) && _lstCompressSources.Items.Count > 0)
        {
            string first = _lstCompressSources.Items[0]?.ToString() ?? "";
            if (!string.IsNullOrEmpty(first))
            {
                string ext = _chkSfx.Checked ? "exe" : (_cboFormat.SelectedItem?.ToString() ?? "7z");
                _txtCompressOut.Text = first.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + "." + ext;
            }
        }
    }

    private void ApplyPreset()
    {
        switch (_cboPreset.SelectedIndex)
        {
            case 1: // Ultra + Solid
                _cboFormat.SelectedItem = "7z";
                _cboLevel.SelectedIndex = 5;
                _chkSolid.Checked = true;
                _cboSplitVolume.Text = "";
                break;
            case 2: // Max Compatibility ZIP
                _cboFormat.SelectedItem = "zip";
                _cboLevel.SelectedIndex = 3;
                _chkSolid.Checked = false;
                _chkSfx.Checked = false;
                _cboSplitVolume.Text = "";
                break;
            case 3: // Split 25MB
                _cboFormat.SelectedItem = "7z";
                _cboLevel.SelectedIndex = 3;
                _chkSfx.Checked = false;
                _cboSplitVolume.Text = "25m";
                break;
            case 4: // Fastest Backup
                _cboFormat.SelectedItem = "7z";
                _cboLevel.SelectedIndex = 1;
                _chkSolid.Checked = false;
                _cboSplitVolume.Text = "";
                break;
        }
        SyncCompressOutputExt();
        SavePrefs();
    }

    private void SyncCompressOutputExt()
    {
        if (string.IsNullOrWhiteSpace(_txtCompressOut.Text)) return;
        string ext = _chkSfx.Checked ? ".exe" : "." + (_cboFormat.SelectedItem?.ToString() ?? "7z");
        _txtCompressOut.Text = Path.ChangeExtension(_txtCompressOut.Text, ext);
    }

    private async Task RunCompressAsync()
    {
        var inputs = _lstCompressSources.Items.Cast<string>().ToList();
        string outPath = _txtCompressOut.Text.Trim().Trim('"');
        if (inputs.Count == 0 || string.IsNullOrEmpty(outPath))
        {
            MessageBox.Show(Strings.T("Vui lòng chọn nguồn và tệp đầu ra.", "Please select sources and output archive."), "WinClean", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        SavePrefs();
        _txtLogCompress.Clear();
        _btnStartCompress.Enabled = false;
        _btnCancelCompress.Enabled = true;
        _cts = new CancellationTokenSource();
        var prog = new Progress<string>(s => _txtLogCompress.AppendText(s + Environment.NewLine));
        _lblStatusCompress.Text = Strings.T("Đang nén...", "Compressing...");
        _lblStatusCompress.ForeColor = Theme.DescText;

        var opts = new ArchiveCompressOptions
        {
            Format = _cboFormat.SelectedItem?.ToString() ?? "7z",
            Level = int.Parse((_cboLevel.SelectedItem?.ToString() ?? "5")[..1]),
            Password = string.IsNullOrEmpty(_txtCompressPwd.Text) ? null : _txtCompressPwd.Text,
            EncryptFileNames = _chkEncryptNames.Checked,
            SolidMode = _chkSolid.Checked,
            CreateSfx = _chkSfx.Checked,
            SplitVolume = _cboSplitVolume.Text.Trim(),
            ExcludeDev = _chkExcludeDev.Checked,
            ExtraExcludes = _txtExtraExcludes.Text.Trim(),
            RunInBackground = _chkBgCompress.Checked
        };

        try
        {
            var (ok, msg) = await ArchiveService.CompressAsync(inputs, outPath, opts, prog, _cts.Token);
            _lblStatusCompress.Text = msg;
            _lblStatusCompress.ForeColor = ok ? Color.LightGreen : Color.OrangeRed;
            _txtLogCompress.AppendText(Environment.NewLine + msg + Environment.NewLine);
            if (ok && _chkShutdownCompress.Checked) TriggerShutdown();
        }
        finally
        {
            _btnStartCompress.Enabled = true;
            _btnCancelCompress.Enabled = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    // ==================== TAB 3: COMPARE, SPLIT/MERGE & BATCH ====================
    private async Task RunCompareAsync()
    {
        string a = _txtDiffA.Text.Trim().Trim('"');
        string b = _txtDiffB.Text.Trim().Trim('"');
        if (!File.Exists(a) || !File.Exists(b))
        {
            MessageBox.Show(Strings.T("Vui lòng chọn đầy đủ Archive A và B.", "Please select both Archive A and B."), "WinClean", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _dgvDiff.Rows.Clear();
        _lblStatusTools.Text = Strings.T("Đang so sánh...", "Comparing...");
        var (ok, msg, diffs) = await ArchiveService.CompareArchivesAsync(a, b);
        _lblStatusTools.Text = msg;
        if (!ok) return;

        foreach (var d in diffs)
        {
            string st = d.Status switch
            {
                ArchiveDiffStatus.Added => Strings.T("+ Mới thêm", "+ Added"),
                ArchiveDiffStatus.Removed => Strings.T("- Đã xóa", "- Removed"),
                _ => Strings.T("~ Đã sửa", "~ Modified")
            };
            _dgvDiff.Rows.Add(st, d.Path, d.SizeA > 0 ? FormatSize(d.SizeA) : "-", d.SizeB > 0 ? FormatSize(d.SizeB) : "-");
        }
    }

    private async Task RunSplitBinaryAsync()
    {
        string src = _txtSplitSrc.Text.Trim().Trim('"');
        string outDir = _txtSplitOut.Text.Trim().Trim('"');
        if (!File.Exists(src)) return;
        if (string.IsNullOrEmpty(outDir)) outDir = Path.GetDirectoryName(src) ?? "";

        long bytes = (long)_numSplitMb.Value * 1024L * 1024L;
        _lblStatusTools.Text = Strings.T("Đang tách tệp...", "Splitting file...");
        var (_, msg) = await ArchiveService.SplitFileBinaryAsync(src, outDir, bytes);
        _lblStatusTools.Text = msg;
    }

    private async Task RunMergeBinaryAsync()
    {
        string src = _txtSplitSrc.Text.Trim().Trim('"');
        if (!File.Exists(src)) return;
        string outDir = _txtSplitOut.Text.Trim().Trim('"');
        if (string.IsNullOrEmpty(outDir)) outDir = Path.GetDirectoryName(src) ?? "";
        string baseName = src.EndsWith(".001", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileName(src)[..^4]
            : Path.GetFileName(src) + ".merged";
        string outFile = Path.Combine(outDir, baseName);

        _lblStatusTools.Text = Strings.T("Đang ghép tệp...", "Merging file...");
        var (_, msg) = await ArchiveService.MergeFileBinaryAsync(src, outFile);
        _lblStatusTools.Text = msg;
    }

    private async Task RunBatchAsync(bool convertTo7z)
    {
        var files = _lstBatchArchives.Items.Cast<string>().Where(File.Exists).ToList();
        if (files.Count == 0) return;

        string customOut = _txtBatchOut.Text.Trim().Trim('"');
        int done = 0;
        foreach (var f in files)
        {
            string baseDir = string.IsNullOrEmpty(customOut) ? (Path.GetDirectoryName(f) ?? "") : customOut;
            if (!convertTo7z)
            {
                string dest = Path.Combine(baseDir, Path.GetFileNameWithoutExtension(f));
                _lblStatusTools.Text = $"[{done + 1}/{files.Count}] {Path.GetFileName(f)}...";
                var (ok, _) = await ArchiveService.ExtractAsync(f, dest, overwrite: true);
                if (ok) done++;
            }
            else
            {
                string tempExtract = Path.Combine(_tempRoot, "Batch_" + Guid.NewGuid().ToString("N")[..8]);
                _lblStatusTools.Text = $"[{done + 1}/{files.Count}] {Path.GetFileName(f)} -> .7z...";
                var (ok1, _) = await ArchiveService.ExtractAsync(f, tempExtract, overwrite: true);
                if (ok1)
                {
                    string out7z = Path.Combine(baseDir, Path.GetFileNameWithoutExtension(f) + ".7z");
                    var (ok2, _) = await ArchiveService.CompressAsync(Directory.GetFileSystemEntries(tempExtract), out7z, "7z", 5);
                    if (ok2) done++;
                }
                try { if (Directory.Exists(tempExtract)) Directory.Delete(tempExtract, true); } catch { }
            }
        }
        _lblStatusTools.Text = Strings.T($"Hoàn tất hàng loạt: {done}/{files.Count} tệp.", $"Batch complete: {done}/{files.Count} file(s).");
    }

    // ==================== HELPERS ====================
    private void SetExtractBusy(bool busy)
    {
        _btnExtractSmart.Enabled = !busy;
        _btnExtractAll.Enabled = !busy;
        _btnTest.Enabled = !busy;
        _btnRescue.Enabled = !busy;
        _btnCancelExtract.Enabled = busy;
    }

    private void UpdateEngineStatusLabel()
    {
        bool has7Zip = ArchiveService.Is7ZipAvailable();
        _lblStatusExtract.Text = has7Zip
            ? Strings.T($"7-Zip: {Path.GetFileName(ArchiveService.Get7ZipPath())}", $"7-Zip: {Path.GetFileName(ArchiveService.Get7ZipPath())}")
            : Strings.T("⚠ Chưa có 7z.exe (chỉ hỗ trợ .zip cơ bản)", "⚠ 7z.exe not found (basic .zip only)");
        _lblStatusExtract.ForeColor = has7Zip ? Theme.DescText : Color.OrangeRed;
    }

    private void SavePrefs()
    {
        _prefs.Format = _cboFormat.SelectedItem?.ToString() ?? "7z";
        _prefs.Level = int.Parse((_cboLevel.SelectedItem?.ToString() ?? "5")[..1]);
        _prefs.SolidMode = _chkSolid.Checked;
        _prefs.EncryptFileNames = _chkEncryptNames.Checked;
        _prefs.CreateSfx = _chkSfx.Checked;
        _prefs.ExcludeDev = _chkExcludeDev.Checked;
        _prefs.ExtraExcludes = _txtExtraExcludes.Text;
        _prefs.SplitVolume = _cboSplitVolume.Text;
        _prefs.Overwrite = _chkOverwrite.Checked;
        _prefs.OpenAfterExtract = _chkOpenAfterExtract.Checked;
        _prefs.DeleteArchiveAfterExtract = _chkDeleteAfterExtract.Checked;
        _prefs.RunInBackground = _chkBgExtract.Checked || _chkBgCompress.Checked;
        _prefs.ShutdownAfterDone = _chkShutdownExtract.Checked || _chkShutdownCompress.Checked;
        _prefs.LastOutputDir = _txtExtractOut.Text;
        _prefs.Save();
    }

    private static void TriggerShutdown()
    {
        var r = MessageBox.Show(
            Strings.T("Tác vụ đã xong! Máy tính sẽ tắt sau 60 giây.\nBấm Cancel để hủy tắt máy.",
                      "Done! PC will shut down in 60s. Click Cancel to abort."),
            "WinClean", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
        if (r == DialogResult.OK)
        {
            Process.Start(new ProcessStartInfo("shutdown", "/s /t 60") { CreateNoWindow = true, UseShellExecute = false });
        }
    }

    private void OnAppExitCleanup(object? sender, EventArgs e) => CleanupTempAndWatchers();

    private void CleanupTempAndWatchers()
    {
        Application.ApplicationExit -= OnAppExitCleanup;
        foreach (var w in _watchers)
        {
            try { w.EnableRaisingEvents = false; w.Dispose(); } catch { }
        }
        _watchers.Clear();
        try { if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, true); } catch { }
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes:N0} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024):F2} MB";
        return $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
    }

    private static Button MakeSubTabBtn(string text, bool active)
    {
        var b = new Button
        {
            Text = text,
            Font = Theme.FontBase,
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
            BackColor = active ? Theme.Primary : Theme.BtnBg,
            ForeColor = active ? Color.White : Theme.BtnText,
            Padding = new Padding(12, 6, 12, 6),
            Margin = new Padding(0, 0, 8, 0),
            Cursor = Cursors.Hand,
            UseMnemonic = false
        };
        b.FlatAppearance.BorderColor = Theme.BtnBorder;
        b.FlatAppearance.BorderSize = active ? 0 : 1;
        return b;
    }

    private static Button MakePrimaryBtn(string text)
    {
        var b = new Button
        {
            Text = text,
            Font = Theme.FontBase,
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Primary,
            ForeColor = Color.White,
            Padding = new Padding(10, 5, 10, 5),
            Margin = new Padding(0, 2, 6, 2),
            Cursor = Cursors.Hand,
            UseMnemonic = false
        };
        b.FlatAppearance.BorderSize = 0;
        return b;
    }

    private static Button MakeActionBtn(string text)
    {
        var b = new Button
        {
            Text = text,
            Font = Theme.FontBase,
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.BtnBg,
            ForeColor = Theme.BtnText,
            Padding = new Padding(8, 4, 8, 4),
            Margin = new Padding(0, 2, 6, 2),
            Cursor = Cursors.Hand,
            UseMnemonic = false
        };
        b.FlatAppearance.BorderColor = Theme.BtnBorder;
        b.FlatAppearance.BorderSize = 1;
        return b;
    }

    private static Button MakeCompactBtn(string text)
    {
        var b = new Button
        {
            Text = text,
            Font = Theme.FontSmall,
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.BtnBg,
            ForeColor = Theme.BtnText,
            Padding = new Padding(5, 2, 5, 2),
            Margin = new Padding(0, 1, 4, 1),
            Cursor = Cursors.Hand,
            UseMnemonic = false
        };
        b.FlatAppearance.BorderColor = Theme.BtnBorder;
        b.FlatAppearance.BorderSize = 1;
        return b;
    }

    private static Label MakeLabel(string text) => new()
    {
        Text = text,
        ForeColor = Theme.DescText,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(0, 6, 6, 6),
        UseMnemonic = false
    };

    private static TextBox MakeTextBox() => new()
    {
        Dock = DockStyle.Fill,
        BackColor = Theme.MainBg,
        ForeColor = Theme.TitleText,
        BorderStyle = BorderStyle.FixedSingle,
        Margin = new Padding(0, 4, 6, 4)
    };

    private static CheckBox MakeCheck(string text, bool isChecked) => new()
    {
        Text = text,
        Checked = isChecked,
        AutoSize = true,
        ForeColor = Theme.TitleText,
        Margin = new Padding(0, 3, 12, 3),
        UseMnemonic = false
    };

    private static TextBox MakeLogBox() => new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        BackColor = Theme.CardBg,
        ForeColor = Theme.TitleText,
        Font = new Font("Consolas", 9f),
        BorderStyle = BorderStyle.FixedSingle
    };
}
