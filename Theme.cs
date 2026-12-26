using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace DupNameFinder;

/// <summary>앱 전체 색상 / 공통 그리기 도우미</summary>
internal static class Theme
{
    public const string FontName = "맑은 고딕";

    public static readonly Color Bg = Color.FromArgb(0xF4, 0xF6, 0xF9);
    public static readonly Color Surface = Color.White;
    public static readonly Color Border = Color.FromArgb(0xE3, 0xE7, 0xED);
    public static readonly Color BorderStrong = Color.FromArgb(0xCF, 0xD5, 0xDE);
    public static readonly Color Text = Color.FromArgb(0x1F, 0x29, 0x37);
    public static readonly Color Muted = Color.FromArgb(0x6B, 0x72, 0x80);
    public static readonly Color Disabled = Color.FromArgb(0xA8, 0xAE, 0xB8);
    public static readonly Color DisabledFill = Color.FromArgb(0xF3, 0xF4, 0xF6);
    public static readonly Color Accent = Color.FromArgb(0x25, 0x63, 0xEB);
    public static readonly Color AccentHover = Color.FromArgb(0x1D, 0x4E, 0xD8);
    public static readonly Color AccentPressed = Color.FromArgb(0x1E, 0x40, 0xAF);
    public static readonly Color AccentSoft = Color.FromArgb(0xE8, 0xEF, 0xFE);
    public static readonly Color Hover = Color.FromArgb(0xE9, 0xEC, 0xF1);
    public static readonly Color Pressed = Color.FromArgb(0xDD, 0xE2, 0xE9);
    public static readonly Color Danger = Color.FromArgb(0xDC, 0x26, 0x26);

    public static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 1) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static float Scale(Control c) => c.DeviceDpi / 96f;
}

/// <summary>Windows 10/11 기본 아이콘 글꼴(Segoe Fluent Icons / Segoe MDL2 Assets)로 아이콘을 그린다.</summary>
internal static class Glyphs
{
    public const char Search = '';
    public const char Folder = '';
    public const char FolderOpen = '';
    public const char Delete = '';
    public const char MultiSelect = '';
    public const char Rename = '';
    public const char Copy = '';
    public const char OpenFile = '';
    public const char Info = '';
    public const char Cancel = '';
    public const char CheckMark = '';
    public const char Error = '';

    public static readonly string FontName = FindFont();

    private static string FindFont()
    {
        try
        {
            using var fonts = new InstalledFontCollection();
            var names = new HashSet<string>(fonts.Families.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
            foreach (string n in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
                if (names.Contains(n)) return n;
        }
        catch { /* 무시 */ }
        return null;
    }

    /// <summary>아이콘 글꼴이 없으면(구형 Windows) null → 텍스트만 표시</summary>
    public static Bitmap Make(char glyph, Color color, int size)
    {
        if (FontName == null || size <= 0) return null;
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        Draw(g, glyph, color, new RectangleF(0, 0, size, size), size * 0.85f);
        return bmp;
    }

    public static void Draw(Graphics g, char glyph, Color color, RectangleF rect, float pixelSize)
    {
        if (FontName == null) return;
        TextRenderingHint old = g.TextRenderingHint;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var font = new Font(FontName, pixelSize, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(color);
        using var sf = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center
        };
        g.DrawString(glyph.ToString(), font, brush, rect, sf);
        g.TextRenderingHint = old;
    }
}

/// <summary>상단 제목 영역</summary>
internal sealed class HeaderPanel : Control
{
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";

    public HeaderPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Surface;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = Theme.Scale(this);

        float pad = 20 * s, box = 38 * s;
        var r = new RectangleF(pad, (Height - box) / 2f, box, box);
        using (GraphicsPath path = Theme.RoundRect(r, 9 * s))
        using (var b = new LinearGradientBrush(r, Color.FromArgb(0x3B, 0x82, 0xF6), Theme.AccentPressed, 45f))
            g.FillPath(b, path);
        Glyphs.Draw(g, Glyphs.Search, Color.White, r, 19 * s);

        using var titleFont = new Font(Theme.FontName, 13.5f, FontStyle.Bold);
        using var subFont = new Font(Theme.FontName, 9f);
        Size th = TextRenderer.MeasureText(g, Title, titleFont);
        Size sh = TextRenderer.MeasureText(g, Subtitle, subFont);
        int tx = (int)(pad + box + 14 * s);
        int ty = (Height - th.Height - sh.Height) / 2;
        TextRenderer.DrawText(g, Title, titleFont, new Point(tx, ty), Theme.Text, BackColor);
        TextRenderer.DrawText(g, Subtitle, subFont, new Point(tx, ty + th.Height), Theme.Muted, BackColor);

        using var pen = new Pen(Theme.Border);
        g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
    }
}

/// <summary>둥근 모서리 흰색 카드</summary>
internal sealed class CardPanel : Panel
{
    public CardPanel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Surface;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using GraphicsPath path = Theme.RoundRect(r, 10 * Theme.Scale(this));
        using (var b = new SolidBrush(Theme.Surface)) g.FillPath(b, path);
        using (var p = new Pen(Theme.Border)) g.DrawPath(p, path);
    }
}

/// <summary>둥근 모서리 버튼 (Primary = 파란색 강조 버튼)</summary>
internal sealed class RoundButton : Button
{
    private bool _primary, _hover, _down;

    public bool Primary
    {
        get => _primary;
        set { _primary = value; Invalidate(); }
    }

    public RoundButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _down = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Surface);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Color fill, border, fore;
        if (!Enabled) { fill = Theme.DisabledFill; border = Theme.Border; fore = Theme.Disabled; }
        else if (_primary)
        {
            fill = _down ? Theme.AccentPressed : _hover ? Theme.AccentHover : Theme.Accent;
            border = fill;
            fore = Color.White;
        }
        else
        {
            fill = _down ? Theme.Pressed : _hover ? Theme.Hover : Theme.Surface;
            border = Focused ? Theme.Accent : Theme.BorderStrong;
            fore = Theme.Text;
        }

        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (GraphicsPath path = Theme.RoundRect(r, Math.Max(4f, Height * 0.2f)))
        {
            using (var b = new SolidBrush(fill)) g.FillPath(b, path);
            using (var p = new Pen(border)) g.DrawPath(p, path);
        }

        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        Size ts = TextRenderer.MeasureText(g, Text, Font, Size.Empty, flags);
        int imgW = Image?.Width ?? 0;
        int gap = Image != null && Text.Length > 0 ? (int)(7 * Theme.Scale(this)) : 0;
        int x = (Width - (imgW + gap + ts.Width)) / 2;

        if (Image != null)
        {
            int iy = (Height - Image.Height) / 2;
            if (Enabled) g.DrawImage(Image, x, iy, Image.Width, Image.Height);
            else ControlPaint.DrawImageDisabled(g, Image, x, iy, fill);
        }
        TextRenderer.DrawText(g, Text, Font, new Rectangle(x + imgW + gap, 0, ts.Width + 2, Height),
            fore, fill, flags | TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
    }
}

/// <summary>둥근 테두리 입력창 (포커스 시 파란 테두리)</summary>
internal sealed class InputBox : Panel
{
    public TextBox Box { get; } = new() { BorderStyle = BorderStyle.None, BackColor = Color.White };

    public InputBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Color.White;
        Cursor = Cursors.IBeam;
        Box.ForeColor = Theme.Text;
        Controls.Add(Box);
        Box.GotFocus += (_, _) => Invalidate();
        Box.LostFocus += (_, _) => Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int padX = (int)(11 * Theme.Scale(this));
        Box.SetBounds(padX, (Height - Box.Height) / 2, Math.Max(0, Width - padX * 2), Box.Height);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Box.Focus();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Box.BackColor = Enabled ? Color.White : Theme.DisabledFill;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Surface);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool focused = Box.Focused;
        var r = new RectangleF(0.75f, 0.75f, Width - 2f, Height - 2f);
        using GraphicsPath path = Theme.RoundRect(r, Math.Max(4f, Height * 0.2f));
        using (var b = new SolidBrush(Enabled ? Color.White : Theme.DisabledFill)) g.FillPath(b, path);
        using (var p = new Pen(focused ? Theme.Accent : Theme.BorderStrong, focused ? 1.6f : 1f)) g.DrawPath(p, path);
    }
}

/// <summary>결과가 없을 때 목록 대신 보여주는 안내 화면</summary>
internal sealed class EmptyState : Control
{
    private char _glyph = Glyphs.Search;
    private string _title = "", _message = "";

    public EmptyState()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Surface;
    }

    public void Set(char glyph, string title, string message)
    {
        _glyph = glyph;
        _title = title ?? "";
        _message = message ?? "";
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = Theme.Scale(this);

        float d = 76 * s;
        float cy = Height / 2f - 46 * s;
        var circle = new RectangleF((Width - d) / 2f, cy - d / 2f, d, d);
        using (var b = new SolidBrush(Theme.AccentSoft)) g.FillEllipse(b, circle);
        Glyphs.Draw(g, _glyph, Theme.Accent, circle, 32 * s);

        using var titleFont = new Font(Theme.FontName, 12f, FontStyle.Bold);
        using var msgFont = new Font(Theme.FontName, 9.5f);
        int y = (int)(circle.Bottom + 16 * s);
        int th = TextRenderer.MeasureText(g, "가", titleFont).Height;
        TextRenderer.DrawText(g, _title, titleFont, new Rectangle(0, y, Width, th), Theme.Text, BackColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, _message, msgFont, new Rectangle((int)(24 * s), y + th + (int)(4 * s), Width - (int)(48 * s), Height),
            Theme.Muted, BackColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
    }
}

/// <summary>툴바·상태바·우클릭 메뉴를 평면적인 모던 스타일로 그린다.</summary>
internal sealed class ModernRenderer : ToolStripProfessionalRenderer
{
    public ModernRenderer() : base(new ModernColorTable()) { RoundedEdges = false; }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        if (e.ToolStrip is ToolStripDropDown) { base.OnRenderToolStripBackground(e); return; }
        using var b = new SolidBrush(e.ToolStrip.BackColor);
        e.Graphics.FillRectangle(b, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        if (e.ToolStrip is ToolStripDropDown) { base.OnRenderToolStripBorder(e); return; }
        if (e.ToolStrip is StatusStrip)
        {
            using var p = new Pen(Theme.Border);
            e.Graphics.DrawLine(p, 0, 0, e.ToolStrip.Width, 0);
        }
    }

    protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e) => DrawItemBackground(e);
    protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e) => DrawItemBackground(e);

    private static void DrawItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Enabled || (!e.Item.Selected && !e.Item.Pressed)) return;
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 1.5f, e.Item.Width - 1.5f, e.Item.Height - 3f);
        using GraphicsPath path = Theme.RoundRect(r, 6 * Theme.Scale(e.ToolStrip));
        using var b = new SolidBrush(e.Item.Pressed ? Theme.Pressed : Theme.Hover);
        g.FillPath(b, path);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        if (!e.Item.Enabled) e.TextColor = Theme.Disabled;
        else if (e.ToolStrip is StatusStrip) e.TextColor = Theme.Muted;
        else if (e.Item.Tag as string == "danger") e.TextColor = Theme.Danger;
        else if (e.Item is ToolStripLabel && e.ToolStrip is not ToolStripDropDown) e.TextColor = Theme.Muted;
        else e.TextColor = Theme.Text;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        if (e.ToolStrip is ToolStripDropDown || !e.Vertical) { base.OnRenderSeparator(e); return; }
        int x = e.Item.Width / 2, pad = e.Item.Height / 4;
        using var p = new Pen(Theme.BorderStrong);
        e.Graphics.DrawLine(p, x, pad, x, e.Item.Height - pad);
    }
}

internal sealed class ModernColorTable : ProfessionalColorTable
{
    public override Color ToolStripBorder => Theme.Border;
    public override Color MenuBorder => Theme.BorderStrong;
    public override Color MenuItemBorder => Theme.AccentSoft;
    public override Color MenuItemSelected => Theme.AccentSoft;
    public override Color MenuItemSelectedGradientBegin => Theme.AccentSoft;
    public override Color MenuItemSelectedGradientEnd => Theme.AccentSoft;
    public override Color MenuItemPressedGradientBegin => Theme.Pressed;
    public override Color MenuItemPressedGradientMiddle => Theme.Pressed;
    public override Color MenuItemPressedGradientEnd => Theme.Pressed;
    public override Color ToolStripDropDownBackground => Color.White;
    public override Color ImageMarginGradientBegin => Color.White;
    public override Color ImageMarginGradientMiddle => Color.White;
    public override Color ImageMarginGradientEnd => Color.White;
    public override Color SeparatorDark => Theme.Border;
    public override Color SeparatorLight => Color.White;
    public override Color StatusStripGradientBegin => Color.White;
    public override Color StatusStripGradientEnd => Color.White;
    public override Color ToolStripGradientBegin => Theme.Bg;
    public override Color ToolStripGradientMiddle => Theme.Bg;
    public override Color ToolStripGradientEnd => Theme.Bg;
}
