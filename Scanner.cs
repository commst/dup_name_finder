using System.Diagnostics;
using System.Text.RegularExpressions;

namespace DupNameFinder;

/// <summary>검색 기준</summary>
internal enum SearchMode
{
    Name, // 파일명(확장자 제외)이 같은 파일
    Size  // 파일 크기(바이트)가 완전히 같은 파일
}

internal sealed class DupGroup
{
    public string Key;   // 파일명 모드: 비교 이름
    public long Size;    // 크기 모드: 바이트 수
    public List<FileInfo> Files = new();
}

internal sealed record ScanProgress(int Dirs, int Files, string Current);

internal sealed record ScanResult(List<DupGroup> Groups, int Dirs, int Files, SearchMode Mode);

internal static class DuplicateScanner
{
    private static readonly Regex MultiSpace = new(@"\s{2,}", RegexOptions.Compiled);

    /// <summary>"(temp);_backup; - 복사본" → ["(temp)", "_backup", "- 복사본"] (긴 문자열부터 제거)</summary>
    public static string[] ParseExcludes(string text) =>
        (text ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct()
            .OrderByDescending(s => s.Length)
            .ToArray();

    /// <summary>"srt; *.smi, .ASS" → [".srt", ".smi", ".ass"]  (구분자: ; , 공백)</summary>
    public static string[] ParseExtensions(string text) =>
        (text ?? string.Empty)
            .Split(new[] { ';', ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.TrimStart('*').TrimStart('.').Trim())
            .Where(x => x.Length > 0)
            .Select(x => "." + x.ToLowerInvariant())
            .Distinct()
            .ToArray();

    /// <summary>파일명이 제외 확장자로 끝나는지 ("tar.gz" 같은 이중 확장자도 지원)</summary>
    private static bool HasExcludedExtension(string fileName, string[] excludedExts)
    {
        foreach (string ext in excludedExts)
            if (fileName.Length > ext.Length && fileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    /// <summary>
    /// 비교용 이름: 확장자를 떼고, 제외 문자열을 지우고, 공백을 정리한다.
    /// 예) "filename(temp).txt" + 제외 "(temp)" → "filename"
    /// </summary>
    public static string MakeKey(string fileName, string[] excludes, bool caseSensitive)
    {
        string baseName = Path.GetFileNameWithoutExtension(fileName);
        if (string.IsNullOrWhiteSpace(baseName)) baseName = fileName; // ".gitignore" 같은 경우

        var cmp = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        string name = baseName;
        foreach (string ex in excludes)
            name = name.Replace(ex, string.Empty, cmp);

        name = MultiSpace.Replace(name, " ").Trim();
        return name.Length == 0 ? baseName.Trim() : name;
    }

    /// <summary>
    /// 폴더를 하위까지 탐색해 같은 파일명(또는 같은 크기)의 파일 세트를 찾는다.
    /// 크기 모드에서는 제외 문자열 / 제외 확장자 / 대소문자 옵션을 쓰지 않으며, 0바이트 파일은 제외한다.
    /// </summary>
    public static ScanResult Scan(string root, SearchMode mode, string[] excludes, string[] excludedExts,
        bool caseSensitive, bool includeHidden, IProgress<ScanProgress> progress, CancellationToken ct)
    {
        bool bySize = mode == SearchMode.Size;
        var nameMap = new Dictionary<string, DupGroup>(caseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        var sizeMap = new Dictionary<long, DupGroup>();

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = false, // 링크/정션 루프를 피하려고 직접 재귀
            IgnoreInaccessible = true,
            ReturnSpecialDirectories = false,
            MatchType = MatchType.Win32,
            AttributesToSkip = includeHidden
                ? default(FileAttributes)
                : (FileAttributes.Hidden | FileAttributes.System)
        };

        var stack = new Stack<DirectoryInfo>();
        stack.Push(new DirectoryInfo(root));
        int dirs = 0, files = 0;
        var sw = Stopwatch.StartNew();
        long lastReport = -1000;

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            DirectoryInfo dir = stack.Pop();
            dirs++;

            try
            {
                foreach (FileInfo f in dir.EnumerateFiles("*", options))
                {
                    files++;
                    DupGroup g;
                    if (bySize)
                    {
                        long len = f.Length;
                        if (len == 0) continue; // 빈 파일끼리는 묶지 않음
                        if (!sizeMap.TryGetValue(len, out g))
                            sizeMap[len] = g = new DupGroup { Key = len.ToString(), Size = len };
                    }
                    else
                    {
                        // 제외 확장자는 세트 구성 전에 빼서, 남은 파일이 1개뿐인 세트는 결과에 나오지 않게 한다
                        if (excludedExts.Length > 0 && HasExcludedExtension(f.Name, excludedExts)) continue;
                        string key = MakeKey(f.Name, excludes, caseSensitive);
                        if (!nameMap.TryGetValue(key, out g))
                            nameMap[key] = g = new DupGroup { Key = key };
                    }
                    g.Files.Add(f);

                    if ((files & 0x3FF) == 0) ct.ThrowIfCancellationRequested();
                }

                var subDirs = new List<DirectoryInfo>();
                foreach (DirectoryInfo d in dir.EnumerateDirectories("*", options))
                {
                    if (!IsLinkDirectory(d)) subDirs.Add(d);
                }
                // 이름 역순으로 넣어야 이름순으로 꺼내진다
                for (int i = subDirs.Count - 1; i >= 0; i--) stack.Push(subDirs[i]);
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            catch (System.Security.SecurityException) { }

            if (sw.ElapsedMilliseconds - lastReport >= 150)
            {
                lastReport = sw.ElapsedMilliseconds;
                progress?.Report(new ScanProgress(dirs, files, dir.FullName));
            }
        }

        List<DupGroup> groups = bySize
            ? sizeMap.Values.Where(g => g.Files.Count > 1).OrderByDescending(g => g.Size).ToList() // 큰 파일부터
            : nameMap.Values.Where(g => g.Files.Count > 1)
                .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase).ToList();

        foreach (DupGroup g in groups)
            g.Files.Sort((a, b) => string.Compare(a.FullName, b.FullName, StringComparison.OrdinalIgnoreCase));

        return new ScanResult(groups, dirs, files, mode);
    }

    /// <summary>심볼릭 링크/정션 폴더는 건너뛴다 (OneDrive 클라우드 폴더는 포함).</summary>
    private static bool IsLinkDirectory(DirectoryInfo d)
    {
        if ((d.Attributes & FileAttributes.ReparsePoint) == 0) return false;
        try { return d.LinkTarget != null; }
        catch { return true; }
    }
}
