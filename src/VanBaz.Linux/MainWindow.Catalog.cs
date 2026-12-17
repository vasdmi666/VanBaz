using System.Text.Json;
using Avalonia.Controls;

namespace VanBaz.Desktop;

public sealed partial class MainWindow
{
    public async Task EditBase()
    {
        RequireEdit(); var source = RequireBase(); var copy = await EditEntry(source.Copy()); if (copy == null) return;
        State.Change(c => c.Bases[c.Bases.FindIndex(b => b.Id == source.Id)] = copy); Refresh(copy.Id);
    }
    private async Task<BaseEntry?> EditEntry(BaseEntry entry, string title = "Свойства базы", bool oneTime = false, Window? owner = null)
    {
        var f = new Dialog(title + " · " + entry.Name, 810, 760); bool common = State.IsCommon(entry) && !oneTime;
        f.Section("Подключение"); f.Text("name", "Наименование", entry.Name).IsReadOnly = common;
        f.Choice("kind", "Тип", entry.Kind, new[] { "File", "Server", "Web" }).IsEnabled = !common;
        f.PathField("location", "Каталог / сервер/база / URL", entry.Location, folder: entry.Kind == "File").IsReadOnly = common;
        f.Choice("group", "Группа", entry.Group, new[] { "" }.Concat(State.Catalog.Groups.Select(g => g.Path)));
        f.Text("version", "Платформа", entry.Version).IsReadOnly = common;
        f.Choice("arch", "Разрядность", entry.Architecture, new[] { "Авто", "x64", "x86" });
        f.PathField("exe", "Исполняемый файл 1С", entry.Executable);
        if (entry.Version != "7.7") f.Note("Закреплённый файл имеет приоритет. " + PlatformSelector.Hint);
        f.Choice("client", "Клиент", entry.Client, new[] { "Авто", "Обычный режим", "Толстый управляемый", "Тонкий клиент" });
        f.Check("admin", "Флаг Windows «от администратора»", entry.RunAsAdmin);
        f.Note("В Linux клиент запускается от текущего пользователя. При переносе из Windows снимите флаг администратора и выберите нативный 1cv8 / 1cv8c. Серверное подключение: сервер/имя_базы.");
        f.Section("Параметры запуска"); f.Text("user", "Пользователь Предприятия", entry.UserName); f.Text("duser", "Пользователь Конфигуратора", entry.DesignerUser);
        f.Check("elogin", "Использовать сохранённое имя в Предприятии", entry.EnterpriseLogin); f.Check("dlogin", "Использовать сохранённое имя в Конфигураторе", entry.DesignerLogin);
        f.Password("password", "Пароль Предприятия на этот сеанс"); f.Password("dpassword", "Пароль Конфигуратора на этот сеанс");
        f.Text("args", "Дополнительные ключи", entry.ExtraArguments, true); f.PathField("epf", "Внешняя обработка", entry.ExternalProcessor);
        f.Choice("double", "Двойной щелчок", entry.DoubleClickAction, new[] { "Предприятие", "Конфигуратор", "Свойства", "Предприятие с параметрами" });
        f.Section("Расширенные параметры"); f.Text("lang", "Язык интерфейса /L", entry.Advanced.Language); f.Text("parameter", "Параметр запуска /C", entry.Advanced.StartupParameter); f.Text("area", "Область данных /Z", entry.Advanced.DataArea);
        f.Check("taxi", "Интерфейс Такси", entry.Advanced.Taxi); f.Check("cache", "Очистить кэш при запуске /ClearCache", entry.Advanced.ClearCache); f.Check("jobs", "Запретить задания файловой базы", entry.Advanced.DisableScheduledJobs);
        f.Check("repository", "Использовать хранилище конфигурации", entry.UseRepository); f.Text("repo", "Адрес хранилища", entry.Repository); f.Text("repouser", "Пользователь хранилища", entry.RepositoryUser); f.Password("repopass", "Пароль хранилища на сеанс");
        f.Section("Веб-публикация"); f.Choice("webspeed", "Скорость", entry.WebOptions.Speed, new[] { "По умолчанию", "Обычная", "Низкая", "Выбирать при запуске" });
        f.Choice("webauth", "HTTP-аутентификация", entry.WebOptions.Authentication, new[] { "По умолчанию", "Запрашивать", "Windows" }); f.Text("webuser", "HTTP-пользователь", entry.WebOptions.User);
        f.Choice("webproxy", "Прокси", entry.WebOptions.Proxy, new[] { "По умолчанию", "Без прокси", "Указать" }); f.Text("proxyhost", "Сервер прокси", entry.WebOptions.ProxyServer); f.Text("proxyport", "Порт", entry.WebOptions.ProxyPort.ToString()); f.Text("proxyuser", "Пользователь прокси", entry.WebOptions.ProxyUser);
        f.Section("Сведения"); f.Text("description", "Описание", entry.Description, true); f.Text("notes", "Заметки", entry.Notes, true); f.Text("cfgname", "Конфигурация", entry.ConfigurationName); f.Text("cfgversion", "Релиз базы", entry.ConfigurationVersion);
        f.Text("updurl", "HTTPS UpdInfo.txt", entry.UpdateInfoUrl); f.Check("localupd", "Использовать локальный UpdInfo.txt", entry.UseLocalUpdateInfo); f.PathField("updfile", "Локальный UpdInfo.txt", entry.LocalUpdateInfoFile);
        f.Check("protected", "Запретить удаление записи", entry.DisallowDelete); f.Check("favorite", "Избранное", entry.Favorite);
        f.Validate = () =>
        {
            if (string.IsNullOrWhiteSpace(f.Value("name"))) throw new ArgumentException("Укажите наименование базы.");
            if (f.Value("version").Trim() != "7.7") Need(PlatformSelector.Valid(f.Value("version")), "Укажите версию 8.x или оставьте поле пустым.");
            Need(V8iImporter.IsValidName(common ? entry.Name : f.Value("name")), "В наименовании нельзя использовать переводы строк.");
            if (f.Value("kind") == "File" && !Path.IsPathFullyQualified(f.Value("location"))) throw new ArgumentException("Для файловой базы нужен абсолютный путь Linux.");
            if (f.Value("kind") == "Server") Need(f.Value("location").LastIndexOf('/') > 0 && !f.Value("location").EndsWith('/'), "Серверное подключение: сервер/имя_базы.");
            if (f.Value("kind") == "Web" && (!Uri.TryCreate(f.Value("location"), UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https"))) throw new ArgumentException("Укажите HTTP/HTTPS-адрес веб-публикации.");
            LaunchArguments.Parse(f.Value("args")); if (!int.TryParse(f.Value("proxyport"), out var port) || port is < 1 or > 65535) throw new ArgumentException("Неверный порт прокси."); return true;
        };
        if (!await f.ShowDialog<bool>(owner ?? this)) return null;
        if (!common) { entry.Name = f.Value("name").Trim(); entry.Kind = f.Value("kind"); entry.Location = f.Value("location").Trim(); entry.Version = PlatformSelector.Normalize(f.Value("version")); }
        entry.Group = f.Value("group").Trim('/'); entry.Architecture = f.Value("arch"); entry.Executable = f.Value("exe"); entry.Client = f.Value("client"); entry.RunAsAdmin = f.Flag("admin");
        entry.UserName = f.Value("user"); entry.DesignerUser = f.Value("duser"); entry.EnterpriseLogin = f.Flag("elogin"); entry.DesignerLogin = f.Flag("dlogin"); entry.ExtraArguments = f.Value("args"); entry.ExternalProcessor = f.Value("epf"); entry.DoubleClickAction = f.Value("double");
        if (f.Value("password").Length > 0) entry.EnterpriseSecret = SecretStore.Protect(f.Value("password")); if (f.Value("dpassword").Length > 0) entry.DesignerSecret = SecretStore.Protect(f.Value("dpassword"));
        entry.Advanced.Language = f.Value("lang"); entry.Advanced.StartupParameter = f.Value("parameter"); entry.Advanced.DataArea = f.Value("area"); entry.Advanced.Taxi = f.Flag("taxi"); entry.Advanced.ClearCache = f.Flag("cache"); entry.Advanced.DisableScheduledJobs = f.Flag("jobs");
        entry.UseRepository = f.Flag("repository"); entry.Repository = f.Value("repo"); entry.RepositoryUser = f.Value("repouser"); if (f.Value("repopass").Length > 0) entry.RepositorySecret = SecretStore.Protect(f.Value("repopass"));
        entry.WebOptions.Speed = f.Value("webspeed"); entry.WebOptions.Authentication = f.Value("webauth"); entry.WebOptions.User = f.Value("webuser"); entry.WebOptions.Proxy = f.Value("webproxy"); entry.WebOptions.ProxyServer = f.Value("proxyhost"); entry.WebOptions.ProxyPort = int.Parse(f.Value("proxyport")); entry.WebOptions.ProxyUser = f.Value("proxyuser");
        entry.Description = f.Value("description"); entry.Notes = f.Value("notes"); entry.ConfigurationName = f.Value("cfgname"); entry.ConfigurationVersion = f.Value("cfgversion"); entry.UpdateInfoUrl = f.Value("updurl"); entry.UseLocalUpdateInfo = f.Flag("localupd"); entry.LocalUpdateInfoFile = f.Value("updfile"); entry.DisallowDelete = f.Flag("protected"); entry.Favorite = f.Flag("favorite"); return entry;
    }
    private async Task AddBase() { RequireEdit(); var entry = await EditEntry(new BaseEntry { Group = SelectedGroup, Version = State.Catalog.Settings.DefaultVersion }, "Добавить базу"); if (entry == null) return; State.Change(c => c.Bases.Add(entry)); Refresh(entry.Id); }
    private async Task AddGroup()
    {
        RequireEdit(); var f = new Dialog("Добавить группу", 600, 300); f.Text("path", "Путь группы", SelectedGroup.Length > 0 ? SelectedGroup + "/" : ""); f.Note("Вложенные группы разделяются символом /.");
        f.Validate = () => { if (string.IsNullOrWhiteSpace(f.Value("path").Trim('/'))) throw new ArgumentException("Введите путь группы."); return true; };
        if (await f.ShowDialog<bool>(this)) { string path = f.Value("path").Trim('/'); State.Change(c => { foreach (string parent in Parents(path)) if (!c.Groups.Any(g => g.Path == parent)) c.Groups.Add(new() { Path = parent }); }); Refresh(); }
    }
    private async Task Rename()
    {
        RequireEdit(); var row = Bases.SelectedItem as CatalogRow; if (row == null) return;
        var f = new Dialog("Переименовать", 600, 300); f.Text("name", row.IsGroup ? "Путь группы" : "Наименование", row.Entry?.Name ?? row.Group);
        f.Validate = () => Need(!string.IsNullOrWhiteSpace(f.Value("name")), "Введите наименование.");
        if (!await f.ShowDialog<bool>(this)) return;
        State.Change(c => { if (row.Entry != null) c.Bases.Single(b => b.Id == row.Entry.Id).Name = f.Value("name").Trim(); else { string next = f.Value("name").Trim('/'); foreach (var b in c.Bases.Where(b => b.Group == row.Group || b.Group.StartsWith(row.Group + "/", StringComparison.Ordinal))) b.Group = next + b.Group[row.Group.Length..]; foreach (var g in c.Groups.Where(g => g.Path == row.Group || g.Path.StartsWith(row.Group + "/", StringComparison.Ordinal))) g.Path = next + g.Path[row.Group.Length..]; } }, true); Refresh(row.Entry?.Id);
    }
    private async Task Duplicate() { RequireEdit(); var b = RequireBase().Copy(); b.Id = Guid.NewGuid().ToString(); b.Name += " — копия"; b.ListSources.Clear(); b.V8iFields.Clear(); b = await EditEntry(b, "Дублировать базу"); if (b == null) return; State.Change(c => c.Bases.Add(b)); Refresh(b.Id); }
    private async Task MoveToGroup()
    {
        RequireEdit(); var b = RequireBase(); var f = new Dialog("Переместить в группу", 600, 300); f.Choice("group", "Группа", b.Group, new[] { "" }.Concat(State.Catalog.Groups.Select(g => g.Path)));
        if (await f.ShowDialog<bool>(this)) { State.Change(c => c.Bases.Single(x => x.Id == b.Id).Group = f.Value("group")); Refresh(b.Id); }
    }
    private async Task Delete()
    {
        RequireEdit(); var row = Bases.SelectedItem as CatalogRow; if (row == null) return;
        if (row.Entry == null)
        {
            if (State.Catalog.Bases.Any(b => b.Group == row.Group || b.Group.StartsWith(row.Group + "/", StringComparison.Ordinal))) throw new InvalidOperationException("Сначала перенесите или удалите базы этой группы.");
            if (await Dialog.Confirm(this, "Удалить группу", row.Group)) { State.Change(c => c.Groups.RemoveAll(g => g.Path == row.Group || g.Path.StartsWith(row.Group + "/", StringComparison.Ordinal)), true); Refresh(); } return;
        }
        var b = row.Entry; if (b.DisallowDelete) throw new InvalidOperationException("В свойствах базы включён запрет удаления.");
        var f = new Dialog("Удаление · " + b.Name, 760, 470, "Удалить"); f.Note("По умолчанию удаляется только регистрация. Файлы базы сохраняются.");
        f.Check("file", "Также перенести файл 1Cv8.1CD в карантин", false).IsEnabled = State.Mode == "Разработчик" && b.Kind == "File" && b.Version != "7.7";
        f.Check("cache", "Также перенести кэш базы в карантин", false); f.Text("confirm", "Для файла введите имя базы");
        f.Note("Файл сохраняется в .VanBaz-Deleted рядом с базой. Кэш — в VanBaz.Quarantine. При частичной ошибке уже выполненная очистка кэша не отменяется."); f.Validate = () => Need(!f.Flag("file") || f.Value("confirm") == b.Name, "Введите точное имя базы.");
        if (!await f.ShowDialog<bool>(this)) return; if (State.IsCommon(b)) throw new InvalidOperationException("Общая регистрация управляется её исходным списком.");
        if (f.Flag("file") && State.Catalog.Bases.Any(other => other.Id != b.Id && other.Kind == "File" && Path.GetFullPath(other.Location) == Path.GetFullPath(b.Location))) throw new IOException("На этот файл ссылается другая регистрация.");
        DeletedBase? deleted = null; if (f.Flag("file")) { State.Store.Snapshot(); deleted = DeletedBaseService.Quarantine(b, Path.Combine(State.Store.Folder, "DeletedBases")); }
        try { State.Change(c => c.Bases.RemoveAll(x => x.Id == b.Id), true); } catch { if (deleted != null) DeletedBaseService.Restore(deleted); throw; }
        if (f.Flag("cache")) { if (CacheService.ClientsRunning()) throw new IOException("Регистрация удалена; кэш не изменён — завершите процессы 1С."); var folder = BaseProfileDirectories.Resolve(b, false); if (Directory.Exists(folder.Path)) CacheService.Move(folder, false); }
        Refresh();
    }
    private async Task ImportList()
    {
        RequireEdit(); string? path = await Dialog.Pick(this); if (path == null) return; var import = await Task.Run(() => V8iImporter.Read(path)); int added = 0;
        State.Change(c => added = V8iImporter.Merge(c, import), true); Refresh(); await Dialog.Info(this, "Импорт .v8i", "Добавлено: " + added + "\nПовторный ID не заменяет существующие свойства. Файлы баз не копируются.");
    }
    private async Task ExportList() { string? path = await Dialog.Pick(this, save: true, name: "VanBaz.v8i"); if (path != null) V8iImporter.Export(State.Catalog, path); }
    private async Task ImportCatalog()
    {
        RequireEdit(); var f = new Dialog("Импорт каталога ВанБаз", 770, 440); f.PathField("file", "Файл catalog.json"); f.Check("clear", "Снять закрепление Windows EXE и каталоги платформ Windows", true);
        f.Note("Текущий каталог будет заменён после создания снимка. ID, группы, избранное, история, темы и параметры сохраняются. Штатный список переподключается к текущему пользователю Linux. Пути к файлам баз нужно исправить отдельно; файлы баз не переносятся. Пароли Windows DPAPI в Linux не читаются. Исходный catalog.json не изменяется.");
        f.Validate = () => { _ = CatalogStore.Read(f.Value("file")); return true; }; if (!await f.ShowDialog<bool>(this)) return; State.ImportCatalog(f.Value("file"), f.Flag("clear")); ApplyTheme(); await State.ScanPlatforms(); Refresh();
    }
    private async Task ImportStartManager()
    {
        RequireEdit(); var f = new Dialog("Перенос из StartManager", 740, 410); f.PathField("settings", "Каталог SMSettings", folder: true); f.PathField("list", "Список .v8i"); f.Note("Будут перенесены новые ID, группы, поддерживаемые параметры и оформление. Существующие записи сохраняются; исходные файлы не меняются. Пути Windows потребуется исправить.");
        if (!await f.ShowDialog<bool>(this)) return; var imported = await Task.Run(() => StartManagerMigration.Prepare(State.Catalog, f.Value("settings"), f.Value("list")));
        if (!await Dialog.Confirm(this, "Результат переноса", imported.Migration!.Summary)) return; State.Replace(imported); ApplyTheme(); Refresh();
    }
    private async Task RefreshSources() { metadata.Clear(); State.RefreshOfficial(); if (!State.Store.HasPendingRecovery()) State.Change(_ => { }); await State.ScanPlatforms(); Refresh(); if (State.Notice.Length > 0) status.Text = State.Notice; }
    private Task Sources() => Dialog.Info(this, "Штатные источники 1С", string.Join("\n", new[] { "Личный список: " + CatalogReconciler.StandardList, "Конфигурации:" }.Concat(OfficialListSession.ConfigurationPaths).Concat(new[] { "Загруженные списки:" }).Concat(State.Official?.Sources ?? new List<string>()).Append(State.Notice)));
    private async Task SaveSnapshot() { RequireEdit(); var f = new Dialog("Сохранить снимок каталога", 620, 340); f.Text("name", "Описание"); f.Choice("platform", "Платформа", "Все", SnapshotService.Platforms); if (await f.ShowDialog<bool>(this)) { SnapshotService.Save(State.Store, State.Catalog, f.Value("name"), f.Value("platform")); status.Text = "Снимок сохранён."; } }
    private async Task Snapshots()
    {
        RequireEdit(); var f = new Dialog("Сохранённые снимки", 820, 600, "Закрыть"); var list = new ListBox { ItemsSource = SnapshotService.List(State.Store), MinHeight = 340, ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<SnapshotItem>((v, _) => new TextBlock { Text = v.Date + " · " + v.Description + " · " + v.Platform + " · баз " + v.Bases }) }; f.Element(list);
        f.Action("Восстановить выбранный…", async () => { if (list.SelectedItem is not SnapshotItem item) return; if (!await Dialog.Confirm(f, "Восстановление", "Восстановить снимок «" + item.Description + "»? Будет сохранён снимок текущего состояния. Содержимое баз не меняется.")) return; var restored = SnapshotService.Restore(State.Catalog, SnapshotService.Read(item.Path)); State.Replace(restored); ApplyTheme(); Refresh(); f.Close(true); });
        await f.ShowDialog<bool>(this);
    }
    private async Task Relocate()
    {
        RequireEdit(); var f = new Dialog("Замена путей файловых баз", 750, 420); f.Text("from", "Старый префикс пути"); f.PathField("to", "Новый каталог", folder: true); f.Note("Меняются строки подключения. Файлы информационных баз на диске не перемещаются.");
        f.Validate = () => Need(!string.IsNullOrWhiteSpace(f.Value("from")) && Path.IsPathFullyQualified(f.Value("to")), "Укажите старый префикс и абсолютный каталог Linux.");
        if (!await f.ShowDialog<bool>(this)) return;
        string from = f.Value("from").TrimEnd('/', '\\'), to = f.Value("to").TrimEnd('/'); var comparison = from.Contains(':') || from.Contains('\\') ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var changes = State.Catalog.Bases.Where(b => b.Kind == "File" && (b.Location.Equals(from, comparison) || b.Location.StartsWith(from + "\\", comparison) || b.Location.StartsWith(from + "/", comparison))).ToDictionary(b => b.Id, b => to + b.Location[from.Length..].Replace('\\', '/'));
        if (!await Dialog.Confirm(this, "План замены", string.Join("\n", State.Catalog.Bases.Where(b => changes.ContainsKey(b.Id)).Select(b => b.Name + ": " + b.Location + " → " + changes[b.Id])))) return;
        State.Change(c => { foreach (var b in c.Bases) if (changes.TryGetValue(b.Id, out var path)) b.Location = path; }, true); Refresh();
    }
    private async Task FormatNames()
    {
        RequireEdit(); var f = new Dialog("Форматировать наименования", 640, 350); f.Text("prefix", "Префикс"); f.Text("suffix", "Суффикс"); f.Check("trim", "Убрать пробелы по краям", true);
        if (!await f.ShowDialog<bool>(this)) return; var plan = State.Catalog.Bases.Where(b => !State.IsCommon(b)).ToDictionary(b => b.Id, b => f.Value("prefix") + (f.Flag("trim") ? b.Name.Trim() : b.Name) + f.Value("suffix"));
        if (await Dialog.Confirm(this, "План форматирования", string.Join("\n", State.Catalog.Bases.Where(b => plan.ContainsKey(b.Id)).Select(b => b.Name + " → " + plan[b.Id])))) { State.Change(c => { foreach (var b in c.Bases) if (plan.TryGetValue(b.Id, out var name)) b.Name = name; }, true); Refresh(); }
    }
    private async Task Reconcile()
    {
        RequireEdit(); var source = new Dialog("Согласовать список 1С", 730, 390); source.PathField("file", "Файл .v8i", CatalogReconciler.StandardList); source.Check("write", "Разрешить запись изменений в выбранный .v8i", false); source.Note("Перед применением будут показаны различия. Направление задаётся отдельно для каждой записи; исходные файлы сохраняются для восстановления.");
        if (!await source.ShowDialog<bool>(this)) return;
        var plan = CatalogReconciler.Prepare(State.Catalog, source.Value("file"), source.Flag("write")); var f = new Dialog("Различия списков", 940, 680, "Применить");
        var grid = new DataGrid { ItemsSource = plan.Rows, AutoGenerateColumns = false, MinHeight = 340, IsReadOnly = false };
        grid.Columns.Add(new DataGridTextColumn { Header = "Запись", Binding = new Avalonia.Data.Binding(nameof(ReconcileRow.Name)), Width = new DataGridLength(1, DataGridLengthUnitType.Star), IsReadOnly = true });
        grid.Columns.Add(new DataGridTextColumn { Header = "Различие", Binding = new Avalonia.Data.Binding(nameof(ReconcileRow.Change)), Width = new DataGridLength(180), IsReadOnly = true });
        grid.Columns.Add(new DataGridTemplateColumn { Header = "Действие", Width = new DataGridLength(230), CellTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<ReconcileRow>((row, _) => { var combo = new ComboBox { ItemsSource = plan.AllowedChoices, SelectedItem = row.Choice }; combo.SelectionChanged += (_, _) => row.Choice = combo.SelectedItem as string ?? "Пропустить"; return combo; }) });
        f.Element(grid); f.Action("Подробности выбранной записи", () => grid.SelectedItem is ReconcileRow row ? Dialog.Info(f, "Различие", row.Detail) : Task.CompletedTask); f.Note("Пропущенные строки не изменяются. Направление из отсутствующей записи удаляет её с другой стороны. Запись во внешний список доступна только при явном разрешении выше.");
        if (!await f.ShowDialog<bool>(this)) return;
        if (!await Dialog.Confirm(this, "Применить согласование", string.Join("\n", plan.Rows.Where(r => r.Choice != "Пропустить").Select(r => r.Name + " · " + r.Choice)))) return;
        var result = CatalogReconciler.Apply(State.Catalog, State.Store, plan); State.Reload(); Refresh(); if (result.Warning != null) await Dialog.Info(this, "Результат согласования", result.Warning);
    }
}
