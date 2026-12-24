using System.Text.Json;

namespace VanBaz.Desktop;

public sealed class DesktopState : IDisposable
{
    private readonly FileStream ownership;
    public CatalogStore Store { get; }
    public Catalog Catalog { get; private set; }
    public OfficialListSession? Official { get; private set; }
    public List<PlatformInfo> Platforms { get; private set; } = new();
    public StarterConfiguration? Starter { get; private set; }
    private string? CustomList => Program.ListFile ?? Catalog.Settings.SourceSettings.GetValueOrDefault("Linux.UserList");
    private string[] ExtraConfigs => Catalog.Settings.SourceSettings.GetValueOrDefault("Linux.Configurations", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    public string Notice { get; private set; } = "";
    public string? SessionMode { get; set; } = Program.Startup.Mode;
    public string Mode => SessionMode ?? Catalog.Settings.InterfaceMode;
    public bool CanEdit => Mode != "Пользователь";
    public bool IsCommon(BaseEntry entry) => Official?.IsCommon(entry.Id) == true;
    public DesktopState(string folder, bool readOfficial = true)
    {
        Store = new CatalogStore(Path.GetFullPath(folder)); Directory.CreateDirectory(Store.Folder);
        try { ownership = new FileStream(Path.Combine(Store.Folder, ".instance.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException ex) { throw new IOException("Этот каталог уже открыт другим экземпляром ВанБаз.", ex); }
        try
        {
            Catalog = Store.Load();
            if (Program.ListFile != null) Catalog.Settings.SourceSettings["Linux.UserList"] = Program.ListFile;
            if (!File.Exists(Store.FilePath)) { Catalog.Settings.AfterLaunchAction = "Ничего не делать"; Catalog.Settings.Width = 1080; Catalog.Settings.Height = 720; }
            FeatureMigration.Apply(Catalog);
            if (readOfficial) RefreshOfficial();
            if (!Store.HasPendingRecovery()) { Store.Save(Catalog); SnapshotService.SaveAutomatic(Store, Catalog, DateTime.Now); }
        }
        catch { ownership.Dispose(); throw; }
    }
    public void RefreshOfficial()
    {
        try
        {
            var additional = ListSourceService.Sources(Catalog.Settings).Where(s => s.Enabled).ToList();
            var session = OfficialListSession.Load(CustomList, CustomList != null ? Array.Empty<string>() : OfficialListSession.ConfigurationPaths.Concat(ExtraConfigs), additional);
            // A Windows catalogue must be imported explicitly before rebinding it to Linux sources.
            if (Catalog.OfficialLists.Source.Length > 0 && !Catalog.OfficialLists.Source.Equals(session.UserList, StringComparison.Ordinal))
                throw new InvalidOperationException("Каталог связан с другим штатным списком. Перенесите его через «Импорт каталога ВанБаз» в отдельную папку данных Linux.");
            Catalog = session.Refresh(Catalog); Official = session; Notice = session.Warning ?? "";
        }
        catch (Exception ex) { Official = null; Notice = "Штатный список не подключён: " + ex.Message; }
    }
    public void Change(Action<Catalog> mutate, bool snapshot = false)
    {
        var next = Catalog.Copy(); mutate(next);
        if (snapshot && File.Exists(Store.FilePath)) Store.Snapshot();
        if (Official != null && OfficialListSession.HasOfficialChanges(Catalog, next)) next = Official.SaveChanges(Catalog, next, Store);
        else Store.Save(next);
        Catalog = next;
    }
    public void Replace(Catalog value)
    {
        if (File.Exists(Store.FilePath)) Store.Snapshot();
        Store.Save(value); Catalog = value; Official = null;
    }
    public void Reload() { Catalog = Store.Load(); RefreshOfficial(); }
    public async Task ScanPlatforms()
    {
        var configs = CustomList != null ? Array.Empty<string>() : OfficialListSession.ConfigurationPaths.Reverse().Concat(ExtraConfigs).ToArray();
        var scan = await PlatformCatalog.ScanAsync(PlatformCatalog.EnabledRoots(Catalog.Settings), default, configs, Catalog.Settings.DisabledPlatformRoots);
        Starter = scan.Starter;
        Platforms = scan.Platforms;
        Notice = string.Join("\n", scan.Errors);
    }
    public void ImportCatalog(string path, bool clearWindowsExecutables)
    {
        var incoming = CatalogStore.Read(path);
        incoming.OfficialLists = new(); incoming.ListSync.Clear();
        incoming.Settings.SourceSettings.Remove("Linux.UserList");
        incoming.Settings.CloseToTray = incoming.Settings.MinimizeToTray = incoming.Settings.EscapeToTray = incoming.Settings.StartMinimized = false;
        incoming.Settings.AfterLaunchAction = "Ничего не делать";
        if (clearWindowsExecutables)
        {
            foreach (var b in incoming.Bases.Where(b => b.Executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))) b.Executable = "";
            incoming.Settings.PlatformRoots.RemoveAll(p => p.Contains(':') || p.StartsWith('\\'));
        }
        FeatureMigration.Apply(incoming); Replace(incoming); RefreshOfficial(); Store.Save(Catalog);
    }
    public void Dispose() => ownership.Dispose();
}
