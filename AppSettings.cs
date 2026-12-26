using System.Text.Encodings.Web;
using System.Text.Json;

namespace DupNameFinder;

/// <summary>마지막으로 쓴 검색 조건을 %AppData%\DupNameFinder\settings.json 에 저장</summary>
internal sealed class AppSettings
{
    public string Folder { get; set; } = "";
    public string ExcludeText { get; set; } = "";
    public string ExcludeExtensions { get; set; } = "";
    public bool CaseSensitive { get; set; }
    public bool IncludeHidden { get; set; }
    public bool BySize { get; set; }

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DupNameFinder", "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping // 한글을 그대로 저장
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions) ?? new AppSettings();
        }
        catch { /* 손상된 설정은 무시 */ }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch { /* 저장 실패는 무시 */ }
    }
}
