using System.Diagnostics;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.Templates;

namespace VanBaz.Desktop;

public sealed partial class MainWindow
{
    private Task Launch(bool designer) => LaunchCopy(RequireBase().Copy(), designer, sessionClient.SelectedItem as string ?? "Авто");
    private async Task LaunchCopy(BaseEntry entry, bool designer, string client, Window? owner = null)
    {
        if (designer) RequireEdit();
        if (entry.Kind == "File" && (!Path.IsPathFullyQualified(entry.Location) || !Directory.Exists(entry.Location))) throw new IOException("Каталог файловой базы не найден. Исправьте путь Linux в свойствах записи.");
        if (entry.Kind == "Web" && entry.WebOptions.Speed == "Выбирать при запуске")
        {
            var f = new Dialog("Скорость соединения", 500, 300, "Запустить"); f.Choice("speed", "Скорость", "Обычная", new[] { "Обычная", "Низкая" }); if (!await f.ShowDialog<bool>(owner ?? this)) return; entry.WebOptions.Speed = f.Value("speed");
        }
        if (State.Catalog.Settings.ConnectionMode == "/IBName") (State.Official ?? throw new IOException("Штатный список не подключён.")).ValidateLaunchName(entry);
        string mode = designer ? "Конфигуратор" : "Предприятие";
        if (State.Catalog.Settings.MonitorRepeatedLaunch && LaunchBehavior.Running(State.Catalog.History, entry.Id, mode) != null && !await Dialog.Confirm(owner ?? this, "Повторный запуск", "Через ВанБаз уже открыт процесс этой базы в режиме «" + mode + "». Открыть ещё один?")) return;
        var plan = LaunchService.Build(LaunchService.ApplyDefaultCredentials(entry.Copy(), State.Catalog.Settings), designer, client, State.Platforms, connectionMode: State.Catalog.Settings.ConnectionMode, starter: State.Starter);
        using var process = LaunchService.Start(plan); DateTime? started = null; try { started = process.StartTime; } catch (InvalidOperationException) { }
        State.Change(c => { var b = c.Bases.FirstOrDefault(b => b.Id == entry.Id); if (b != null) b.LastLaunch = DateTime.Now; c.History.Insert(0, new() { BaseId = entry.Id, Name = entry.Name, Mode = mode, Time = DateTime.Now, ProcessId = process.Id, ProcessStarted = started }); c.History = c.History.Take(200).ToList(); });
        Refresh(entry.Id); status.Text = "Запущено: " + entry.Name + " · " + mode;
        switch (State.Catalog.Settings.AfterLaunchAction)
        {
            case "Свернуть в панель задач": WindowState = WindowState.Minimized; break;
            case "Свернуть в трей": if (TrayConfirmed) Hide(); else { WindowState = WindowState.Minimized; status.Text += ". Скрытие в трей включается после проверки значка в настройках."; } break;
            case "Закрыть ВанБаз": await Exit(); break;
        }
    }
    private async Task LaunchParameters(bool designer)
    {
        var b = await EditEntry(RequireBase().Copy(), "Параметры на один запуск", true); if (b != null) await LaunchCopy(b, designer, b.Client);
    }
    private async Task AssignVersion()
    {
        RequireEdit(); var b = RequireBase();
        if (b.Version == "7.7" || State.IsCommon(b)) throw new InvalidOperationException("Назначить версию можно только для личной регистрации 8.x.");
        var f = new Dialog("Назначить версию", 620, 360);
        f.Choice("version", "Платформа", b.Version.Length == 0 ? "Авто" : b.Version, State.Platforms.Select(p => p.Version).Prepend("8.3").Prepend("Авто"));
        f.Choice("arch", "Разрядность", b.Architecture, new[] { "Авто", "x64", "x86" });
        f.Note("«Авто» включает подбор версии. Полный номер закрепляет релиз. Привязка к прежнему исполняемому файлу будет снята.");
        if (!await f.ShowDialog<bool>(this)) return;
        State.Change(c =>
        {
            var entry = c.Bases.Single(x => x.Id == b.Id);
            entry.Version = f.Value("version") == "Авто" ? "" : f.Value("version");
            entry.Architecture = f.Value("arch"); entry.Executable = "";
        });
        Refresh(b.Id);
    }
    private async Task Platforms()
    {
        await State.ScanPlatforms(); var f = new Dialog("Установленные платформы 1С", 850, 600, "Закрыть");
        var list = new ListBox { ItemsSource = State.Platforms, MinHeight = 330, ItemTemplate = new FuncDataTemplate<PlatformInfo>((p, _) => new TextBlock { Text = p.Display + "\n" + p.Directory + "\n" + (p.ThickClient ? "Предприятие / Конфигуратор" : "") + (p.ThinClient ? " · Тонкий клиент" : "") }) }; f.Element(list);
        f.Note(State.Notice); f.Action("Открыть каталог платформы", () => { if (list.SelectedItem is PlatformInfo p) LinuxIntegration.Open(p.Directory); return Task.CompletedTask; }); await f.ShowDialog<bool>(this);
    }
    private async Task Profiles()
    {
        var entry = RequireBase(); var f = new Dialog("Профили запуска · " + entry.Name, 760, 600, "Закрыть");
        var list = new ListBox { MinHeight = 280 }; f.Element(list);
        void RefreshProfiles() => list.ItemsSource = State.Catalog.LaunchProfiles.Where(p => p.AppliesTo(entry)).ToList(); RefreshProfiles();
        f.Action("Создать профиль из свойств базы…", async () => { RequireEdit(); var copy = await EditEntry(entry.Copy(), "Профиль запуска", true, f); if (copy == null) return; var name = new Dialog("Имя профиля", 540, 300); name.Text("name", "Имя", entry.Name + " · Предприятие"); name.Check("designer", "Конфигуратор", false); name.Check("bound", "Закрепить за этой базой", true); if (!await name.ShowDialog<bool>(f)) return; var profile = LaunchProfile.From(copy, name.Flag("designer"), copy.Client); profile.Name = name.Value("name"); profile.BaseId = name.Flag("bound") ? entry.Id : ""; State.Change(c => c.LaunchProfiles.Add(profile)); RefreshProfiles(); });
        f.Action("Запустить выбранный профиль", async () => { if (list.SelectedItem is not LaunchProfile p) return; var copy = p.Apply(entry); await LaunchCopy(copy, p.Designer, p.Client, f); if (!exiting) f.Close(true); });
        f.Action("Удалить профиль…", async () => { RequireEdit(); if (list.SelectedItem is LaunchProfile p && await Dialog.Confirm(f, "Удалить профиль", p.Name)) { State.Change(c => c.LaunchProfiles.RemoveAll(x => x.Id == p.Id)); RefreshProfiles(); } });
        f.Action("Экспортировать профиль…", async () => { if (list.SelectedItem is LaunchProfile p) { string? path = await Dialog.Pick(f, save: true, name: "launch-profile.json"); if (path != null) LaunchProfileExchange.Export(p, path); } });
        f.Action("Импортировать профиль…", async () => { RequireEdit(); string? path = await Dialog.Pick(f); if (path == null) return; var p = LaunchProfileExchange.Import(path); State.Change(c => c.LaunchProfiles.Add(p)); RefreshProfiles(); }); await f.ShowDialog<bool>(this);
    }
    private async Task Commands()
    {
        var f = new Dialog("Команды и примеры параметров", 820, 650, "Закрыть"); var list = new ListBox { MinHeight = 260, ItemTemplate = new FuncDataTemplate<CommandPreset>((c, _) => new TextBlock { Text = c.Name + " · " + c.Kind + "\n" + c.Description }) }; f.Element(list);
        void RefreshCommands() => list.ItemsSource = State.Catalog.Commands.ToList(); RefreshCommands();
        async Task Edit(CommandPreset? previous)
        {
            RequireEdit(); var d = new Dialog("Команда", 740, 530); d.Text("name", "Название", previous?.Name ?? ""); d.Choice("kind", "Вид", previous?.Kind ?? "Параметры 1С", new[] { "Параметры 1С", "Внешняя команда" }); d.PathField("exe", "Исполняемый файл", previous?.Target ?? ""); d.PathField("directory", "Рабочий каталог", previous?.WorkingDirectory ?? "", folder: true); d.Text("args", "Параметры", previous?.Arguments ?? "", true); d.Note("Внешняя команда запускается напрямую без оболочки. Программы и сценарии должны иметь право исполнения. В примерах 1С используются поддерживаемые дополнительные ключи.");
            if (!await d.ShowDialog<bool>(f)) return; var command = new CommandPreset { Name = d.Value("name"), Kind = d.Value("kind"), Target = d.Value("exe"), WorkingDirectory = d.Value("directory"), Arguments = d.Value("args") }; if (command.Kind == "Параметры 1С") LaunchArguments.Parse(command.Arguments);
            State.Change(c => { if (previous != null) c.Commands.RemoveAt(State.Catalog.Commands.IndexOf(previous)); c.Commands.Add(command); }); RefreshCommands();
        }
        f.Action("Добавить…", () => Edit(null)); f.Action("Изменить…", () => list.SelectedItem is CommandPreset p ? Edit(p) : Task.CompletedTask);
        f.Action("Применить / выполнить…", async () =>
        {
            if (list.SelectedItem is not CommandPreset command) return;
            if (command.Kind == "Параметры 1С") { var b = RequireBase().Copy(); b.ExtraArguments = command.Arguments; var copy = await EditEntry(b, "Параметры на один запуск", true, f); if (copy == null) return; await LaunchCopy(copy, false, copy.Client, f); if (!exiting) f.Close(true); }
            else { if (!Path.IsPathFullyQualified(command.Target) || !File.Exists(command.Target)) throw new IOException("Исполняемый файл не найден."); var plan = new ProcessStartInfo(command.Target) { UseShellExecute = false, WorkingDirectory = string.IsNullOrWhiteSpace(command.WorkingDirectory) ? Path.GetDirectoryName(command.Target)! : command.WorkingDirectory }; foreach (string a in RuntimePlatform.SplitArguments(command.Arguments)) plan.ArgumentList.Add(a); if (await Dialog.Confirm(f, "Выполнить внешнюю команду", LaunchService.Preview(plan))) Process.Start(plan); }
        });
        f.Action("Удалить…", async () => { RequireEdit(); if (list.SelectedItem is CommandPreset p && await Dialog.Confirm(f, "Удалить команду", p.Name)) { State.Change(c => c.Commands.RemoveAt(State.Catalog.Commands.IndexOf(p))); RefreshCommands(); } });
        await f.ShowDialog<bool>(this);
    }
    private Task BaseShortcut() => Shortcut(RequireBase());
    private Task ApplicationShortcut() => Shortcut(null);
    private async Task Shortcut(BaseEntry? entry)
    {
        RequireEdit(); string? path = await Dialog.Pick(this, save: true, name: entry == null ? "VanBaz.desktop" : "VanBaz-base.desktop"); if (path == null) return;
        LinuxIntegration.Shortcut(path, entry?.Name ?? "ВанБаз", State.Store.Folder, entry?.Id); status.Text = "Ярлык сохранён: " + path;
    }
    private async Task Processes()
    {
        var f = new Dialog("Процессы 1С", 800, 570, "Закрыть"); var list = new ListBox { MinHeight = 310 }; f.Element(list);
        void RefreshList() => list.ItemsSource = ClientProcesses.List(); RefreshList();
        f.Action("Обновить", () => { RefreshList(); return Task.CompletedTask; });
        f.Action("Завершить выбранный процесс…", async () => { RequireEdit(); if (list.SelectedItem is not ClientProcess process || !await Dialog.Confirm(f, "Завершить процесс", process + "\nНесохранённые данные сеанса могут быть потеряны.")) return; ClientProcesses.Close(process, true); RefreshList(); }); await f.ShowDialog<bool>(this);
    }
    private bool TrayConfirmed => tray != null && State.Catalog.Settings.SourceSettings.GetValueOrDefault("Linux.TrayConfirmed") == "1";
}
