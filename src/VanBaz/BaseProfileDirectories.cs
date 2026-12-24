using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace VanBaz;

public static class BaseProfileDirectories
{
    public static bool Supports(BaseEntry entry) => entry.Kind != "Web" && entry.Version != "7.7" && Guid.TryParse(entry.Id, out _);

    public static CacheFolder Resolve(BaseEntry entry, bool local, string? applicationData = null)
    {
        if (!Supports(entry)) throw new InvalidOperationException("Каталоги кэша доступны для баз 1С 8 с корректным ID регистрации.");
        string version = entry.Version;
        string edition = version == "8.1" || version.StartsWith("8.1.") ? "1cv81" : version == "8.2" || version.StartsWith("8.2.") ? "1cv82" : "1cv8";
        string profile = applicationData ?? (OperatingSystem.IsWindows() ? Environment.GetFolderPath(local ? Environment.SpecialFolder.LocalApplicationData : Environment.SpecialFolder.ApplicationData) : RuntimePlatform.OneCProfile);
        if (string.IsNullOrWhiteSpace(profile)) throw new IOException("Не удалось определить каталог профиля Windows.");
        string root = ResolveRoot(Path.Combine(profile, "1C", edition));
        string id = Guid.Parse(entry.Id).ToString();
        return new(root, Path.Combine(root, id), id, entry.Name);
    }

    // 1C can redirect each edition's Local or Roaming folder independently.
    public static string ResolveRoot(string folder)
    {
        string root = Path.GetFullPath(folder);
        string configuration = Path.Combine(root, "location.cfg");
        string line;
        try
        {
            using var reader = new StreamReader(configuration, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            line = reader.ReadLine() ?? "";
        }
        catch (FileNotFoundException) { return root; }
        catch (DirectoryNotFoundException) { return root; }
        var match = Regex.Match(line, "(?:^|;)\\s*location\\s*=\\s*(?:\"(?<path>[^\"]*)\"|(?<path>[^;]*))\\s*(?:;|$)", RegexOptions.IgnoreCase);
        if (!match.Success || string.IsNullOrWhiteSpace(match.Groups["path"].Value))
            throw new IOException("Не задан путь location в " + configuration);
        string target = match.Groups["path"].Value.Trim().Replace('/', Path.DirectorySeparatorChar);
        if (!Path.IsPathFullyQualified(target)) throw new IOException("В location.cfg требуется абсолютный путь: " + configuration);
        return Path.GetFullPath(target);
    }

    public static string? ParseDefUsr(string content)
    {
        string text = content.TrimStart('\uFEFF').Trim();
        if (text.Length == 0) return null;
        if (text.StartsWith('{') && text.EndsWith('}'))
        {
            var match = Regex.Match(text, "\"((?:\"\"|[^\"])*)\"");
            if (match.Success)
            {
                string unescaped = match.Groups[1].Value.Replace("\"\"", "\"").Trim();
                return unescaped.Length == 0 ? null : unescaped;
            }
            string inner = text[1..^1].Trim();
            return inner.Length == 0 ? null : inner;
        }
        string line = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')[0].Trim();
        return line.Length == 0 ? null : line;
    }

    public static string? ReadLastUser(BaseEntry entry, string? applicationData = null)
    {
        if (!Supports(entry)) return null;
        var candidates = new List<string>();
        var primary = Resolve(entry, local: false, applicationData);
        candidates.Add(Path.Combine(primary.Path, "def.usr"));
        string version = entry.Version ?? "";
        if (version == "8.1" || version.StartsWith("8.1.") || version == "8.2" || version.StartsWith("8.2."))
        {
            var fallback = Resolve(new BaseEntry { Id = entry.Id, Name = entry.Name, Kind = entry.Kind, Version = "8.3" }, local: false, applicationData);
            candidates.Add(Path.Combine(fallback.Path, "def.usr"));
        }
        foreach (string file in candidates.Distinct(RuntimePlatform.PathComparer))
        {
            try
            {
                if (!File.Exists(file)) continue;
                CacheService.EnsureOrdinaryPath(Path.GetDirectoryName(file)!);
                var info = new FileInfo(file);
                if (info.Length == 0 || info.Length > 64 * 1024) continue;
                string? user = ParseDefUsr(V8iImporter.DecodeText(File.ReadAllBytes(file)));
                if (user != null) return user;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
        }
        return null;
    }
}
