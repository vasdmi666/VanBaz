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

    public static List<string> ParseLoginHistory(string content)
    {
        string text = content.TrimStart('\uFEFF').Trim();
        var users = new List<string>();
        if (text.Length == 0) return users;
        int pos = 0;
        void SkipSpaces() { while (pos < text.Length && char.IsWhiteSpace(text[pos])) pos++; }
        string? ReadString()
        {
            if (pos >= text.Length || text[pos] != '"') return null;
            pos++;
            var sb = new StringBuilder();
            while (pos < text.Length)
            {
                if (text[pos] == '"')
                {
                    if (pos + 1 < text.Length && text[pos + 1] == '"') { sb.Append('"'); pos += 2; continue; }
                    pos++; return sb.ToString();
                }
                sb.Append(text[pos++]);
            }
            return sb.ToString();
        }
        var nestedUsers = new List<string>();
        var fallbackStrings = new List<string>();
        void ParseNode(int depth)
        {
            SkipSpaces();
            if (pos >= text.Length) return;
            if (text[pos] == '{')
            {
                pos++;
                var localStrings = new List<string>();
                int childNodes = 0;
                while (pos < text.Length)
                {
                    SkipSpaces();
                    if (pos >= text.Length) break;
                    if (text[pos] == '}') { pos++; break; }
                    if (text[pos] == ',') { pos++; continue; }
                    if (text[pos] == '{') { childNodes++; ParseNode(depth + 1); }
                    else if (text[pos] == '"')
                    {
                        string? s = ReadString()?.Trim();
                        if (!string.IsNullOrEmpty(s)) { localStrings.Add(s); fallbackStrings.Add(s); }
                    }
                    else
                    {
                        while (pos < text.Length && text[pos] != ',' && text[pos] != '}') pos++;
                    }
                }
                // User entries in lognhist.reg are leaf blocks like {"Администратор"} inside the history list (depth >= 2).
                if (depth >= 2 && childNodes == 0 && localStrings.Count > 0)
                    nestedUsers.Add(localStrings[0]);
            }
            else if (text[pos] == '"')
            {
                string? s = ReadString()?.Trim();
                if (!string.IsNullOrEmpty(s)) fallbackStrings.Add(s);
            }
        }
        ParseNode(0);
        foreach (string u in (nestedUsers.Count > 0 ? nestedUsers : fallbackStrings))
            if (!users.Contains(u, StringComparer.Ordinal)) users.Add(u);
        return users;
    }

    public static List<string> ReadLastUsers(BaseEntry entry, string? applicationData = null)
    {
        var result = new List<string>();
        if (!Supports(entry)) return result;
        var dirs = new List<string> { Resolve(entry, local: false, applicationData).Path };
        string version = entry.Version ?? "";
        if (version == "8.1" || version.StartsWith("8.1.") || version == "8.2" || version.StartsWith("8.2."))
            dirs.Add(Resolve(new BaseEntry { Id = entry.Id, Name = entry.Name, Kind = entry.Kind, Version = "8.3" }, local: false, applicationData).Path);
        void AddUnique(string? user) { if (!string.IsNullOrWhiteSpace(user) && !result.Contains(user, StringComparer.Ordinal)) result.Add(user); }
        foreach (string dir in dirs.Distinct(RuntimePlatform.PathComparer))
        {
            string histFile = Path.Combine(dir, "lognhist.reg");
            try
            {
                if (File.Exists(histFile))
                {
                    CacheService.EnsureOrdinaryPath(dir);
                    var info = new FileInfo(histFile);
                    if (info.Length > 0 && info.Length <= 256 * 1024)
                        foreach (string u in ParseLoginHistory(V8iImporter.DecodeText(File.ReadAllBytes(histFile)))) AddUnique(u);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
            string defUsr = Path.Combine(dir, "def.usr");
            try
            {
                if (File.Exists(defUsr))
                {
                    CacheService.EnsureOrdinaryPath(dir);
                    var info = new FileInfo(defUsr);
                    if (info.Length > 0 && info.Length <= 64 * 1024)
                        AddUnique(ParseDefUsr(V8iImporter.DecodeText(File.ReadAllBytes(defUsr))));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
        }
        return result;
    }

    public static string? ReadLastUser(BaseEntry entry, string? applicationData = null) => ReadLastUsers(entry, applicationData).FirstOrDefault();
}
