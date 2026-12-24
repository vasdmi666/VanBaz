using System.Reflection;
using Avalonia.Controls;

namespace VanBaz.Desktop;

public sealed partial class MainWindow
{
    private readonly CancellationTokenSource backgroundUpdates = new();
    private async Task Updates()
    {
        RequireEdit(); var p = State.Catalog.Settings; var f = new Dialog("Обновления ВанБаз Linux", 800, 700, "Закрыть");
        f.Text("feed", "HTTPS-канал Linux", p.SourceSettings.GetValueOrDefault("Linux.UpdateFeed", "")); f.Check("startup", "Проверять канал при запуске", p.SourceSettings.GetValueOrDefault("Linux.CheckUpdates") == "1"); f.Check("download", "Автоматически загружать новый пакет", p.SourceSettings.GetValueOrDefault("Linux.DownloadUpdates") == "1");
        f.Note("Канал Windows здесь не используется. Для Linux нужен отдельный JSON с Product, Runtime, Version, Url, Size и Sha256. Архив должен находиться на том же HTTPS-источнике. Автозагрузка не устанавливает программу: замена и перезапуск требуют отдельного подтверждения.");
        f.Action("Сохранить настройки канала", () => { State.Change(c => { c.Settings.SourceSettings["Linux.UpdateFeed"] = f.Value("feed"); c.Settings.SourceSettings["Linux.CheckUpdates"] = f.Flag("startup") ? "1" : "0"; c.Settings.SourceSettings["Linux.DownloadUpdates"] = f.Flag("download") ? "1" : "0"; }); return Task.CompletedTask; });
        var result = new TextBox { IsReadOnly = true, AcceptsReturn = true, MinHeight = 120, TextWrapping = Avalonia.Media.TextWrapping.Wrap }; f.Element(result); LinuxUpdateInfo? available = null; string? downloaded = null;
        using var cancellation = new CancellationTokenSource(); var cancel = new Button { Content = "Отменить загрузку" }; cancel.Click += (_, _) => cancellation.Cancel(); f.Element(cancel);
        f.Action("Проверить канал", async () => { available = await LinuxUpdateFeed.Fetch(f.Value("feed"), State.Catalog.Settings, cancellation.Token); string currentVersion = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? Assembly.GetExecutingAssembly().GetName().Version!.ToString(3); result.Text = "Текущая версия: " + currentVersion + "\nВ канале: " + available.Version + "\nРазмер: " + available.Size.ToString("N0") + " байт\n" + available.Url; });
        f.Action("Загрузить пакет", async () => { available ??= await LinuxUpdateFeed.Fetch(f.Value("feed"), State.Catalog.Settings, cancellation.Token); downloaded = await LinuxUpdateFeed.Download(available, State.Store.Folder, State.Catalog.Settings, cancellation.Token); result.Text = "Пакет загружен; SHA-256 совпадает.\n" + downloaded; });
        f.Action("Установить загруженный пакет…", async () => { if (downloaded == null) throw new IOException("Сначала загрузите пакет."); string stage = await Task.Run(() => LinuxPackage.Prepare(downloaded, State.Store.Folder)); await InstallPrepared(stage, f); });
        f.Action("Установить доверенный TAR.GZ…", async () => { string? path = await Dialog.Pick(f); if (path == null) return; string stage = await Task.Run(() => LinuxPackage.Prepare(path, State.Store.Folder)); await InstallPrepared(stage, f); });
        f.Action("Сохранённые версии…", () => Versions(f)); f.Action("Открыть выпуски GitHub", () => Open("https://github.com/andrei-karpov/VanBaz/releases"));
        f.Note("Проверка состава и SHA-256 выявляет повреждение пакета, но не подтверждает его автора. Используйте доверенный источник. При установке сохраняется предыдущая версия приложения и снимок каталога; содержимое информационных баз не копируется и не откатывается."); await f.ShowDialog<bool>(this); cancellation.Cancel();
    }
    private async Task InstallPrepared(string stage, Window owner)
    {
        var package = LinuxPackage.Validate(stage);
        if (!await Dialog.Confirm(owner, "Установить ВанБаз " + package.Version, "Программа будет закрыта и перезапущена. Изменяются только файлы приложения; каталог и настройки остаются текущими. Более старая версия может не понимать новые настройки. Снимок каталога и прежние файлы программы будут сохранены отдельно.")) return;
        State.Change(_ => { }); State.Store.Snapshot(); using var installer = LinuxPackage.BeginInstall(stage, AppContext.BaseDirectory, State.Store.Folder); if (owner is Dialog d) d.Close(true); await Exit();
    }
    private Task Versions() => Versions(this);
    private async Task Versions(Window owner)
    {
        RequireEdit(); var f = new Dialog("Сохранённые версии ВанБаз Linux", 820, 600, "Закрыть"); var list = new ListBox { MinHeight = 300 }; f.Element(list);
        void RefreshVersions()
        {
            string root = Path.Combine(State.Store.Folder, "ProgramVersions-Linux"); list.ItemsSource = Directory.Exists(root) ? Directory.EnumerateDirectories(root).OrderByDescending(Directory.GetCreationTimeUtc).ToArray() : Array.Empty<string>();
        }
        RefreshVersions(); f.Action("Сохранить текущую версию", () => { LinuxPackage.ArchiveVersion(AppContext.BaseDirectory, State.Store.Folder); RefreshVersions(); return Task.CompletedTask; });
        f.Action("Добавить TAR.GZ…", async () => { string? path = await Dialog.Pick(f); if (path == null) return; string stage = await Task.Run(() => LinuxPackage.Prepare(path, State.Store.Folder)); LinuxPackage.ArchiveVersion(stage, State.Store.Folder); RefreshVersions(); });
        f.Action("Восстановить выбранную…", async () => { if (list.SelectedItem is not string source) return; LinuxPackage.Validate(source); string stage = LinuxPackage.ArchiveVersion(source, State.Store.Folder); await InstallPrepared(stage, f); }); f.Note("Восстанавливаются файлы приложения. Данные и настройки сохраняются; изменение версии не откатывает базы 1С."); await f.ShowDialog<bool>(owner);
    }
    private async Task CheckUpdateAtStartup()
    {
        var p = State.Catalog.Copy().Settings; string url = p.SourceSettings.GetValueOrDefault("Linux.UpdateFeed", ""); if (url.Length == 0 || p.SourceSettings.GetValueOrDefault("Linux.CheckUpdates") != "1") return;
        try
        {
            var update = await LinuxUpdateFeed.Fetch(url, p, backgroundUpdates.Token); var current = Assembly.GetExecutingAssembly().GetName().Version!;
            if (Version.Parse(update.Version) <= current) return;
            string message = "Доступен ВанБаз Linux " + update.Version + ". Откройте «Помощь → Обновления ВанБаз Linux».";
            if (p.SourceSettings.GetValueOrDefault("Linux.DownloadUpdates") == "1") message += " Пакет загружен: " + await LinuxUpdateFeed.Download(update, State.Store.Folder, p, backgroundUpdates.Token);
            if (!exiting) status.Text = message;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!exiting) status.Text = "Проверка обновлений Linux: " + ex.Message; }
    }
}
