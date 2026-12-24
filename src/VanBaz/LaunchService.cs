using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace VanBaz;

public static class LaunchService
{
    public static List<PlatformInfo> Discover() => PlatformCatalog.Scan().Platforms;

    public static BaseEntry ApplyDefaultCredentials(BaseEntry entry, Preferences? settings)
    {
        if (settings == null || string.IsNullOrWhiteSpace(settings.DefaultUserName)) return entry;
        if (entry.EnterpriseLogin && string.IsNullOrWhiteSpace(entry.UserName))
        {
            entry.UserName = settings.DefaultUserName;
            entry.EnterpriseSecret = settings.DefaultUserSecret ?? "";
        }
        if (entry.DesignerLogin && string.IsNullOrWhiteSpace(entry.DesignerUser))
        {
            entry.DesignerUser = settings.DefaultUserName;
            entry.DesignerSecret = settings.DefaultUserSecret ?? "";
        }
        return entry;
    }

    public static ProcessStartInfo Build(BaseEntry entry, bool designer, string client, IEnumerable<PlatformInfo> platforms, bool includeExtras = true, bool requireInstalled = true, string connectionMode = "Авто", StarterConfiguration? starter = null, bool allowNewerFamily = true)
    {
        if (string.IsNullOrWhiteSpace(entry.Location)) throw new InvalidOperationException("Укажите подключение в свойствах базы.");
        if (entry.Version == "7.7") return Legacy77Service.Build(entry, designer, includeExtras, requireInstalled);
        if (designer && entry.Kind == "Web") throw new InvalidOperationException("Конфигуратор не подключается через веб-публикацию. Укажите файловое или серверное подключение.");
        if (client == "Авто" && entry.Client != "Авто") client = entry.Client;
        if (!designer && entry.Kind == "Web") client = "Тонкий клиент";
        string executable = entry.Executable.Trim();
        string requested = PlatformSelector.Normalize(entry.Version);
        bool fixedPath = executable.Length > 0;
        bool fixedBranch = Version.TryParse(requested, out var selected) && selected.Build >= 0;
        var extras = includeExtras ? LaunchArguments.Parse(entry.ExtraArguments) : new List<LaunchArgument>();
        string? appArch = extras.FirstOrDefault(a => a.Key == "/AppArch")?.Value;
        if (entry.Architecture != "Авто" && appArch != null) throw new ArgumentException("Разрядность уже задана в свойствах. Уберите /AppArch из дополнительных ключей.");
        string resolvedVersion = requested;
        string thick = RuntimePlatform.ClientName(false), thin = RuntimePlatform.ClientName(true);
        string fileName = !designer && (client == "Тонкий клиент" || entry.Kind == "Web") ? thin : thick;
        if (!fixedPath)
        {
            bool autoClient = !designer && client == "Авто";
            var platform = PlatformSelector.Select(entry, platforms, fileName == thin, requireInstalled, allowNewerFamily, starter, appArch, autoClient);
            if (platform == null && requireInstalled)
            {
                string target = selected is { Revision: >= 0 } ? "закреплённая платформа " + requested : "подходящая платформа " + (requested.Length == 0 ? "8.x" : requested);
                string clients = autoClient ? thick + " или " + thin : fileName;
                throw new InvalidOperationException("Не найдена " + target + " с " + clients + ". Проверьте разрядность и каталоги платформ или выберите другую версию в параметрах запуска.");
            }
            if (autoClient && platform != null && !PlatformSelector.HasClient(platform, false, requireInstalled)) fileName = thin;
            resolvedVersion = platform?.Version ?? requested;
            executable = platform == null ? Path.Combine(Path.GetTempPath(), "VanBaz-UnresolvedPlatform", fileName) : Path.Combine(platform.Directory, fileName);
        }
        else
        {
            string chosen = Path.GetFileName(executable);
            if (!chosen.Equals(thick, StringComparison.OrdinalIgnoreCase) && !chosen.Equals(thin, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Выберите " + thick + " или " + thin + " из каталога платформы.");
            if (designer && chosen.Equals(thin, StringComparison.OrdinalIgnoreCase))
                executable = Path.Combine(Path.GetDirectoryName(executable)!, thick);
            else if (!designer && (client == "Тонкий клиент" || entry.Kind == "Web"))
                executable = Path.Combine(Path.GetDirectoryName(executable)!, thin);
            else if (!designer && client is "Толстый клиент" or "Толстый управляемый" or "Обычный режим")
                executable = Path.Combine(Path.GetDirectoryName(executable)!, thick);
        }
        if (requireInstalled && !File.Exists(executable)) throw new FileNotFoundException("Исполняемый файл платформы не найден: " + executable);
        if (entry.RunAsAdmin && !OperatingSystem.IsWindows()) throw new InvalidOperationException("Запуск клиента 1С от root отключён. Снимите Windows-флаг запуска от администратора в свойствах базы.");
        var info = new ProcessStartInfo(executable) { UseShellExecute = entry.RunAsAdmin, WorkingDirectory = Path.GetDirectoryName(executable)! };
        if (entry.RunAsAdmin) info.Verb = "runas";
        info.ArgumentList.Add(designer ? "DESIGNER" : "ENTERPRISE");
        bool login = designer ? entry.DesignerLogin : entry.EnterpriseLogin;
        string user = designer ? entry.DesignerUser : entry.UserName;
        string secret = designer ? entry.DesignerSecret : entry.EnterpriseSecret;
        void Add(string key, string value) { info.ArgumentList.Add(key); info.ArgumentList.Add(value); }
        var connection = InfobaseConnection.For(entry);
        if (!login || user.Length > 0) { connection.Remove("Usr"); connection.Remove("Pwd"); }
        if (!LaunchBehavior.ConnectionModes.Contains(connectionMode)) throw new ArgumentException("Неизвестный способ подключения.");
        if (connectionMode is "/IBName" or "/F /S /WS" && InfobaseConnection.HasAdditional(connection)) throw new ArgumentException("Для дополнительных параметров соединения выберите Авто или /IBConnectionString.");
        if (connectionMode == "/IBName") Add("/IBName", entry.Name.Replace("\"", "\"\""));
        else if (connectionMode == "/IBConnectionString" || InfobaseConnection.HasAdditional(connection)) Add("/IBConnectionString", InfobaseConnection.Format(connection));
        else Add(entry.Kind switch { "File" => "/F", "Server" => "/S", "Web" => "/WS", _ => throw new InvalidOperationException("Неизвестный тип подключения.") }, entry.Kind == "Server" ? connection["Srvr"] + "\\" + connection["Ref"] : entry.Location);
        if (!designer) WebLaunchOptions.Append(info, entry);
        if (login && user.Length > 0)
        {
            Add("/N", user);
            if (secret.Length > 0) Add("/P", SecretStore.Reveal(secret));
        }
        if (entry.WindowsAuthentication != "Авто") info.ArgumentList.Add(entry.WindowsAuthentication == "Да" ? "/WA+" : "/WA-");
        if (!designer && client == "Авто") info.ArgumentList.Add("/AppAutoCheckMode");
        if (!designer && client == "Обычный режим") info.ArgumentList.Add("/RunModeOrdinaryApplication");
        if (!designer && client == "Толстый управляемый") info.ArgumentList.Add("/RunModeManagedApplication");
        if (designer && entry.UseRepository && entry.Repository.Length > 0)
        {
            Add("/ConfigurationRepositoryF", entry.Repository);
            if (entry.RepositoryUser.Length > 0) Add("/ConfigurationRepositoryN", entry.RepositoryUser);
            if (entry.RepositorySecret.Length > 0) Add("/ConfigurationRepositoryP", SecretStore.Reveal(entry.RepositorySecret));
        }
        if (includeExtras)
        {
            if (!designer && entry.ExternalProcessor.Length > 0) Add("/Execute", entry.ExternalProcessor);
            var a = entry.Advanced;
            if (a.Language.Length > 0) Add("/L", a.Language);
            if (a.StartupParameter.Length > 0) Add("/C", a.StartupParameter);
            if (!designer && a.DataArea.Length > 0) Add("/Z", a.DataArea);
            if (a.PermissionSecret.Length > 0) Add("/UC", SecretStore.Reveal(a.PermissionSecret));
            if (!designer && a.ClearCache) info.ArgumentList.Add("/ClearCache");
            if (!designer && a.DisableScheduledJobs) { info.ArgumentList.Add("/AllowExecuteScheduledJobs"); info.ArgumentList.Add("-Off"); }
            if (!designer && a.Taxi) info.ArgumentList.Add("/iTaxi");
            LaunchArguments.Append(info, extras);
        }
        var actual = LaunchCapabilities.ClientVersion(executable, resolvedVersion, requireInstalled);
        if (requireInstalled && !fixedPath && fixedBranch && actual != null && !PlatformSelector.Matches(actual.ToString(), requested))
            throw new InvalidOperationException($"Версия клиента {actual} не соответствует выбранной {requested}. Обновите список платформ и проверьте версию базы.");
        if ((fixedPath || fixedBranch || !allowNewerFamily) && actual >= new Version(8, 3, 8))
        {
            if (extras.Any(a => a.Key == "/AppAutoCheckVersion+"))
                throw new ArgumentException("Ключ /AppAutoCheckVersion+ разрешает смену релиза. Уберите ключ или включите автоподбор без привязки к EXE.");
            if (!extras.Any(a => a.Key == "/AppAutoCheckVersion-")) info.ArgumentList.Add("/AppAutoCheckVersion-");
        }
        if (includeExtras) LaunchCapabilities.ValidateKnown(entry.Kind, designer, client, actual, LaunchArguments.Keys(info.ArgumentList.Skip(1)));
        return info;
    }

    public static Process Start(ProcessStartInfo info) => Process.Start(info) ?? throw new InvalidOperationException("Не удалось создать процесс 1С.");
    public static ProcessStartInfo BuildCheck(BaseEntry entry, bool repair, bool references, string log, IEnumerable<PlatformInfo> platforms, StarterConfiguration? starter = null)
    {
        if (entry.Version == "7.7") throw new InvalidOperationException("Проверка 7.7 выполняется в её Конфигураторе.");
        var info = Build(entry, true, "Толстый клиент", platforms, false, starter: starter, allowNewerFamily: false);
        info.ArgumentList.Add("/IBCheckAndRepair");
        info.ArgumentList.Add(references ? "-LogAndRefsIntegrity" : "-LogIntegrity");
        info.ArgumentList.Add(repair ? "-BadRefNone" : "-TestOnly");
        info.ArgumentList.Add("/Out"); info.ArgumentList.Add(log); return info;
    }
    public static ProcessStartInfo BuildUpdate(BaseEntry entry, string file, string mergeSettings, bool updateDatabase, string log, IEnumerable<PlatformInfo> platforms, StarterConfiguration? starter = null)
    {
        if (entry.Version == "7.7") throw new InvalidOperationException("CFU/CF применяются только к платформе 8.x.");
        if (!File.Exists(file) || Path.GetExtension(file).ToLowerInvariant() is not (".cfu" or ".cf"))
            throw new ArgumentException("Выберите существующий файл обновления CFU или конфигурации CF.");
        var info = Build(entry, true, "Толстый клиент", platforms, false, starter: starter, allowNewerFamily: false);
        info.ArgumentList.Add("/UpdateCfg"); info.ArgumentList.Add(file);
        if (mergeSettings.Length > 0)
        {
            if (!File.Exists(mergeSettings) || !Path.GetExtension(mergeSettings).Equals(".xml", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Файл настроек объединения должен быть XML.");
            info.ArgumentList.Add("-Settings"); info.ArgumentList.Add(mergeSettings);
        }
        if (updateDatabase) info.ArgumentList.Add("/UpdateDBCfg");
        info.ArgumentList.Add("/Out"); info.ArgumentList.Add(log); return info;
    }
    public static string Preview(ProcessStartInfo info)
    {
        var args = info.ArgumentList.ToArray();
        if (args.Length > 1 && args[0] == "CREATEINFOBASE")
        {
            try { var fields = InfobaseConnection.Parse(args[1]); foreach (string key in fields.Keys.ToArray()) if (key.Contains("Pwd", StringComparison.OrdinalIgnoreCase)) fields[key] = "••••••"; args[1] = InfobaseConnection.Format(fields); }
            catch { args[1] = "•••••• (строка создания скрыта)"; }
        }
        for (int i = 0; i < args.Length; i++)
        {
            if (Path.GetFileName(info.FileName).StartsWith("1cv7", StringComparison.OrdinalIgnoreCase) && args[i].StartsWith("/P", StringComparison.OrdinalIgnoreCase)) { args[i] = "/P••••••"; continue; }
            if (LaunchArguments.TakesValue(args[i]))
            {
                bool secret = new LaunchArgument(args[i], null).Secret;
                if (i + 1 < args.Length) { i++; if (secret) args[i] = "••••••"; }
                continue;
            }
            foreach (var key in new[] { "/IBConnectionString", "/ConfigurationRepositoryP", "/AccessToken", "/WSP", "/UC", "/P" })
                if (args[i].Equals(key, StringComparison.OrdinalIgnoreCase)) { if (i + 1 < args.Length) args[++i] = "••••••"; break; }
                else if (args[i].StartsWith(key, StringComparison.OrdinalIgnoreCase)) { args[i] = key + "••••••"; break; }
        }
        return Quote(info.FileName) + " " + string.Join(" ", args.Select(Quote));
    }
    public static string[] SplitArguments(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<string>();
        if (!OperatingSystem.IsWindows()) return RuntimePlatform.SplitArguments(text);
        var pointer = CommandLineToArgvW("vanbaz " + text, out int count);
        if (pointer == IntPtr.Zero) throw new ArgumentException("Не удалось разобрать параметры запуска.");
        try { return Enumerable.Range(1, count - 1).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(pointer, i * IntPtr.Size))!).ToArray(); }
        finally { LocalFree(pointer); }
    }
    [DllImport("shell32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CommandLineToArgvW(string commandLine, out int count);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
    private static string Quote(string value) => DesktopIntegration.Quote(value);
}
