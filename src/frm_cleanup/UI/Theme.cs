namespace frm_cleanup.UI;

/// <summary>Màu sắc lấy từ frm_cleanup_mockup.html, hỗ trợ Light / Dark mode.</summary>
internal static class Theme
{
    public static readonly Color SidebarBg = Color.FromArgb(0x0d, 0x21, 0x37);
    public static readonly Color SidebarHeaderBg = Color.FromArgb(0x0a, 0x1b, 0x2e);
    public static readonly Color SidebarSeparator = Color.FromArgb(0x16, 0x2f, 0x49);
    public static readonly Color NavText = Color.FromArgb(0x7e, 0xaa, 0xc8);
    public static readonly Color NavTextHover = Color.FromArgb(0xb8, 0xd4, 0xe8);
    public static readonly Color NavLabel = Color.FromArgb(0x2d, 0x5a, 0x7a);
    public static readonly Color NavActiveBg = Color.FromArgb(0x1b, 0x37, 0x53);
    public static readonly Color NavHoverBg = Color.FromArgb(0x12, 0x2a, 0x42);
    public static readonly Color AccentBlue = Color.FromArgb(0x34, 0x98, 0xdb);
    public static readonly Color NavBadgeBg = Color.FromArgb(0xc0, 0x39, 0x2b);

    public static bool IsDark { get; private set; }

    public static Color MainBg { get; private set; } = Color.FromArgb(0xf5, 0xf5, 0xf5);
    public static Color TopbarBg { get; private set; } = Color.White;
    public static Color TopbarBorder { get; private set; } = Color.FromArgb(0xdd, 0xdd, 0xdd);
    public static Color TitleText { get; private set; } = Color.FromArgb(0x1a, 0x1a, 0x1a);
    public static Color DescText { get; private set; } = Color.FromArgb(0x99, 0x99, 0x99);

    public static Color CardBg { get; private set; } = Color.White;
    public static Color CardBorder { get; private set; } = Color.FromArgb(0xe0, 0xe0, 0xe0);

    public static readonly Color Primary = Color.FromArgb(0x24, 0x71, 0xa3);
    public static readonly Color PrimaryDark = Color.FromArgb(0x1a, 0x52, 0x76);
    public static readonly Color Danger = Color.FromArgb(0xe7, 0x4c, 0x3c);
    public static readonly Color DangerDark = Color.FromArgb(0xc0, 0x39, 0x2b);
    public static readonly Color Success = Color.FromArgb(0x27, 0xae, 0x60);
    public static readonly Color SuccessDark = Color.FromArgb(0x1e, 0x84, 0x49);
    public static readonly Color Warning = Color.FromArgb(0xf3, 0x9c, 0x12);
    public static readonly Color WarningDark = Color.FromArgb(0xc8, 0x7f, 0x0a);

    public static Color BtnBg { get; private set; } = Color.White;
    public static Color BtnBorder { get; private set; } = Color.FromArgb(0xcc, 0xcc, 0xcc);
    public static Color BtnText { get; private set; } = Color.FromArgb(0x33, 0x33, 0x33);

    public static readonly Color StatusBarBg = SidebarBg;
    public static readonly Color StatusBarText = Color.FromArgb(0x4a, 0x7a, 0x9b);

    public static Color MutedText { get; private set; } = Color.FromArgb(0x88, 0x88, 0x88);
    public static Color LightMutedText { get; private set; } = Color.FromArgb(0x99, 0x99, 0x99);

    public static readonly Font FontBase = new("Segoe UI", 9f);
    public static readonly Font FontSmall = new("Segoe UI", 8f);
    public static readonly Font FontMono = new("Consolas", 8.5f);
    public static readonly Font FontTitle = new("Segoe UI", 11f, FontStyle.Bold);
    public static readonly Font FontCardTitle = new("Segoe UI", 10f, FontStyle.Bold);
    public static readonly Font FontSectionLabel = new("Segoe UI", 8f, FontStyle.Bold);
    public static readonly Font FontBadge = new("Segoe UI", 7.5f, FontStyle.Bold);
    public static readonly Font FontHeaderBold = new("Segoe UI", 8.5f, FontStyle.Bold);
    public static readonly Font FontEmoji = new("Segoe UI Emoji", 10f);
    public static readonly Font FontEmojiLarge = new("Segoe UI Emoji", 13f);
    public static readonly Font FontStatNumber = new("Segoe UI", 15f, FontStyle.Bold);
    public static readonly Font FontScoreNumber = new("Segoe UI", 30f, FontStyle.Bold);

    public static void ApplyTheme(bool dark)
    {
        IsDark = dark;
        if (dark)
        {
            MainBg = Color.FromArgb(0x14, 0x19, 0x23);
            TopbarBg = Color.FromArgb(0x1b, 0x22, 0x30);
            TopbarBorder = Color.FromArgb(0x2c, 0x35, 0x45);
            TitleText = Color.FromArgb(0xe6, 0xed, 0xf3);
            DescText = Color.FromArgb(0x8b, 0x94, 0x9e);
            CardBg = Color.FromArgb(0x1f, 0x27, 0x36);
            CardBorder = Color.FromArgb(0x30, 0x3a, 0x4d);
            BtnBg = Color.FromArgb(0x28, 0x32, 0x44);
            BtnBorder = Color.FromArgb(0x3d, 0x4a, 0x61);
            BtnText = Color.FromArgb(0xe6, 0xed, 0xf3);
            MutedText = Color.FromArgb(0x9b, 0xa3, 0xb0);
            LightMutedText = Color.FromArgb(0x8b, 0x94, 0x9e);
        }
        else
        {
            MainBg = Color.FromArgb(0xf5, 0xf5, 0xf5);
            TopbarBg = Color.White;
            TopbarBorder = Color.FromArgb(0xdd, 0xdd, 0xdd);
            TitleText = Color.FromArgb(0x1a, 0x1a, 0x1a);
            DescText = Color.FromArgb(0x99, 0x99, 0x99);
            CardBg = Color.White;
            CardBorder = Color.FromArgb(0xe0, 0xe0, 0xe0);
            BtnBg = Color.White;
            BtnBorder = Color.FromArgb(0xcc, 0xcc, 0xcc);
            BtnText = Color.FromArgb(0x33, 0x33, 0x33);
            MutedText = Color.FromArgb(0x88, 0x88, 0x88);
            LightMutedText = Color.FromArgb(0x99, 0x99, 0x99);
        }
    }
}
