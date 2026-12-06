namespace frm_cleanup.UI;

/// <summary>Một dòng điều hướng trong sidebar (tương đương .nav-item trong mockup).</summary>
internal sealed class NavItem : Panel
{
    private readonly Panel _accentBar;
    private readonly Label _iconLabel;
    private readonly Label _textLabel;
    private readonly Label _badgeLabel;
    private bool _isActive;
    private bool _isHovered;

    public string TabKey { get; }
    private readonly string _searchText;

    public NavItem(string tabKey, string icon, string text, string? badge = null)
    {
        TabKey = tabKey;
        _searchText = text.ToLowerInvariant();
        Dock = DockStyle.Top;
        Height = 34;
        Cursor = Cursors.Hand;
        BackColor = Theme.SidebarBg;

        _accentBar = new Panel { Dock = DockStyle.Left, Width = 3, BackColor = Theme.SidebarBg };

        _iconLabel = new Label
        {
            Dock = DockStyle.Left,
            Width = 30,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Theme.NavText,
            Font = Theme.FontEmoji,
            Text = icon,
            BackColor = Color.Transparent,
        };

        _textLabel = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Theme.NavText,
            Font = Theme.FontBase,
            Text = text,
            BackColor = Color.Transparent,
        };

        _badgeLabel = new Label
        {
            Dock = DockStyle.Right,
            Width = 28,
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Color.White,
            BackColor = Theme.NavBadgeBg,
            Font = Theme.FontBadge,
            Visible = !string.IsNullOrEmpty(badge),
            Text = badge ?? string.Empty,
        };

        Controls.Add(_textLabel);
        Controls.Add(_badgeLabel);
        Controls.Add(_iconLabel);
        Controls.Add(_accentBar);

        // Forward events only from child controls; subscribing `this` causes infinite recursion (StackOverflowException).
        foreach (Control c in new Control[] { _accentBar, _iconLabel, _textLabel, _badgeLabel })
        {
            c.Cursor = Cursors.Hand;
            c.Click += (_, _) => OnClick(EventArgs.Empty);
            c.MouseEnter += (_, _) => SetHovered(true);
            c.MouseLeave += (_, _) => CheckMouseLeave();
        }
    }

    public bool MatchesSearch(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        return RemoveDiacritics(_searchText).Contains(RemoveDiacritics(query));
    }

    private static string RemoveDiacritics(string text)
    {
        string normalized = text.Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(normalized.Length);
        foreach (char c in normalized)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark)
                continue;
            sb.Append(c switch
            {
                'đ' => 'd',
                'Đ' => 'd',
                _ => char.ToLowerInvariant(c)
            });
        }
        return sb.ToString().Normalize(System.Text.NormalizationForm.FormC);
    }

    public void SetBadge(string? text)
    {
        _badgeLabel.Text = text ?? string.Empty;
        _badgeLabel.Visible = !string.IsNullOrEmpty(text);
    }

    public bool IsActive
    {
        get => _isActive;
        set
        {
            _isActive = value;
            ApplyVisual(_isHovered);
        }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        SetHovered(true);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        CheckMouseLeave();
    }

    private void SetHovered(bool hovered)
    {
        if (_isHovered == hovered) return;
        _isHovered = hovered;
        ApplyVisual(_isHovered);
    }

    private void CheckMouseLeave()
    {
        if (IsDisposed) return;
        if (IsHandleCreated && ClientRectangle.Contains(PointToClient(MousePosition)))
            return;

        SetHovered(false);
    }

    private void ApplyVisual(bool hover)
    {
        if (_isActive)
        {
            BackColor = Theme.NavActiveBg;
            _accentBar.BackColor = Theme.AccentBlue;
            _textLabel.ForeColor = Color.White;
            _iconLabel.ForeColor = Color.White;
        }
        else if (hover)
        {
            BackColor = Theme.NavHoverBg;
            _accentBar.BackColor = Theme.SidebarBg;
            _textLabel.ForeColor = Theme.NavTextHover;
            _iconLabel.ForeColor = Theme.NavTextHover;
        }
        else
        {
            BackColor = Theme.SidebarBg;
            _accentBar.BackColor = Theme.SidebarBg;
            _textLabel.ForeColor = Theme.NavText;
            _iconLabel.ForeColor = Theme.NavText;
        }
    }
}
