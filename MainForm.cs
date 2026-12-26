using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text;

namespace DupNameFinder;

internal sealed record FileEntry(
    string FullPath, string Folder, string Name, long Size,
    DateTime Modified, DateTime Created, string TypeName, int Group, string Key);

public sealed class MainForm : Form
{
    // 세트 구분용 옅은 색 (인접 세트끼리 겹치지 않게 순환)
    private static readonly Color[] Palette =
    {
        Color.FromArgb(0xFE, 0xF6, 0xD8), // 연노랑
        Color.FromArgb(0xE2, 0xED, 0xFD), // 연파랑
        Color.FromArgb(0xE0, 0xF5, 0xE6), // 연초록
        Color.FromArgb(0xFD, 0xE9, 0xF1), // 연분홍
        Color.FromArgb(0xEE, 0xEA, 0xFD), // 연보라
        Color.FromArgb(0xDC, 0xF4, 0xF6), // 하늘
        Color.FromArgb(0xFE, 0xEC, 0xDD), // 살구
        Color.FromArgb(0xEF, 0xF1, 0xF4), // 연회색
    };

    private static readonly string[] ColumnTitles = { "이름", "폴더", "수정한 날짜", "유형", "크기", "만든 날짜", "세트" };

    private readonly HeaderPanel _header = new()
    {
        Title = "동일 파일 검색",
        Subtitle = "하위 폴더까지 뒤져서, 이름이 같은 파일 또는 크기가 완전히 같은 파일을 세트로 묶어 보여줍니다"
    };
    private readonly InputBox _inFolder = new();
    private readonly InputBox _inExclude = new();
    private readonly InputBox _inExcludeExt = new();
    private TextBox _txtFolder => _inFolder.Box;
    private TextBox _txtExclude => _inExclude.Box;
    private TextBox _txtExcludeExt => _inExcludeExt.Box;
    private readonly RoundButton _btnBrowse = new() { Text = "찾아보기" };
    private readonly RoundButton _btnSearch = new() { Text = "검색", Primary = true };
    private readonly RadioButton _rbName = new() { Text = "파일명이 같은 파일", AutoSize = true, Checked = true };
    private readonly RadioButton _rbSize = new() { Text = "파일 크기가 같은 파일", AutoSize = true };
    private readonly CheckBox _chkCase = new() { Text = "대소문자 구분", AutoSize = true };
    private readonly CheckBox _chkHidden = new() { Text = "숨김/시스템 파일 포함", AutoSize = true };

    private readonly DoubleBufferedListView _list = new();
    private readonly EmptyState _empty = new();
    private readonly ImageList _icons = new() { ColorDepth = ColorDepth.Depth32Bit };

    private readonly ToolStrip _tool = new() { GripStyle = ToolStripGripStyle.Hidden };
    private ToolStripButton _tbDelete, _tbDeletePerm, _tbOpenFolder;
    private readonly ToolStripLabel _lblResult = new() { Alignment = ToolStripItemAlignment.Right };

    private readonly StatusStrip _status = new();
    private readonly ToolStripProgressBar _progress = new()
    {
        Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 30, Visible = false
    };
    private readonly ToolStripStatusLabel _lblStatus = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripStatusLabel _lblSelection = new();
    private readonly System.Windows.Forms.Timer _selTimer = new() { Interval = 80 };

    private readonly ShellInfoCache _shell;
    private readonly float _s;     // DPI 배율
    private readonly int _gs;      // 툴바 아이콘 크기
    private Bitmap _imgSearch, _imgCancel;
    private CancellationTokenSource _cts;
    private string _lastScanInfo = "";
    private int _sortColumn = -1;
    private bool _sortAsc = true;

    public MainForm()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        _s = DeviceDpi / 96f;
        _gs = (int)Math.Round(16 * _s);

        Text = "동일 파일 검색";
        Font = new Font(Theme.FontName, 9.75F);
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        ClientSize = new Size(1180, 740);
        MinimumSize = new Size(900, 520);
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = true;
        Icon = MakeAppIcon() ?? Icon;

        ToolStripManager.Renderer = new ModernRenderer();

        // 아이콘 위아래에 여백을 둬서 행 높이를 넉넉하게
        int iconSize = SystemInformation.SmallIconSize.Height;
        _icons.ImageSize = new Size(iconSize, iconSize + (int)(10 * _s));
        _shell = new ShellInfoCache(_icons);

        BuildLayout();
        WireEvents();
        ResumeLayout(false);
        PerformLayout();

        UpdateSelectionInfo();
        ShowEmpty(Glyphs.Search, "검색할 폴더를 선택하세요",
            "폴더 경로를 입력하거나 [찾아보기]를 누르세요. 폴더를 이 창에 끌어다 놓아도 됩니다.");
        _lblStatus.Text = "준비";
        LoadSettings();
    }

    // ───────────────────────────── 설정 저장/불러오기 ─────────────────────────────

    private void LoadSettings()
    {
        AppSettings st = AppSettings.Load();
        _txtFolder.Text = st.Folder ?? "";
        _txtExclude.Text = st.ExcludeText ?? "";
        _txtExcludeExt.Text = st.ExcludeExtensions ?? "";
        _chkCase.Checked = st.CaseSensitive;
        if (st.BySize) _rbSize.Checked = true; else _rbName.Checked = true;
        UpdateInputStates(false);
        _chkHidden.Checked = st.IncludeHidden;
    }

    private void SaveSettings() => new AppSettings
    {
        Folder = _txtFolder.Text.Trim(),
        ExcludeText = _txtExclude.Text,
        ExcludeExtensions = _txtExcludeExt.Text,
        CaseSensitive = _chkCase.Checked,
        BySize = _rbSize.Checked,
        IncludeHidden = _chkHidden.Checked
    }.Save();

    // ───────────────────────────── 화면 구성 ─────────────────────────────

    private int S(int v) => (int)Math.Round(v * _s);

    private void BuildLayout()
    {
        // ① 헤더
        _header.Dock = DockStyle.Top;
        _header.Height = 70;

        // ② 검색 카드
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 7,
            BackColor = Theme.Surface,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 128));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 44)); // 0 검색 폴더
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 34)); // 1 검색 기준
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 44)); // 2 제외 문자열
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 24)); // 3   └ 설명
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 44)); // 4 제외 확장자
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 24)); // 5   └ 설명
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 30)); // 6 옵션

        _txtFolder.PlaceholderText = "검색할 폴더 경로";
        _txtExclude.PlaceholderText = "예: (temp);_backup; - 복사본";
        _txtExcludeExt.PlaceholderText = "예: srt; smi; ass";
        _inFolder.Dock = _inExclude.Dock = _inExcludeExt.Dock = DockStyle.Fill;
        _inFolder.Margin = _inExclude.Margin = _inExcludeExt.Margin = new Padding(0, 5, 10, 5);

        _btnBrowse.Dock = _btnSearch.Dock = DockStyle.Fill;
        _btnBrowse.Margin = _btnSearch.Margin = new Padding(0, 5, 0, 5);
        _btnBrowse.Image = Glyphs.Make(Glyphs.Folder, Theme.Text, _gs);
        _imgSearch = Glyphs.Make(Glyphs.Search, Color.White, _gs);
        _imgCancel = Glyphs.Make(Glyphs.Cancel, Theme.Text, _gs);
        _btnSearch.Image = _imgSearch;

        foreach (CheckBox c in new[] { _chkCase, _chkHidden })
        {
            c.BackColor = Theme.Surface;
            c.ForeColor = Theme.Text;
            c.Margin = new Padding(0, 4, 22, 0);
            c.Cursor = Cursors.Hand;
        }
        var opts = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0), BackColor = Theme.Surface
        };
        opts.Controls.Add(_chkCase);
        opts.Controls.Add(_chkHidden);

        // 검색 기준 (파일명 / 파일 크기)
        foreach (RadioButton rb in new[] { _rbName, _rbSize })
        {
            rb.BackColor = Theme.Surface;
            rb.ForeColor = Theme.Text;
            rb.Margin = new Padding(0, 6, 22, 0);
            rb.Cursor = Cursors.Hand;
            rb.CheckedChanged += (_, _) => UpdateInputStates(_cts != null);
        }
        var modeNote = new Label
        {
            Text = "※ 크기 기준일 때는 제외 문자열·제외 확장자·대소문자 옵션을 쓰지 않습니다 (0바이트 파일 제외)",
            AutoSize = true,
            ForeColor = Theme.Muted,
            BackColor = Theme.Surface,
            Font = new Font(Theme.FontName, 8.75F),
            Margin = new Padding(0, 8, 0, 0)
        };
        var modes = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0), BackColor = Theme.Surface
        };
        modes.Controls.Add(_rbName);
        modes.Controls.Add(_rbSize);
        modes.Controls.Add(modeNote);

        grid.Controls.Add(MakeLabel("검색 폴더"), 0, 0);
        grid.Controls.Add(_inFolder, 1, 0);
        grid.Controls.Add(_btnBrowse, 2, 0);
        grid.Controls.Add(MakeLabel("검색 기준"), 0, 1);
        grid.Controls.Add(modes, 1, 1);
        grid.SetColumnSpan(modes, 2);
        grid.Controls.Add(MakeLabel("제외 문자열"), 0, 2);
        grid.Controls.Add(_inExclude, 1, 2);
        grid.Controls.Add(_btnSearch, 2, 2);
        AddHint(grid, 3, ExcludeTextHint);
        grid.Controls.Add(MakeLabel("제외 확장자"), 0, 4);
        grid.Controls.Add(_inExcludeExt, 1, 4);
        AddHint(grid, 5, ExcludeExtHint);
        grid.Controls.Add(MakeLabel("옵션"), 0, 6);
        grid.Controls.Add(opts, 1, 6);

        // 입력창에 마우스를 올리면 자세한 설명
        var tip = new ToolTip { AutoPopDelay = 15000, InitialDelay = 400 };
        tip.SetToolTip(_txtExclude, ExcludeTextTooltip);
        tip.SetToolTip(_inExclude, ExcludeTextTooltip);
        tip.SetToolTip(_txtExcludeExt, ExcludeExtTooltip);
        tip.SetToolTip(_inExcludeExt, ExcludeExtTooltip);

        var searchCard = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(20, 12, 20, 10) };
        searchCard.Controls.Add(grid);
        var searchHost = new Panel { Dock = DockStyle.Top, Height = 16 + 12 + 244 + 10, Padding = new Padding(16, 16, 16, 0), BackColor = Theme.Bg };
        searchHost.Controls.Add(searchCard);

        // ③ 툴바
        _tbDelete = ToolButton("휴지통으로 삭제", Glyphs.Delete, Theme.Text, "Del", () => DeleteSelected(false));
        _tbDeletePerm = ToolButton("영구 삭제", Glyphs.Delete, Theme.Danger, "Shift+Del", () => DeleteSelected(true));
        _tbDeletePerm.Tag = "danger";
        _tbOpenFolder = ToolButton("파일 위치 열기", Glyphs.FolderOpen, Theme.Text, null, OpenContainingFolder);

        var autoSel = new ToolStripDropDownButton("자동 선택", Glyphs.Make(Glyphs.MultiSelect, Theme.Text, _gs))
        {
            ImageScaling = ToolStripItemImageScaling.None,
            Padding = new Padding(S(6), S(4), S(6), S(4)),
            ToolTipText = "세트마다 하나만 남기고 나머지를 한 번에 선택"
        };
        autoSel.DropDown.ImageScalingSize = new Size(_gs, _gs);
        autoSel.DropDownItems.Add("각 세트에서 최신 파일만 남기고 선택", null,
            (_, _) => AutoSelect(g => g.OrderByDescending(i => E(i).Modified).First()));
        autoSel.DropDownItems.Add("각 세트에서 가장 오래된 파일만 남기고 선택", null,
            (_, _) => AutoSelect(g => g.OrderBy(i => E(i).Modified).First()));
        autoSel.DropDownItems.Add("각 세트에서 가장 큰 파일만 남기고 선택", null,
            (_, _) => AutoSelect(g => g.OrderByDescending(i => E(i).Size).First()));
        autoSel.DropDownItems.Add(new ToolStripSeparator());
        autoSel.DropDownItems.Add("모두 선택 (Ctrl+A)", null, (_, _) => SelectAll(true));
        autoSel.DropDownItems.Add("선택 해제", null, (_, _) => SelectAll(false));

        _lblResult.ForeColor = Theme.Muted;
        _tool.Dock = DockStyle.Fill;
        _tool.BackColor = Theme.Bg;
        _tool.Padding = new Padding(0);
        _tool.ImageScalingSize = new Size(_gs, _gs);
        _tool.Items.AddRange(new ToolStripItem[]
        {
            _tbDelete, _tbDeletePerm, new ToolStripSeparator(), autoSel, new ToolStripSeparator(), _tbOpenFolder, _lblResult
        });
        var toolHost = new Panel { Dock = DockStyle.Top, Height = 48, Padding = new Padding(12, 10, 18, 2), BackColor = Theme.Bg };
        toolHost.Controls.Add(_tool);

        // ④ 결과 목록 카드
        _list.Dock = DockStyle.Fill;
        _list.BorderStyle = BorderStyle.None;
        _list.BackColor = Theme.Surface;
        _list.ForeColor = Theme.Text;
        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.HideSelection = false;
        _list.MultiSelect = true;
        _list.AllowColumnReorder = true;
        _list.ShowItemToolTips = true;
        _list.ShowGroups = true;
        _list.LabelEdit = true; // 선택된 파일을 한 번 더 클릭하면 이름 편집
        _list.AllowDrop = true; // 다른 파일 위로 끌어다 놓으면 그 파일의 폴더로 이동
        _list.SmallImageList = _icons;
        _list.Columns.Add(ColumnTitles[0], S(280));
        _list.Columns.Add(ColumnTitles[1], S(380));
        _list.Columns.Add(ColumnTitles[2], S(150));
        _list.Columns.Add(ColumnTitles[3], S(140));
        _list.Columns.Add(ColumnTitles[4], S(90), HorizontalAlignment.Right);
        _list.Columns.Add(ColumnTitles[5], S(150));
        _list.Columns.Add(ColumnTitles[6], S(180));
        _list.ContextMenuStrip = BuildContextMenu();
        _empty.Dock = DockStyle.Fill;

        var listCard = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(6, 6, 6, 8) };
        listCard.Controls.Add(_list);
        listCard.Controls.Add(_empty);
        var listHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 4, 16, 14), BackColor = Theme.Bg };
        listHost.Controls.Add(listCard);

        // ⑤ 상태바
        _status.RenderMode = ToolStripRenderMode.ManagerRenderMode;
        _status.SizingGrip = false;
        _status.BackColor = Theme.Surface;
        _status.Padding = new Padding(14, 3, 14, 3); // 컨트롤 Padding은 폼 자동 배율이 적용됨
        _progress.Size = new Size(S(110), S(12));
        _progress.Margin = new Padding(0, S(3), S(10), S(3));
        _status.Items.AddRange(new ToolStripItem[] { _progress, _lblStatus, _lblSelection });

        // Dock 순서: Fill 컨트롤을 먼저 추가
        Controls.Add(listHost);
        Controls.Add(toolHost);
        Controls.Add(searchHost);
        Controls.Add(_header);
        Controls.Add(_status);

        AcceptButton = _btnSearch;
    }

    private ToolStripButton ToolButton(string text, char glyph, Color color, string shortcut, Action click) =>
        new(text, Glyphs.Make(glyph, color, _gs), (_, _) => click())
        {
            ImageScaling = ToolStripItemImageScaling.None,
            Padding = new Padding(S(6), S(4), S(6), S(4)),
            Margin = new Padding(0, 0, S(2), 0),
            ToolTipText = shortcut == null ? text : $"{text} ({shortcut})"
        };

    private const string ExcludeTextHint =
        "파일명에서 이 문자열을 지운 뒤 비교합니다.  예) (temp) → filename(temp).txt 와 filename.txt 를 같은 파일로 봅니다.  여러 개는 ; 로 구분";
    private const string ExcludeExtHint =
        "이 확장자의 파일은 검색 결과에 표시하지 않습니다.  예) srt → *.srt 파일 제외.  여러 개는 ; 로 구분";

    private const string ExcludeTextTooltip =
        "제외 문자열\n\n" +
        "확장자를 뺀 파일명에서 입력한 문자열을 지운 뒤 이름을 비교합니다.\n" +
        "지우고 남은 앞뒤 공백은 자동으로 정리됩니다.\n\n" +
        "예) 제외 문자열: (temp)\n" +
        "    filename.txt\n" +
        "    filename(temp).txt   → 둘 다 'filename' 으로 보고 같은 세트로 표시\n\n" +
        "여러 개는 세미콜론(;)으로 구분합니다.  예) (temp);_backup; - 복사본";

    private const string ExcludeExtTooltip =
        "제외 확장자\n\n" +
        "입력한 확장자의 파일은 검색 결과에 표시하지 않습니다.\n" +
        "세트를 만들기 전에 빼기 때문에, 제외하고 남은 파일이 1개뿐이면 그 세트도 나오지 않습니다.\n\n" +
        "예) 제외 확장자: srt\n" +
        "    movie.mp4, movie.srt   → srt를 빼면 mp4 하나만 남으므로 표시 안 함\n\n" +
        "여러 개는 ; , 또는 띄어쓰기로 구분합니다.  srt / .srt / *.srt 모두 같은 뜻입니다.";

    /// <summary>입력창 아래에 작은 회색 설명 줄</summary>
    private static void AddHint(TableLayoutPanel grid, int row, string text)
    {
        var hint = new Label
        {
            Text = text,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.TopLeft,
            AutoEllipsis = true,
            ForeColor = Theme.Muted,
            BackColor = Theme.Surface,
            Font = new Font(Theme.FontName, 8.75F),
            Margin = new Padding(4, 0, 0, 0)
        };
        grid.Controls.Add(hint, 1, row);
        grid.SetColumnSpan(hint, 2);
    }

    private static Label MakeLabel(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = Theme.Muted,
        BackColor = Theme.Surface,
        Margin = new Padding(0)
    };

    private static Icon MakeAppIcon()
    {
        try
        {
            using var bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using GraphicsPath path = Theme.RoundRect(new RectangleF(1, 1, 30, 30), 7);
                using var b = new SolidBrush(Theme.Accent);
                g.FillPath(b, path);
                Glyphs.Draw(g, Glyphs.Search, Color.White, new RectangleF(0, 0, 32, 32), 17);
            }
            return Icon.FromHandle(bmp.GetHicon());
        }
        catch
        {
            return null;
        }
    }

    /// <summary>목록 대신 안내 화면 표시</summary>
    private void ShowEmpty(char glyph, string title, string message)
    {
        _empty.Set(glyph, title, message);
        _empty.Visible = true;
        _list.Visible = false;
    }

    private void HideEmpty()
    {
        _list.Visible = true;
        _empty.Visible = false;
    }

    private ContextMenuStrip BuildContextMenu()
    {
        var menu = new ContextMenuStrip { ImageScalingSize = new Size(_gs, _gs) };
        Image G(char c, Color? color = null) => Glyphs.Make(c, color ?? Theme.Text, _gs);

        var open = new ToolStripMenuItem("열기", G(Glyphs.OpenFile), (_, _) => OpenSelected()) { ShortcutKeyDisplayString = "Enter" };
        open.Font = new Font(open.Font, FontStyle.Bold);
        var folder = new ToolStripMenuItem("파일 위치 열기", G(Glyphs.FolderOpen), (_, _) => OpenContainingFolder());
        var copy = new ToolStripMenuItem("경로 복사", G(Glyphs.Copy), (_, _) => CopyPaths()) { ShortcutKeyDisplayString = "Ctrl+C" };
        var rename = new ToolStripMenuItem("이름 바꾸기", G(Glyphs.Rename), (_, _) => BeginRename()) { ShortcutKeyDisplayString = "F2" };
        var del = new ToolStripMenuItem("휴지통으로 삭제", G(Glyphs.Delete), (_, _) => DeleteSelected(false)) { ShortcutKeyDisplayString = "Del" };
        var delPerm = new ToolStripMenuItem("영구 삭제", G(Glyphs.Delete, Theme.Danger), (_, _) => DeleteSelected(true))
        {
            ShortcutKeyDisplayString = "Shift+Del",
            Tag = "danger"
        };
        var props = new ToolStripMenuItem("속성", G(Glyphs.Info), (_, _) => ShowProperties());

        foreach (ToolStripMenuItem mi in new[] { open, folder, copy, rename, del, delPerm, props })
            mi.ImageScaling = ToolStripItemImageScaling.None;

        menu.Items.AddRange(new ToolStripItem[]
        {
            open, folder, copy, rename, new ToolStripSeparator(), del, delPerm, new ToolStripSeparator(), props
        });
        menu.Opening += (_, e) =>
        {
            int n = _list.SelectedItems.Count;
            if (n == 0) { e.Cancel = true; return; }
            rename.Enabled = n == 1;
        };
        return menu;
    }

    private void WireEvents()
    {
        _btnBrowse.Click += (_, _) => BrowseFolder();
        _btnSearch.Click += async (_, _) => await SearchAsync();

        _list.MouseDoubleClick += OnListMouseDoubleClick;         // 더블클릭 → 실행
        _list.ItemDrag += OnListItemDrag;                         // 끌어서 이동
        _list.DragEnter += OnListDragOver;
        _list.DragOver += OnListDragOver;
        _list.DragLeave += (_, _) => { SetDropTarget(null); if (_dragItems != null) _lblStatus.Text = _lastScanInfo; };
        _list.DragDrop += OnListDragDrop;
        _list.BeforeLabelEdit += OnBeforeLabelEdit;               // 한 번 더 클릭 / F2 → 이름 바꾸기
        _list.AfterLabelEdit += OnAfterLabelEdit;
        _list.ColumnClick += OnColumnClick;
        _list.KeyDown += OnListKeyDown;
        _list.SelectedIndexChanged += (_, _) => { _selTimer.Stop(); _selTimer.Start(); };
        _selTimer.Tick += (_, _) => { _selTimer.Stop(); UpdateSelectionInfo(); };

        DragEnter += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] p && p.Length > 0 && Directory.Exists(p[0]))
                e.Effect = DragDropEffects.Copy;
        };
        DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] p && p.Length > 0 && Directory.Exists(p[0]))
                _txtFolder.Text = p[0];
        };

        FormClosing += (_, _) =>
        {
            _cts?.Cancel();
            SaveSettings();
        };

        // F5는 목록이 비어 있을 때도 동작하도록 폼에서 처리
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.F5 && _cts == null)
            {
                _ = SearchAsync();
                e.Handled = e.SuppressKeyPress = true;
            }
        };
    }

    // ───────────────────────────── 검색 ─────────────────────────────

    private void BrowseFolder()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "검색할 폴더를 선택하세요",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false
        };
        if (Directory.Exists(_txtFolder.Text.Trim())) dlg.SelectedPath = _txtFolder.Text.Trim();
        if (dlg.ShowDialog(this) == DialogResult.OK) _txtFolder.Text = dlg.SelectedPath;
    }

    private async Task SearchAsync()
    {
        if (_cts != null) { _cts.Cancel(); return; } // 검색 중이면 취소 버튼 역할

        string root = _txtFolder.Text.Trim().Trim('"');
        if (root.Length == 0) { BrowseFolder(); root = _txtFolder.Text.Trim(); if (root.Length == 0) return; }
        if (!Directory.Exists(root))
        {
            MessageBox.Show(this, "폴더를 찾을 수 없습니다.\n" + root, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        string[] excludes = DuplicateScanner.ParseExcludes(_txtExclude.Text);
        string[] excludedExts = DuplicateScanner.ParseExtensions(_txtExcludeExt.Text);
        SaveSettings();
        bool caseSensitive = _chkCase.Checked;
        SearchMode mode = _rbSize.Checked ? SearchMode.Size : SearchMode.Name;
        bool includeHidden = _chkHidden.Checked;

        _cts = new CancellationTokenSource();
        CancellationToken token = _cts.Token;
        SetSearching(true);
        _list.Items.Clear();
        // 그룹은 지우지 않는다: .NET 8 ListView는 제거된 그룹을 포커스 그룹으로 계속 참조해서
        // 목록이 포커스를 받을 때 InvalidOperationException이 난다. 그룹은 재사용하고, 항목이 없는 그룹은 화면에 안 보인다.
        _list.ListViewItemSorter = null;
        _sortColumn = -1;
        UpdateSortGlyphs();
        UpdateSelectionInfo();
        _lblResult.Text = "";
        ShowEmpty(Glyphs.Search, "검색 중...", root);

        var progress = new Progress<ScanProgress>(p =>
        {
            if (_cts != null)
                _lblStatus.Text = $"검색 중...  폴더 {p.Dirs:N0}개 · 파일 {p.Files:N0}개   {p.Current}";
        });

        var sw = Stopwatch.StartNew();
        try
        {
            ScanResult result = await Task.Run(
                () => DuplicateScanner.Scan(root, mode, excludes, excludedExts, caseSensitive, includeHidden, progress, token), token);
            sw.Stop();
            _lastScanInfo = $"검사: 폴더 {result.Dirs:N0}개, 파일 {result.Files:N0}개, {sw.Elapsed.TotalSeconds:0.0}초";
            ShowResults(result);
        }
        catch (OperationCanceledException)
        {
            _lastScanInfo = "";
            _lblStatus.Text = "검색이 취소되었습니다.";
            ShowEmpty(Glyphs.Cancel, "검색이 취소되었습니다", "[검색]을 눌러 다시 시작할 수 있습니다.");
        }
        catch (Exception ex)
        {
            _lastScanInfo = "";
            _lblStatus.Text = "검색 중 오류가 발생했습니다.";
            ShowEmpty(Glyphs.Error, "검색 중 오류가 발생했습니다", ex.Message);
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            SetSearching(false);
        }
    }

    private void SetSearching(bool searching)
    {
        _btnSearch.Text = searching ? "취소" : "검색";
        _btnSearch.Image = searching ? _imgCancel : _imgSearch;
        _btnSearch.Primary = !searching;
        UpdateInputStates(searching);
        _progress.Visible = searching;
        _empty.Cursor = searching ? Cursors.AppStarting : Cursors.Default;
    }

    /// <summary>검색 중이면 모두 잠그고, 크기 기준이면 이름 관련 입력(제외 문자열·확장자·대소문자)을 잠근다.</summary>
    private void UpdateInputStates(bool searching)
    {
        bool idle = !searching;
        bool byName = _rbName.Checked;
        _inFolder.Enabled = _btnBrowse.Enabled = _chkHidden.Enabled = _rbName.Enabled = _rbSize.Enabled = idle;
        _inExclude.Enabled = _inExcludeExt.Enabled = _chkCase.Enabled = idle && byName;
    }

    private void ShowResults(ScanResult result)
    {
        // 세트마다 ListView 그룹을 만들어 세트 사이에 머리글 + 여백이 생기게 한다
        // 필요한 만큼만 그룹을 늘리고 머리글은 매번 새로 지정 (그룹 재사용)
        while (_list.Groups.Count < result.Groups.Count)
            _list.Groups.Add(new ListViewGroup());
        var items = new List<ListViewItem>(result.Groups.Sum(g => g.Files.Count));
        for (int g = 0; g < result.Groups.Count; g++)
        {
            Color color = Palette[g % Palette.Length];
            string key = result.Mode == SearchMode.Size
                ? $"{FormatBytes(result.Groups[g].Size)}  ({result.Groups[g].Size:N0} 바이트)"
                : result.Groups[g].Key;
            ListViewGroup lvGroup = _list.Groups[g];
            lvGroup.Header = $"{g + 1}. {key}";
            foreach (FileInfo f in result.Groups[g].Files)
            {
                ListViewItem item = CreateItem(f, g, key, color);
                item.Group = lvGroup;
                items.Add(item);
            }
        }

        _list.BeginUpdate();
        try
        {
            _list.Items.AddRange(items.ToArray());
        }
        finally
        {
            _list.EndUpdate();
        }

        if (result.Groups.Count == 0)
        {
            _lblResult.Text = "";
            _lblStatus.Text = _lastScanInfo;
            ShowEmpty(Glyphs.CheckMark,
                result.Mode == SearchMode.Size ? "크기가 같은 파일이 없습니다" : "파일명이 같은 파일이 없습니다",
                _lastScanInfo);
        }
        else
        {
            HideEmpty();
            UpdateSummary();
        }
    }

    private ListViewItem CreateItem(FileInfo f, int group, string key, Color color)
    {
        long size;
        DateTime modified, created;
        try { size = f.Length; modified = f.LastWriteTime; created = f.CreationTime; }
        catch { size = 0; modified = created = DateTime.MinValue; }

        var e = new FileEntry(f.FullName, f.DirectoryName ?? "", f.Name, size, modified, created,
            _shell.GetTypeName(f.FullName), group, key);

        var item = new ListViewItem(e.Name, _shell.GetIconIndex(e.FullPath))
        {
            BackColor = color,
            Tag = e,
            ToolTipText = e.FullPath
        };
        item.SubItems.Add(e.Folder);
        item.SubItems.Add(FormatDate(e.Modified));
        item.SubItems.Add(e.TypeName);
        item.SubItems.Add(FormatKb(e.Size));
        item.SubItems.Add(FormatDate(e.Created));
        item.SubItems.Add($"{group + 1}. {key}");
        return item;
    }

    // ───────────────────────────── 파일 작업 ─────────────────────────────

    private static FileEntry E(ListViewItem item) => (FileEntry)item.Tag;

    private List<ListViewItem> Selected() => _list.SelectedItems.Cast<ListViewItem>().ToList();

    private void OpenSelected() => OpenItems(Selected());

    // ───────────── 끌어서 이동 ─────────────
    // 목록의 파일을 다른 파일 위에 놓으면 그 파일이 있는 폴더로 옮긴다.
    // 탐색기 창으로 끌어다 놓는 것도 가능 (탐색기에서 이동하면 목록에서 빠진다).

    private enum ConflictChoice { Overwrite, Rename, Skip, Cancel }

    private List<ListViewItem> _dragItems;   // 지금 이 목록에서 끌고 있는 항목 (외부 드래그면 null)
    private ListViewItem _dropTarget;

    private static bool SameFolder(string a, string b) =>
        string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    private void OnListItemDrag(object sender, ItemDragEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        List<ListViewItem> items = Selected();
        if (items.Count == 0) return;

        var paths = new System.Collections.Specialized.StringCollection();
        paths.AddRange(items.Select(i => E(i).FullPath).ToArray());
        var data = new DataObject();
        data.SetFileDropList(paths);

        _dragItems = items;
        try
        {
            _list.DoDragDrop(data, DragDropEffects.Move | DragDropEffects.Copy);
        }
        finally
        {
            _dragItems = null;
            SetDropTarget(null);
        }

        // 탐색기 등 바깥으로 옮겨진 파일은 목록에서 뺀다
        var gone = items.Where(i => i.ListView != null && !File.Exists(E(i).FullPath)).ToList();
        if (gone.Count > 0)
        {
            _list.BeginUpdate();
            foreach (ListViewItem it in gone) _list.Items.Remove(it);
            _list.EndUpdate();
            UpdateSummary();
            UpdateSelectionInfo();
            _lblStatus.Text = $"{gone.Count:N0}개 파일이 다른 곳으로 옮겨져 목록에서 뺐습니다.";
        }
        else
        {
            _lblStatus.Text = _lastScanInfo;
        }
    }

    private void OnListDragOver(object sender, DragEventArgs e)
    {
        if (_dragItems == null)
        {
            // 바깥에서 폴더를 끌어오면 검색 폴더로 지정
            e.Effect = e.Data?.GetData(DataFormats.FileDrop) is string[] p && p.Length > 0 && Directory.Exists(p[0])
                ? DragDropEffects.Copy
                : DragDropEffects.None;
            return;
        }

        Point pt = _list.PointToClient(new Point(e.X, e.Y));

        // 위/아래 가장자리에 가까우면 자동 스크롤
        if (pt.Y < S(44)) NativeMethods.SendMessage(_list.Handle, NativeMethods.WM_VSCROLL, (IntPtr)0, IntPtr.Zero);
        else if (pt.Y > _list.ClientSize.Height - S(24)) NativeMethods.SendMessage(_list.Handle, NativeMethods.WM_VSCROLL, (IntPtr)1, IntPtr.Zero);

        ListViewItem target = _list.HitTest(pt).Item;
        int movable = target == null || _dragItems.Contains(target)
            ? 0
            : _dragItems.Count(i => !SameFolder(E(i).Folder, E(target).Folder));

        SetDropTarget(movable > 0 ? target : null);
        e.Effect = movable > 0 ? DragDropEffects.Move : DragDropEffects.None;
        _lblStatus.Text = movable > 0
            ? $"놓으면 {movable:N0}개 파일을 '{E(target).Folder}' 폴더로 옮깁니다."
            : "다른 폴더에 있는 파일 위에 놓으면 그 폴더로 옮깁니다.";
    }

    private void OnListDragDrop(object sender, DragEventArgs e)
    {
        if (_dragItems == null)
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] p && p.Length > 0 && Directory.Exists(p[0]))
                _txtFolder.Text = p[0];
            return;
        }

        ListViewItem target = _dropTarget;
        SetDropTarget(null);
        if (target == null) return;

        var items = _dragItems.ToList();
        string folder = E(target).Folder;
        // 드래그가 완전히 끝난 뒤에 이동 (충돌 확인 창을 띄울 수 있도록)
        BeginInvoke(new Action(() => MoveItemsTo(items, folder)));
    }

    private void SetDropTarget(ListViewItem item)
    {
        if (item == _dropTarget) return;
        if (_dropTarget?.ListView != null)
            NativeMethods.SetDropHighlight(_list.Handle, _dropTarget.Index, false);
        _dropTarget = item;
        if (item != null)
            NativeMethods.SetDropHighlight(_list.Handle, item.Index, true);
    }

    private void MoveItemsTo(List<ListViewItem> items, string targetFolder)
    {
        items = items.Where(i => i.ListView != null && !SameFolder(E(i).Folder, targetFolder)).ToList();
        if (items.Count == 0) return;
        if (!Directory.Exists(targetFolder))
        {
            MessageBox.Show(this, "대상 폴더를 찾을 수 없습니다.\n" + targetFolder, "파일 이동", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        ConflictChoice? applyToAll = null;
        var failed = new List<string>();
        var overwritten = new List<ListViewItem>();
        int moved = 0;

        Cursor = Cursors.WaitCursor;
        try
        {
            foreach (ListViewItem it in items)
            {
                FileEntry entry = E(it);
                try
                {
                    if (!File.Exists(entry.FullPath)) { failed.Add($"{entry.FullPath}  : 파일이 없습니다."); continue; }

                    string dest = Path.Combine(targetFolder, entry.Name);
                    if (Directory.Exists(dest))
                    {
                        dest = UniqueName(dest); // 같은 이름의 폴더가 있으면 이름을 바꿔서
                    }
                    else if (File.Exists(dest))
                    {
                        ConflictChoice choice;
                        if (applyToAll.HasValue)
                        {
                            choice = applyToAll.Value;
                        }
                        else
                        {
                            Cursor = Cursors.Default;
                            (choice, bool all) = AskConflict(entry, dest, items.Count > 1);
                            Cursor = Cursors.WaitCursor;
                            if (all) applyToAll = choice;
                        }

                        if (choice == ConflictChoice.Cancel) break;
                        if (choice == ConflictChoice.Skip) continue;
                        if (choice == ConflictChoice.Rename)
                        {
                            dest = UniqueName(dest);
                        }
                        else
                        {
                            // 덮어쓰기: 기존 파일은 휴지통으로 보낸 뒤 이동
                            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(dest,
                                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin,
                                Microsoft.VisualBasic.FileIO.UICancelOption.ThrowException);
                            ListViewItem existing = _list.Items.Cast<ListViewItem>()
                                .FirstOrDefault(x => string.Equals(E(x).FullPath, dest, StringComparison.OrdinalIgnoreCase));
                            if (existing != null) overwritten.Add(existing);
                        }
                    }

                    File.Move(entry.FullPath, dest);

                    string newName = Path.GetFileName(dest);
                    it.Tag = entry with { FullPath = dest, Folder = targetFolder, Name = newName };
                    it.Text = newName;
                    it.SubItems[1].Text = targetFolder;
                    it.ToolTipText = dest;
                    moved++;
                }
                catch (OperationCanceledException)
                {
                    failed.Add($"{entry.FullPath}  : 취소됨");
                }
                catch (Exception ex)
                {
                    failed.Add($"{entry.FullPath}  : {ex.Message}");
                }
            }
        }
        finally
        {
            Cursor = Cursors.Default;
        }

        if (overwritten.Count > 0)
        {
            _list.BeginUpdate();
            foreach (ListViewItem it in overwritten) if (it.ListView != null) _list.Items.Remove(it);
            _list.EndUpdate();
        }
        UpdateSummary();
        UpdateSelectionInfo();
        _lblStatus.Text = moved > 0
            ? $"{moved:N0}개 파일을 '{targetFolder}' 폴더로 옮겼습니다."
            : _lastScanInfo;

        if (failed.Count > 0)
        {
            string msg = string.Join(Environment.NewLine, failed.Take(15));
            if (failed.Count > 15) msg += $"{Environment.NewLine}... 외 {failed.Count - 15:N0}개";
            MessageBox.Show(this, $"옮기지 못한 파일이 {failed.Count:N0}개 있습니다.\n\n{msg}", "파일 이동",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    /// <summary>"name.txt" → "name (2).txt", "name (3).txt" ... 중 없는 이름</summary>
    private static string UniqueName(string path)
    {
        string dir = Path.GetDirectoryName(path) ?? "";
        string name = Path.GetFileNameWithoutExtension(path);
        string ext = Path.GetExtension(path);
        for (int n = 2; ; n++)
        {
            string candidate = Path.Combine(dir, $"{name} ({n}){ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
        }
    }

    private (ConflictChoice choice, bool applyToAll) AskConflict(FileEntry src, string dest, bool multiple)
    {
        var existing = new FileInfo(dest);
        var btnOverwrite = new TaskDialogCommandLinkButton("덮어쓰기",
            $"대상 폴더의 기존 파일은 휴지통으로 보내고 이 파일로 바꿉니다.\n기존 파일: {FormatBytes(existing.Length)}, {FormatDate(existing.LastWriteTime)}");
        var btnRename = new TaskDialogCommandLinkButton("이름 바꿔서 이동",
            $"'{Path.GetFileName(UniqueName(dest))}' 이름으로 옮깁니다.");
        var btnSkip = new TaskDialogCommandLinkButton("이 파일은 건너뛰기");

        var page = new TaskDialogPage
        {
            Caption = "파일 이동",
            Heading = "대상 폴더에 이름이 같은 파일이 있습니다",
            Text = $"{src.Name}\n\n옮길 파일: {FormatBytes(src.Size)}, {FormatDate(src.Modified)}\n" +
                   $"{src.Folder}  →  {Path.GetDirectoryName(dest)}",
            Icon = TaskDialogIcon.Warning,
            AllowCancel = true,
            Buttons = { btnOverwrite, btnRename, btnSkip, TaskDialogButton.Cancel }
        };
        if (multiple) page.Verification = new TaskDialogVerificationCheckBox("남은 충돌에도 같은 작업 적용");

        TaskDialogButton result = TaskDialog.ShowDialog(this, page);
        ConflictChoice choice =
            result == btnOverwrite ? ConflictChoice.Overwrite :
            result == btnRename ? ConflictChoice.Rename :
            result == btnSkip ? ConflictChoice.Skip : ConflictChoice.Cancel;
        bool all = multiple && page.Verification.Checked && choice != ConflictChoice.Cancel;
        return (choice, all);
    }

    private void OnListMouseDoubleClick(object sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        ListViewItem item = _list.HitTest(e.Location).Item;
        if (item != null) OpenItems(new List<ListViewItem> { item });
    }

    // ───────────── 이름 바꾸기 (F2 / 선택된 파일 한 번 더 클릭) ─────────────

    private void BeginRename()
    {
        ListViewItem it = _list.FocusedItem is { Selected: true } f ? f : Selected().FirstOrDefault();
        it?.BeginEdit();
    }

    private void OnBeforeLabelEdit(object sender, LabelEditEventArgs e)
    {
        // 편집 중 Enter가 [검색] 버튼으로 가지 않도록
        AcceptButton = null;

        // 탐색기처럼 확장자를 뺀 이름 부분만 선택
        string name = E(_list.Items[e.Item]).Name;
        int len = Path.GetFileNameWithoutExtension(name).Length;
        if (len == 0) len = name.Length;
        BeginInvoke(new Action(() =>
        {
            IntPtr edit = NativeMethods.SendMessage(_list.Handle, NativeMethods.LVM_GETEDITCONTROL, IntPtr.Zero, IntPtr.Zero);
            if (edit != IntPtr.Zero)
                NativeMethods.SendMessage(edit, NativeMethods.EM_SETSEL, IntPtr.Zero, (IntPtr)len);
        }));
    }

    private void OnAfterLabelEdit(object sender, LabelEditEventArgs e)
    {
        AcceptButton = _btnSearch;
        e.CancelEdit = true;            // 목록 갱신은 실제 이름 변경이 성공했을 때 직접 한다
        if (e.Label == null) return;    // Esc로 취소

        ListViewItem item = _list.Items[e.Item];
        FileEntry entry = E(item);
        string newName = e.Label.Trim().TrimEnd('.');

        if (newName == entry.Name) return;

        void Retry(string message)
        {
            MessageBox.Show(this, message, "이름 바꾸기", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            BeginInvoke(new Action(() => { if (item.ListView != null) item.BeginEdit(); }));
        }

        if (newName.Length == 0) { Retry("파일 이름을 입력하세요."); return; }
        if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            Retry("파일 이름에는 다음 문자를 사용할 수 없습니다.\n\\ / : * ? \" < > |");
            return;
        }

        if (!string.Equals(Path.GetExtension(newName), Path.GetExtension(entry.Name), StringComparison.OrdinalIgnoreCase) &&
            MessageBox.Show(this,
                "확장명을 변경하면 파일을 사용할 수 없게 될 수도 있습니다.\n\n변경하시겠습니까?",
                "이름 바꾸기", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;

        string newPath = Path.Combine(entry.Folder, newName);
        bool caseOnly = string.Equals(newPath, entry.FullPath, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && (File.Exists(newPath) || Directory.Exists(newPath)))
        {
            Retry($"이 위치에 이름이 같은 파일이 이미 있습니다.\n{newName}");
            return;
        }

        try
        {
            File.Move(entry.FullPath, newPath);
        }
        catch (Exception ex)
        {
            Retry($"이름을 바꿀 수 없습니다.\n\n{ex.Message}");
            return;
        }

        FileEntry updated = entry with
        {
            FullPath = newPath,
            Name = newName,
            TypeName = _shell.GetTypeName(newPath)
        };
        // 편집 종료 처리가 끝난 뒤 항목을 갱신
        BeginInvoke(new Action(() =>
        {
            item.Tag = updated;
            item.Text = newName;
            item.ImageIndex = _shell.GetIconIndex(newPath);
            item.SubItems[3].Text = updated.TypeName;
            item.ToolTipText = newPath;
        }));
    }

    private void OpenItems(List<ListViewItem> items)
    {
        if (items.Count == 0) return;
        if (items.Count > 10 &&
            MessageBox.Show(this, $"{items.Count:N0}개 파일을 모두 여시겠습니까?", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        foreach (ListViewItem it in items)
        {
            string path = E(it).FullPath;
            try
            {
                Process.Start(new ProcessStartInfo(path)
                {
                    UseShellExecute = true,
                    WorkingDirectory = Path.GetDirectoryName(path) ?? ""
                });
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { /* 사용자가 취소 */ }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"{path}\n\n{ex.Message}", "열 수 없음", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    private void OpenContainingFolder()
    {
        ListViewItem it = _list.FocusedItem is { Selected: true } f ? f : Selected().FirstOrDefault();
        if (it == null) return;
        try { Process.Start("explorer.exe", $"/select,\"{E(it).FullPath}\""); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void ShowProperties()
    {
        ListViewItem it = _list.FocusedItem is { Selected: true } f ? f : Selected().FirstOrDefault();
        if (it != null) NativeMethods.SHObjectProperties(Handle, NativeMethods.SHOP_FILEPATH, E(it).FullPath, null);
    }

    private void CopyPaths()
    {
        var items = Selected();
        if (items.Count == 0) return;
        try { Clipboard.SetText(string.Join(Environment.NewLine, items.Select(i => E(i).FullPath))); }
        catch { /* 클립보드 사용 중 */ }
    }

    private void DeleteSelected(bool permanent)
    {
        var items = Selected();
        if (items.Count == 0) return;

        // 세트의 모든 파일이 선택되었는지 확인 → 경고
        var totals = _list.Items.Cast<ListViewItem>().GroupBy(i => E(i).Group).ToDictionary(g => g.Key, g => g.Count());
        int wholeSets = items.GroupBy(i => E(i).Group).Count(g => g.Count() >= totals[g.Key]);

        var sb = new StringBuilder();
        sb.AppendLine(permanent
            ? $"선택한 파일 {items.Count:N0}개를 영구 삭제하시겠습니까?\n영구 삭제한 파일은 휴지통에서 복원할 수 없습니다."
            : $"선택한 파일 {items.Count:N0}개를 휴지통으로 이동하시겠습니까?");
        sb.AppendLine();
        foreach (ListViewItem it in items.Take(10)) sb.AppendLine("   " + E(it).FullPath);
        if (items.Count > 10) sb.AppendLine($"   ... 외 {items.Count - 10:N0}개");
        if (wholeSets > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"⚠ {wholeSets:N0}개 세트는 모든 파일이 선택되어 있어 해당 세트의 파일이 하나도 남지 않습니다.");
        }

        if (MessageBox.Show(this, sb.ToString(), "삭제 확인", MessageBoxButtons.YesNo,
                permanent || wholeSets > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button1) != DialogResult.Yes) // 기본 버튼 = 예(삭제)
            return;

        // 삭제 후 포커스를 줄 위치 기준: 선택 항목 중 가장 아래 것
        int anchorIndex = items.Max(i => i.Index);

        var removed = new List<ListViewItem>();
        var failed = new List<string>();
        Cursor = Cursors.WaitCursor;
        try
        {
            foreach (ListViewItem it in items)
            {
                string path = E(it).FullPath;
                try
                {
                    if (File.Exists(path))
                    {
                        if (permanent)
                        {
                            FileAttributes attr = File.GetAttributes(path);
                            if ((attr & FileAttributes.ReadOnly) != 0)
                                File.SetAttributes(path, attr & ~FileAttributes.ReadOnly);
                            File.Delete(path);
                        }
                        else
                        {
                            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,
                                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin,
                                Microsoft.VisualBasic.FileIO.UICancelOption.ThrowException);
                        }
                    }

                    if (File.Exists(path)) failed.Add(path + "  : 삭제되지 않았습니다.");
                    else removed.Add(it);
                }
                catch (OperationCanceledException)
                {
                    failed.Add(path + "  : 취소됨");
                    break;
                }
                catch (Exception ex)
                {
                    failed.Add($"{path}  : {ex.Message}");
                }
            }
        }
        finally
        {
            Cursor = Cursors.Default;
        }

        // 다음 포커스 대상: 기준 위치 아래의 첫 남은 항목, 없으면 위쪽의 가장 가까운 남은 항목
        var removedSet = new HashSet<ListViewItem>(removed);
        ListViewItem next = null;
        for (int i = anchorIndex + 1; i < _list.Items.Count && next == null; i++)
            if (!removedSet.Contains(_list.Items[i])) next = _list.Items[i];
        for (int i = Math.Min(anchorIndex, _list.Items.Count - 1); i >= 0 && next == null; i--)
            if (!removedSet.Contains(_list.Items[i])) next = _list.Items[i];

        _list.BeginUpdate();
        foreach (ListViewItem it in removed) _list.Items.Remove(it);
        foreach (ListViewItem it in _list.SelectedItems.Cast<ListViewItem>().ToList()) it.Selected = false;
        if (next != null)
        {
            next.Selected = true;
            next.Focused = true;
        }
        _list.EndUpdate();
        next?.EnsureVisible();
        _list.Focus();
        UpdateSummary();
        UpdateSelectionInfo();

        if (failed.Count > 0)
        {
            string msg = string.Join(Environment.NewLine, failed.Take(15));
            if (failed.Count > 15) msg += $"{Environment.NewLine}... 외 {failed.Count - 15:N0}개";
            MessageBox.Show(this, $"삭제하지 못한 파일이 {failed.Count:N0}개 있습니다.\n\n{msg}", "삭제 오류",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // ───────────────────────────── 선택 / 정렬 ─────────────────────────────

    private void AutoSelect(Func<IGrouping<int, ListViewItem>, ListViewItem> pickKeep)
    {
        _list.BeginUpdate();
        try
        {
            foreach (ListViewItem it in _list.Items) it.Selected = false;
            foreach (IGrouping<int, ListViewItem> g in _list.Items.Cast<ListViewItem>().GroupBy(i => E(i).Group))
            {
                if (g.Count() < 2) continue;
                ListViewItem keep = pickKeep(g);
                foreach (ListViewItem it in g)
                    if (it != keep) it.Selected = true;
            }
        }
        finally
        {
            _list.EndUpdate();
        }
        _list.Focus();
    }

    private void SelectAll(bool select)
    {
        _list.BeginUpdate();
        foreach (ListViewItem it in _list.Items) it.Selected = select;
        _list.EndUpdate();
        _list.Focus();
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter && !e.Alt)
        {
            OpenSelected();
            e.Handled = e.SuppressKeyPress = true;
        }
        else if (e.KeyCode == Keys.F2)
        {
            BeginRename();
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Delete)
        {
            DeleteSelected(e.Shift);
            e.Handled = true;
        }
        else if (e.Control && e.KeyCode == Keys.A)
        {
            SelectAll(true);
            e.Handled = e.SuppressKeyPress = true;
        }
        else if (e.Control && e.KeyCode == Keys.C)
        {
            CopyPaths();
            e.Handled = e.SuppressKeyPress = true;
        }
    }

    /// <summary>열 머리글 클릭: 세트 순서는 유지하고 세트 안에서만 정렬</summary>
    private void OnColumnClick(object sender, ColumnClickEventArgs e)
    {
        if (e.Column == _sortColumn) _sortAsc = !_sortAsc;
        else { _sortColumn = e.Column; _sortAsc = true; }
        _list.ListViewItemSorter = new ItemComparer(_sortColumn, _sortAsc); // 설정 시 자동 정렬
        UpdateSortGlyphs();
    }

    private void UpdateSortGlyphs()
    {
        for (int i = 0; i < _list.Columns.Count && i < ColumnTitles.Length; i++)
            _list.Columns[i].Text = i == _sortColumn ? ColumnTitles[i] + (_sortAsc ? "  ▲" : "  ▼") : ColumnTitles[i];
    }

    private sealed class ItemComparer : System.Collections.IComparer
    {
        private readonly int _col;
        private readonly bool _asc;

        public ItemComparer(int col, bool asc) { _col = col; _asc = asc; }

        public int Compare(object x, object y)
        {
            FileEntry a = E((ListViewItem)x), b = E((ListViewItem)y);
            int c = a.Group.CompareTo(b.Group);
            if (c != 0) return c; // 세트 순서는 항상 고정

            c = _col switch
            {
                0 => NativeMethods.StrCmpLogicalW(a.Name, b.Name),
                1 => NativeMethods.StrCmpLogicalW(a.Folder, b.Folder),
                2 => a.Modified.CompareTo(b.Modified),
                3 => string.Compare(a.TypeName, b.TypeName, StringComparison.CurrentCultureIgnoreCase),
                4 => a.Size.CompareTo(b.Size),
                5 => a.Created.CompareTo(b.Created),
                _ => 0
            };
            if (c == 0) c = string.Compare(a.FullPath, b.FullPath, StringComparison.OrdinalIgnoreCase);
            return _asc ? c : -c;
        }
    }

    // ───────────────────────────── 상태 표시 ─────────────────────────────

    private void UpdateSummary()
    {
        var all = _list.Items.Cast<ListViewItem>().Select(E).ToList();
        int sets = all.Select(e => e.Group).Distinct().Count();
        long total = all.Sum(e => e.Size);
        _lblStatus.Text = _lastScanInfo;
        _lblResult.Text = all.Count == 0
            ? ""
            : $"세트 {sets:N0}개 · 파일 {all.Count:N0}개 · {FormatBytes(total)}";
        if (all.Count == 0)
            ShowEmpty(Glyphs.CheckMark, "목록의 파일을 모두 정리했습니다", "F5를 누르면 같은 조건으로 다시 검색합니다.");
    }

    private void UpdateSelectionInfo()
    {
        int count = _list.SelectedIndices.Count;
        long size = count == 0 ? 0 : _list.SelectedItems.Cast<ListViewItem>().Sum(i => E(i).Size);
        _lblSelection.Text = count == 0 ? "" : $"{count:N0}개 항목 선택함 · {FormatBytes(size)}";
        _tbDelete.Enabled = _tbDeletePerm.Enabled = _tbOpenFolder.Enabled = count > 0;
    }

    // ───────────────────────────── 포맷 (탐색기와 동일) ─────────────────────────────

    private static string FormatDate(DateTime dt) =>
        dt == DateTime.MinValue ? "" : dt.ToString("yyyy-MM-dd tt h:mm");

    /// <summary>탐색기 '크기' 열과 같은 KB 표기 (올림)</summary>
    private static string FormatKb(long bytes) =>
        ((long)Math.Ceiling(bytes / 1024.0)).ToString("N0") + " KB";

    private static string FormatBytes(long bytes)
    {
        string[] units = { "바이트", "KB", "MB", "GB", "TB" };
        double v = bytes;
        int i = 0;
        while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
        return i == 0 ? $"{bytes:N0} 바이트" : $"{v:0.##} {units[i]}";
    }
}
