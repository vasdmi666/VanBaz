using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input.Platform;

namespace VanBaz.Desktop;

public sealed partial class MainWindow
{
    private string NewLog(string operation)
    {
        string folder = Path.Combine(State.Store.Folder, "Logs"); Directory.CreateDirectory(folder); return Path.Combine(folder, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + operation + ".log");
    }
    private static string LogText(string path) => !File.Exists(path) ? "Платформа не создала журнал." : new FileInfo(path).Length > 4 * 1024 * 1024 ? "Журнал больше 4 МБ. Откройте его отдельно: " + path : V8iImporter.ReadText(path);
    private async Task CreateBase()
    {
        RequireEdit(); var b = await EditEntry(new() { Group = SelectedGroup, Version = State.Catalog.Settings.DefaultVersion }, "Создать информационную базу", true); if (b == null) return;
        var f = new Dialog("Создание базы · " + b.Name, 760, 650, "Создать"); f.PathField("cf", "Шаблон CF (необязательно)"); f.Text("locale", "Локализация", "ru_RU");
        f.Section("Серверная база"); f.Choice("dbms", "СУБД", "PostgreSQL", new[] { "PostgreSQL", "MSSQLServer", "IBMDB2", "OracleDatabase" }); f.Text("dbserver", "Сервер СУБД"); f.Text("db", "Имя базы СУБД"); f.Text("dbuser", "Пользователь СУБД"); f.Password("dbpass", "Пароль СУБД на операцию"); f.Text("clusteruser", "Администратор кластера"); f.Password("clusterpass", "Пароль кластера на операцию"); f.Check("createdb", "Создать базу СУБД", true); f.Check("jobs", "Запретить регламентные задания", true);
        f.Note("Файловой базе нужен пустой каталог. После успешного создания регистрация будет добавлена в список. Если запись списка не удастся, созданная база останется на месте."); if (!await f.ShowDialog<bool>(this)) return;
        var server = b.Kind == "Server" ? new ServerCreationOptions(f.Value("dbms"), f.Value("dbserver"), f.Value("db"), f.Value("dbuser"), f.Value("dbpass"), f.Value("clusteruser"), f.Value("clusterpass"), f.Flag("createdb"), f.Flag("jobs")) : null;
        string log = NewLog("create"), result = log + ".result"; var plan = BaseCreation.Build(b, f.Value("cf"), f.Value("locale"), log, result, State.Platforms, server, State.Starter);
        if (!await Dialog.Confirm(this, "План создания", LaunchService.Preview(plan))) return;
        using var process = LaunchService.Start(plan); await process.WaitForExitAsync(); BaseCreation.RedactLog(log, BaseCreation.Connection(b, server));
        if (!BaseCreation.Succeeded(b, process.ExitCode, result)) throw new IOException("Создание не подтверждено платформой. Код: " + process.ExitCode + "\n" + LogText(log));
        State.Change(c => c.Bases.Add(b), true); Refresh(b.Id); await Dialog.Info(this, "База создана", b.Name + "\n" + LogText(log));
    }
    private async Task CheckBase()
    {
        RequireEdit(); var b = RequireBase(); var f = new Dialog("Тестирование · " + b.Name, 700, 410, "Начать"); f.Check("repair", "Исправлять ошибки (изменяет базу)", false); f.Check("refs", "Проверять ссылочную целостность", true); f.Check("backup", "Резервная копия создана отдельно", false); f.Note("Завершите сеансы базы. Снимки ВанБаз не содержат данные информационной базы. Автоматического отката исправлений нет."); f.Validate = () => Need(!f.Flag("repair") || f.Flag("backup"), "Подтвердите резервную копию перед исправлением.");
        if (!await f.ShowDialog<bool>(this)) return; string log = NewLog("check"); var plan = LaunchService.BuildCheck(LaunchService.ApplyDefaultCredentials(b.Copy(), State.Catalog.Settings), f.Flag("repair"), f.Flag("refs"), log, State.Platforms, State.Starter); if (!await Dialog.Confirm(this, "План проверки", LaunchService.Preview(plan))) return;
        using var process = LaunchService.Start(plan); await process.WaitForExitAsync(); await Dialog.Info(this, "Результат проверки", "Код платформы: " + process.ExitCode + "\nЖурнал: " + log + "\n\n" + LogText(log));
    }
    private async Task CheckFile()
    {
        RequireEdit(); var b = RequireBase(); if (b.Kind != "File") throw new IOException("Выберите файловую базу.");
        string? executable = State.Platforms.Select(p => Path.Combine(p.Directory, "chdbfl")).FirstOrDefault(File.Exists);
        var f = new Dialog("Проверка файла внешней утилитой", 730, 390, "Открыть"); f.PathField("exe", "Нативная утилита Linux", executable ?? ""); f.Note("Выберите установленную утилиту проверки файловой базы, совместимую с вашей платформой Linux. Windows EXE здесь не запускается. Путь 1Cv8.1CD будет скопирован в буфер обмена; файл и режим выбираются в утилите. Завершите сеансы; перед исправлением сделайте резервную копию.");
        if (!await f.ShowDialog<bool>(this)) return; string path = f.Value("exe"); if (!File.Exists(path) || path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw new IOException("Нужна установленная нативная утилита Linux."); if (Clipboard != null) await Clipboard.SetTextAsync(Path.Combine(b.Location, "1Cv8.1CD")); Process.Start(new ProcessStartInfo(path) { UseShellExecute = false });
    }
    private async Task InstallConfiguration()
    {
        RequireEdit(); var b = RequireBase(); var f = new Dialog("Установить CFU / CF · " + b.Name, 760, 450, "Обновить"); f.PathField("file", "Распакованный CFU / CF"); f.PathField("merge", "XML-настройки объединения"); f.Check("database", "После объединения обновить конфигурацию БД", false); f.Check("backup", "Резервная копия базы создана отдельно", false); f.Note("Завершите сеансы и проверьте допустимый исходный релиз. Обновление конфигурации БД меняет структуру и данные. Автоматического отката нет."); f.Validate = () => Need(f.Flag("backup"), "Подтвердите резервную копию.");
        if (!await f.ShowDialog<bool>(this)) return; string log = NewLog("update"); var plan = LaunchService.BuildUpdate(LaunchService.ApplyDefaultCredentials(b.Copy(), State.Catalog.Settings), f.Value("file"), f.Value("merge"), f.Flag("database"), log, State.Platforms, State.Starter); if (!await Dialog.Confirm(this, "План обновления", LaunchService.Preview(plan))) return;
        using var process = LaunchService.Start(plan); await process.WaitForExitAsync(); await Dialog.Info(this, "Результат обновления", "Код платформы: " + process.ExitCode + "\nАвтоматический откат не выполнялся.\nЖурнал: " + log + "\n\n" + LogText(log));
    }
    private async Task CheckRelease()
    {
        var b = RequireBase(); ReleaseInfo release;
        if (b.UseLocalUpdateInfo) release = ReleaseService.Parse(await File.ReadAllTextAsync(b.LocalUpdateInfoFile));
        else { string url = b.UpdateInfoUrl; if (url.Length == 0) url = State.Catalog.Configurations.FirstOrDefault(c => c.Id == b.ConfigurationId)?.InfoUrl ?? ""; release = await ReleaseService.Fetch(url, State.Catalog.Settings); }
        State.Change(c => { var entry = c.Bases.Single(x => x.Id == b.Id); entry.LatestRelease = release.Version; entry.ReleaseChecked = DateTime.Now; });
        await Dialog.Info(this, "Релиз конфигурации", b.Name + "\nТекущий релиз: " + b.ConfigurationVersion + "\nАктуальный: " + release.Version + "\nДата: " + release.Date + "\nС версий: " + release.FromVersions + "\n\nДоступность прямого перехода определяется исходными версиями обновления.");
    }
    private async Task Configurations()
    {
        RequireEdit(); var f = new Dialog("Конфигурации и релизы", 850, 650, "Закрыть"); var list = new ListBox { MinHeight = 280, ItemTemplate = new FuncDataTemplate<ConfigurationSource>((c, _) => new TextBlock { Text = c.Name + " · " + c.LatestVersion + "\n" + c.InfoUrl + "\n" + c.Status }) }; f.Element(list);
        void RefreshList() => list.ItemsSource = State.Catalog.Configurations.ToList(); RefreshList();
        async Task Edit(ConfigurationSource? old)
        {
            var value = old?.Copy() ?? new ConfigurationSource(); var d = new Dialog("Источник релизов", 750, 600); d.Text("name", "Конфигурация", value.Name); d.Text("url", "HTTPS UpdInfo.txt", value.InfoUrl); d.Text("short", "Короткое имя", value.ShortName); d.Text("edition", "Редакция", value.Edition); d.Text("platform", "Платформа без точки", value.Platform); d.Text("root", "Каталог дистрибутивов HTTPS", value.DownloadRoot);
            d.Note("Если адрес UpdInfo оставлен пустым, он формируется из короткого имени, редакции и платформы."); if (!await d.ShowDialog<bool>(f)) return;
            value.Name = d.Value("name"); value.ShortName = d.Value("short"); value.Edition = d.Value("edition"); value.Platform = d.Value("platform"); value.InfoUrl = d.Value("url"); value.DownloadRoot = d.Value("root"); if (value.InfoUrl.Length == 0) value.InfoUrl = ConfigurationService.GeneratedUrl(value); ConfigurationService.Https(value.InfoUrl);
            State.Change(c => { if (old == null) c.Configurations.Add(value); else c.Configurations[c.Configurations.FindIndex(x => x.Id == old.Id)] = value; }); RefreshList();
        }
        f.Action("Добавить…", () => Edit(null)); f.Action("Изменить…", () => list.SelectedItem is ConfigurationSource c ? Edit(c) : Task.CompletedTask);
        f.Action("Проверить выбранный", async () => { if (list.SelectedItem is not ConfigurationSource c) return; var release = await ReleaseService.Fetch(c.InfoUrl, State.Catalog.Settings); State.Change(x => { var item = x.Configurations.Single(x => x.Id == c.Id); item.LatestVersion = release.Version; item.ReleaseDate = release.Date; item.Checked = DateTime.Now; item.Error = ""; }); RefreshList(); });
        f.Action("Привязать к выбранной базе", () => { var b = RequireBase(); if (list.SelectedItem is ConfigurationSource c) State.Change(x => x.Bases.Single(x => x.Id == b.Id).ConfigurationId = c.Id); return Task.CompletedTask; });
        f.Action("Дистрибутивы…", async () => { if (list.SelectedItem is not ConfigurationSource source) return; var items = await ConfigurationService.Distributions(source, State.Catalog.Settings); var d = new Dialog("Дистрибутивы · " + source.Name, 800, 600, "Закрыть"); var choices = new ListBox { ItemsSource = items, MinHeight = 320 }; d.Element(choices); d.Action("Скачать выбранный…", async () => { if (choices.SelectedItem is not Distribution item) return; var destination = await Dialog.Pick(d, save: true, name: Path.GetFileName(item.File)); if (destination == null) return; var uri = ConfigurationService.DistributionUri(source.DownloadRoot, item.File); await ConfigurationService.Download(uri, destination, item.Size, State.Catalog.Settings, null, CancellationToken.None); await Dialog.Info(d, "Загрузка завершена", destination); }); await d.ShowDialog<bool>(f); });
        f.Action("Удалить…", async () => { if (list.SelectedItem is ConfigurationSource c && await Dialog.Confirm(f, "Удалить источник", c.Name)) { State.Change(x => x.Configurations.RemoveAll(x => x.Id == c.Id)); RefreshList(); } }); await f.ShowDialog<bool>(this);
    }
    private static bool Need(bool condition, string message) { if (!condition) throw new ArgumentException(message); return true; }
}
