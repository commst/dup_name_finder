using System.Runtime.InteropServices;

namespace DupNameFinder;

internal static class NativeMethods
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    public const uint SHGFI_ICON = 0x000000100;
    public const uint SHGFI_SMALLICON = 0x000000001;
    public const uint SHGFI_TYPENAME = 0x000000400;
    public const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
    public const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;
    public const uint SHOP_FILEPATH = 0x2;
    public const int LVM_GETEDITCONTROL = 0x1018;
    public const int EM_SETSEL = 0x00B1;

    [DllImport("user32.dll")]
    public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    // ── 드래그 중 놓을 대상 항목 강조 (탐색기의 "드롭 하이라이트") ──
    private const int LVM_SETITEMSTATE = 0x102B;
    private const uint LVIS_DROPHILITED = 0x0008;
    public const int WM_VSCROLL = 0x0115;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct LVITEM
    {
        public uint mask;
        public int iItem;
        public int iSubItem;
        public uint state;
        public uint stateMask;
        public IntPtr pszText;
        public int cchTextMax;
        public int iImage;
        public IntPtr lParam;
        public int iIndent;
        public int iGroupId;
        public uint cColumns;
        public IntPtr puColumns;
        public IntPtr piColFmt;
        public int iGroup;
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessageItem(IntPtr hWnd, int msg, IntPtr wParam, ref LVITEM lParam);

    public static void SetDropHighlight(IntPtr listView, int index, bool on)
    {
        var item = new LVITEM { stateMask = LVIS_DROPHILITED, state = on ? LVIS_DROPHILITED : 0 };
        SendMessageItem(listView, LVM_SETITEMSTATE, (IntPtr)index, ref item);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SHObjectProperties(IntPtr hwnd, uint shopObjectType, string pszObjectName, string pszPropertyPage);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    public static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

    /// <summary>탐색기와 같은 "자연스러운" 정렬 (file2 &lt; file10)</summary>
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    public static extern int StrCmpLogicalW(string psz1, string psz2);
}

/// <summary>탐색기와 동일한 아이콘 / 파일 형식 이름을 가져와 캐시한다.</summary>
internal sealed class ShellInfoCache
{
    private static readonly HashSet<string> PerFileIconExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".lnk", ".ico", ".url", ".cur", ".ani", ".scr", ".msc", ".appref-ms"
    };

    private static readonly uint InfoSize = (uint)Marshal.SizeOf<NativeMethods.SHFILEINFO>();

    private readonly ImageList _images;
    private readonly Dictionary<string, int> _iconIndex = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _typeNames = new(StringComparer.OrdinalIgnoreCase);

    public ShellInfoCache(ImageList images) => _images = images;

    public int GetIconIndex(string path)
    {
        string ext = Path.GetExtension(path);
        bool perFile = PerFileIconExt.Contains(ext);
        string key = perFile ? path : "*" + ext;
        if (_iconIndex.TryGetValue(key, out int cached)) return cached;

        var info = new NativeMethods.SHFILEINFO();
        IntPtr ok = perFile
            ? NativeMethods.SHGetFileInfo(path, 0, ref info, InfoSize,
                NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_SMALLICON)
            : NativeMethods.SHGetFileInfo("file" + ext, NativeMethods.FILE_ATTRIBUTE_NORMAL, ref info, InfoSize,
                NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_SMALLICON | NativeMethods.SHGFI_USEFILEATTRIBUTES);

        int index = -1;
        if (ok != IntPtr.Zero && info.hIcon != IntPtr.Zero)
        {
            try
            {
                // 행 높이를 넉넉하게 하려고 아이콘을 세로 가운데에 두고 위아래를 비운 이미지로 만든다
                Size cell = _images.ImageSize;
                int side = Math.Min(cell.Width, cell.Height);
                using var icon = Icon.FromHandle(info.hIcon);
                using Bitmap src = icon.ToBitmap();
                var padded = new Bitmap(cell.Width, cell.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(padded))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(src, new Rectangle((cell.Width - side) / 2, (cell.Height - side) / 2, side, side));
                }
                _images.Images.Add(padded);
                index = _images.Images.Count - 1;
            }
            catch
            {
                index = -1;
            }
            finally
            {
                NativeMethods.DestroyIcon(info.hIcon);
            }
        }
        _iconIndex[key] = index;
        return index;
    }

    public string GetTypeName(string path)
    {
        string ext = Path.GetExtension(path);
        if (_typeNames.TryGetValue(ext, out string cached)) return cached;

        var info = new NativeMethods.SHFILEINFO();
        NativeMethods.SHGetFileInfo("file" + ext, NativeMethods.FILE_ATTRIBUTE_NORMAL, ref info, InfoSize,
            NativeMethods.SHGFI_TYPENAME | NativeMethods.SHGFI_USEFILEATTRIBUTES);

        string name = !string.IsNullOrWhiteSpace(info.szTypeName)
            ? info.szTypeName
            : ext.Length > 1 ? ext.TrimStart('.').ToUpperInvariant() + " 파일" : "파일";
        _typeNames[ext] = name;
        return name;
    }
}

/// <summary>깜빡임 없는 탐색기 스타일 ListView</summary>
internal sealed class DoubleBufferedListView : ListView
{
    public DoubleBufferedListView()
    {
        DoubleBuffered = true;
    }

    /// <summary>Enter를 폼의 AcceptButton(검색)이 가져가지 않고 목록이 받도록 한다.</summary>
    protected override bool IsInputKey(Keys keyData)
    {
        if ((keyData & Keys.KeyCode) == Keys.Enter && (keyData & Keys.Alt) == 0) return true;
        return base.IsInputKey(keyData);
    }

    /// <summary>
    /// .NET 8 ListView의 접근성(UI Automation) 처리에서 가끔 InvalidOperationException이 나며
    /// 앱이 종료되는 문제가 있어 안전하게 무시한다. (포커스 처리 자체에는 영향 없음)
    /// </summary>
    protected override void OnGotFocus(EventArgs e)
    {
        try { base.OnGotFocus(e); }
        catch (InvalidOperationException) { }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try { NativeMethods.SetWindowTheme(Handle, "Explorer", null); } catch { /* 무시 */ }
    }
}
