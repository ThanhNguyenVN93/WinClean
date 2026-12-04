using Guna.UI2.WinForms;

namespace frm_cleanup.UI;

internal enum ButtonKind { Default, Primary, Danger, Success }

/// <summary>Factory các control dùng chung để các tab giữ đúng style trong mockup.</summary>
internal static class UiHelpers
{
    /// <summary>
    /// WinForms xếp các control Dock=Top/Left/Right theo thứ tự NGƯỢC với thứ tự Controls.Add
    /// (control add sau cùng nằm gần mép nhất). 3 hàm Stack* này cho phép liệt kê control theo
    /// đúng thứ tự hiển thị mong muốn (trên->dưới, trái->phải) mà không cần tự đảo ngược tay.
    /// </summary>
    public static void StackTop(Control host, params Control[] topToBottom)
    {
        for (int i = topToBottom.Length - 1; i >= 0; i--) host.Controls.Add(topToBottom[i]);
    }

    public static void StackLeft(Control host, params Control[] leftToRight)
    {
        for (int i = leftToRight.Length - 1; i >= 0; i--) host.Controls.Add(leftToRight[i]);
    }

    public static void StackRight(Control host, params Control[] rightToLeft)
    {
        for (int i = rightToLeft.Length - 1; i >= 0; i--) host.Controls.Add(rightToLeft[i]);
    }

    public static Guna2Button Button(string text, ButtonKind kind = ButtonKind.Default, bool enabled = true)
    {
        var (fill, border, fore) = kind switch
        {
            ButtonKind.Primary => (Theme.Primary, Theme.PrimaryDark, Color.White),
            ButtonKind.Danger => (Theme.Danger, Theme.DangerDark, Color.White),
            ButtonKind.Success => (Theme.Success, Theme.SuccessDark, Color.White),
            _ => (Theme.BtnBg, Theme.BtnBorder, Theme.BtnText),
        };

        var textSize = TextRenderer.MeasureText(text, Theme.FontBase, Size.Empty, TextFormatFlags.NoPadding);

        var btn = new Guna2Button
        {
            Text = text,
            Font = Theme.FontBase,
            Height = 32,
            AutoSize = false,
            Width = textSize.Width + 44,
            Padding = new Padding(4),
            Margin = new Padding(0, 0, 8, 8),
            FillColor = fill,
            BorderColor = border,
            ForeColor = fore,
            BorderThickness = 1,
            BorderRadius = 6,
            Enabled = enabled,
            Cursor = Cursors.Hand,
            Animated = true,
        };
        btn.HoverState.FillColor = ControlPaint.Dark(fill, 0.05f);
        return btn;
    }

    /// <summary>Hộp thoại nhập 1 dòng text đơn giản (WinForms không có InputBox sẵn như VB).
    /// Trả về null nếu người dùng bấm Hủy hoặc đóng cửa sổ.</summary>
    public static string? PromptText(string title, string message, string placeholder = "")
    {
        using var dlg = new Form
        {
            Text = title,
            Size = new Size(420, 180),
            StartPosition = FormStartPosition.CenterParent,
            BackColor = Theme.MainBg,
            ForeColor = Theme.TitleText,
            Font = Theme.FontBase,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
        };

        var lbl = new Label { Text = message, Dock = DockStyle.Top, Height = 44, Padding = new Padding(12, 12, 12, 0), ForeColor = Theme.TitleText };
        var txt = new Guna2TextBox
        {
            Dock = DockStyle.Top,
            Margin = new Padding(12, 0, 12, 0),
            PlaceholderText = placeholder,
            ForeColor = Theme.TitleText,
            FillColor = Theme.CardBg,
            BorderColor = Theme.CardBorder,
        };
        var txtWrap = new Panel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(12, 0, 12, 0) };
        txtWrap.Controls.Add(txt);

        string? result = null;
        var btnOk = Button(Strings.T("OK", "OK"), ButtonKind.Primary);
        var btnCancel = Button(Strings.T("Hủy", "Cancel"));
        btnOk.Click += (_, _) => { result = txt.Text.Trim(); dlg.DialogResult = DialogResult.OK; };
        btnCancel.Click += (_, _) => dlg.DialogResult = DialogResult.Cancel;
        txt.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; btnOk.PerformClick(); } };

        var btnRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 8, 12, 0) };
        btnRow.Controls.Add(btnCancel);
        btnRow.Controls.Add(btnOk);

        dlg.Controls.Add(btnRow);
        dlg.Controls.Add(txtWrap);
        dlg.Controls.Add(lbl);
        dlg.AcceptButton = btnOk;
        dlg.CancelButton = btnCancel;

        return dlg.ShowDialog() == DialogResult.OK ? result : null;
    }

    public static Guna2Panel Card()
    {
        return new Guna2Panel
        {
            BackColor = Theme.CardBg,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 8,
            Padding = new Padding(14, 12, 14, 12),
            AutoSize = false,
        };
    }

    public static Label SectionLabel(string text)
    {
        return new Label
        {
            Dock = DockStyle.Top,
            Text = text.ToUpperInvariant(),
            Font = Theme.FontSectionLabel,
            ForeColor = Theme.MutedText,
            Height = 22,
            Padding = new Padding(0, 4, 0, 0),
        };
    }

    public static Label CardTitle(string text)
    {
        return new Label
        {
            Dock = DockStyle.Top,
            Text = text,
            Font = Theme.FontCardTitle,
            ForeColor = Theme.TitleText,
            Height = 28,
            Padding = new Padding(0, 0, 0, 8),
        };
    }

    public static Guna2ProgressBar ProgressBar(Color fillColor, int value = 0)
    {
        return new Guna2ProgressBar
        {
            Dock = DockStyle.Top,
            Height = 6,
            Minimum = 0,
            Maximum = 100,
            Value = value,
            ProgressColor = fillColor,
            ProgressColor2 = fillColor,
            FillColor = Color.FromArgb(0xe0, 0xe0, 0xe0),
        };
    }

    public static Guna2ToggleSwitch Toggle(bool isChecked)
    {
        var toggle = new Guna2ToggleSwitch
        {
            Checked = isChecked,
            Width = 40,
            Height = 22,
            Cursor = Cursors.Hand,
            Margin = new Padding(0),
        };
        toggle.CheckedState.FillColor = Theme.Primary;
        toggle.CheckedState.BorderColor = Theme.Primary;
        return toggle;
    }

    public static Guna2CheckBox CheckBox(string text, bool isChecked)
    {
        // Guna2CustomCheckBox KHÔNG BAO GIỜ vẽ chữ Text (đã test trực tiếp: mọi cấu hình AutoSize/Dock
        // đều chỉ hiện đúng ô vuông check, chữ biến mất hoàn toàn - là giới hạn của chính control đó
        // trong bản Guna.UI2 2.0.5.1 đang dùng). Phải dùng Guna2CheckBox (control chuẩn, có hỗ trợ label)
        // thay vì Guna2CustomCheckBox.
        return new Guna2CheckBox
        {
            Text = text,
            Checked = isChecked,
            Font = Theme.FontBase,
            ForeColor = Theme.BtnText,
            AutoSize = true,
            CheckedState = { BorderColor = Theme.Primary, FillColor = Theme.Primary },
            Cursor = Cursors.Hand,
        };
    }

    /// <summary>Bọc checkbox trong 1 Panel Dock=Top có chiều cao cố định rồi trả về Panel đó để add vào
    /// container thay vì add thẳng checkbox, đảm bảo hàng luôn có đúng khoảng trống bất kể checkbox
    /// AutoSize ra sao.</summary>
    public static Panel CheckBoxRow(Guna2CheckBox checkbox, int rowHeight = 32, int bottomMargin = 8)
    {
        checkbox.Location = new Point(0, (rowHeight - checkbox.Height) / 2);
        var row = new Panel { Dock = DockStyle.Top, Height = rowHeight, Margin = new Padding(0, 0, 0, bottomMargin) };
        row.Controls.Add(checkbox);
        return row;
    }

    public static TableLayoutPanel SettingRow(string title, string desc, Control rightControl)
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 54,
            ColumnCount = 2,
            RowCount = 2,
            Padding = new Padding(0, 8, 0, 0),
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        row.RowStyles.Add(new RowStyle(SizeType.Absolute, 1));

        var info = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        info.Controls.Add(new Label { Text = title, Font = Theme.FontBase, ForeColor = Theme.TitleText, AutoSize = true });
        if (!string.IsNullOrEmpty(desc))
        {
            info.Controls.Add(new Label { Text = desc, Font = Theme.FontSmall, ForeColor = Theme.LightMutedText, AutoSize = true, Margin = new Padding(0, 2, 0, 0) });
        }

        rightControl.Anchor = AnchorStyles.Right;
        row.Controls.Add(info, 0, 0);
        row.Controls.Add(rightControl, 1, 0);

        var sep = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0), BackColor = Color.FromArgb(0xf0, 0xf0, 0xf0) };
        row.Controls.Add(sep, 0, 1);
        row.SetColumnSpan(sep, 2);
        return row;
    }

    public static Guna2DataGridView DataGrid()
    {
        var grid = new Guna2DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            ReadOnly = false,
            RowHeadersVisible = false,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.None,
            Font = Theme.FontBase,
            ThemeStyle =
            {
                HeaderStyle = { BackColor = Color.FromArgb(0xf0, 0xf0, 0xf0), ForeColor = Theme.MutedText, Font = Theme.FontHeaderBold },
                RowsStyle =
                {
                    BackColor = Color.White,
                    ForeColor = Theme.TitleText,
                    SelectionBackColor = Color.FromArgb(0xeb, 0xf5, 0xfb),
                    SelectionForeColor = Theme.TitleText,
                },
                AlternatingRowsStyle = { BackColor = Color.White },
                GridColor = Color.FromArgb(0xf0, 0xf0, 0xf0),
            },
        };
        return grid;
    }

    public static Label Tag(string text, bool blue)
    {
        return new Label
        {
            Text = text,
            AutoSize = true,
            Font = Theme.FontSmall,
            Padding = new Padding(6, 2, 6, 2),
            BackColor = blue ? Color.FromArgb(0xd6, 0xea, 0xf8) : Color.FromArgb(0xee, 0xee, 0xee),
            ForeColor = blue ? Color.FromArgb(0x1a, 0x52, 0x76) : Color.FromArgb(0x66, 0x66, 0x66),
        };
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):F1} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
    }

    private sealed class ThemedMenuColors : ProfessionalColorTable
    {
        public override Color MenuItemSelected => Theme.NavHoverBg;
        public override Color MenuItemSelectedGradientBegin => Theme.NavHoverBg;
        public override Color MenuItemSelectedGradientEnd => Theme.NavHoverBg;
        public override Color MenuItemBorder => Theme.AccentBlue;
        public override Color MenuBorder => Theme.CardBorder;
        public override Color ToolStripDropDownBackground => Theme.CardBg;
        public override Color ImageMarginGradientBegin => Theme.CardBg;
        public override Color ImageMarginGradientMiddle => Theme.CardBg;
        public override Color ImageMarginGradientEnd => Theme.CardBg;
        public override Color SeparatorDark => Theme.CardBorder;
        public override Color SeparatorLight => Theme.CardBorder;
    }

    /// <summary>ContextMenuStrip có nền/màu đồng bộ với theme sáng/tối hiện tại của app.</summary>
    public static ContextMenuStrip ThemedMenuStrip()
    {
        var menu = new ContextMenuStrip
        {
            Renderer = new ToolStripProfessionalRenderer(new ThemedMenuColors()),
            BackColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            Font = Theme.FontBase,
            ShowImageMargin = false,
        };
        return menu;
    }

    public static void OpenFolderInExplorer(string folderPath)
    {
        try
        {
            Directory.CreateDirectory(folderPath);
            var psi = new System.Diagnostics.ProcessStartInfo("explorer.exe")
            {
                UseShellExecute = false
            };
            psi.ArgumentList.Add(folderPath);
            using var _ = System.Diagnostics.Process.Start(psi);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Strings.T($"Không thể mở thư mục: {ex.Message}", $"Could not open folder: {ex.Message}"), "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
