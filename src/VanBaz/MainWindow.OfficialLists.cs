using System.IO;
using System.Windows;

namespace VanBaz;

public partial class MainWindow
{
    private bool useOfficialLists;
    private OfficialListSession? officialLists;
    private string officialListError = "";
    private Task<OfficialListSession>? officialRead;
    private async Task RefreshOfficialListsAsync()
    {
        if (!useOfficialLists || HasPendingCatalogRecovery()) return;
        const string operation = "official-list-read";
        if (!operations.Add(operation)) return;
        try
        {
            var additional = ListSourceService.Sources(catalog.Settings).Where(s => s.Enabled).ToList();
            officialRead = Task.Run(() => OfficialListSession.Load(additionalLists: additional));
            var session = await officialRead.WaitAsync(TimeSpan.FromSeconds(15));
            var refreshed = session.Refresh(catalog);
            if (File.Exists(store.FilePath)) store.Snapshot();
            store.Save(refreshed); catalog = refreshed; officialLists = session; officialListError = ""; BuildRows();
            int local = catalog.Bases.Count(b => b.Version != "7.7" && !session.Contains(b.Id));
            StatusText.Text = "Список 1С обновлён. Источников: " + session.Sources.Count
                + (local == 0 ? "" : ". Местных записей прежнего каталога: " + local)
                + (session.PersonalDuplicates == 0 ? "" : ". В ibases.v8i найдено дубликатов общих записей: " + session.PersonalDuplicates + " (Списки баз → Штатные источники).");
        }
        catch (Exception ex)
        {
            officialLists = null; officialListError = ex is TimeoutException ? "Источник не ответил за 15 секунд. Проверьте доступ к общему списку и нажмите F5." : ex.Message;
            StatusText.Text = "Список 1С не обновлён: " + officialListError + ". Сохранён прежний каталог. Подробности: Списки баз → Штатные источники.";
        }
        finally { operations.Remove(operation); }
    }
    private bool CleanOfficialDuplicates(Window owner)
    {
        if (officialLists is not { PersonalDuplicates: > 0 } session) return false;
        if (MessageBox.Show(owner,
            "В пользовательском ibases.v8i обнаружены дубликаты записей из общих списков (без External=1): " + session.PersonalDuplicates
            + ".\nИз-за них штатный стартер 1С может выдавать ошибки дублирования баз.\n\nОчистить дубликаты в ibases.v8i сейчас?\nЗаписи без личного переноса будут удалены из ibases.v8i, а перенесённые в другую группу — помечены как External=1. Резервная копия .bak будет сохранена автоматически.",
            "Очистка дубликатов в ibases.v8i", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes)
            return false;
        var result = session.CleanPersonalDuplicates(catalog, store);
        catalog = result.Catalog; BuildRows();
        StatusText.Text = session.Warning ?? $"Дубликаты в ibases.v8i очищены. Удалено: {result.Removed}, помечено External=1: {result.MarkedExternal}.";
        return true;
    }
    private FormDialog CreateOfficialListsDialog()
    {
        var f = new FormDialog("Штатные источники и личные настройки", 900, 620); f.Section("Список 1С");
        var path = f.Text("source", "Пользовательский список", officialLists?.UserList ?? CatalogReconciler.StandardList); path.IsReadOnly = true;
        f.Note("Добавление личной базы, изменение подключения, группы и порядка сохраняются в пользовательском ibases.v8i при выполнении действия. Избранное, заметки, пароли, история и оформление остаются в ВанБаз.");
        var sources = f.Text("sources", "Обнаруженные источники", officialLists == null ? officialListError.Length == 0 ? "Список ещё не прочитан." : officialListError : string.Join("\n", officialLists.Sources), true);
        sources.IsReadOnly = true; sources.Height = 105;
        f.Note("Общие списки читаются из CommonInfoBases (1cestart.cfg, 1cescmn.cfg, CommonCfgLocation) и из «Дополнительных списков баз по платформам» в настройках ВанБаз. Общие записи не копируются в пользовательский ibases.v8i. Личная группа и порядок общей базы записываются в ibases.v8i только при их изменении и с External=1.");
        if (officialLists is { PersonalDuplicates: > 0 } dupSession)
        {
            f.Note("Внимание: в пользовательском ibases.v8i обнаружены дубликаты общих записей (без External=1): " + dupSession.PersonalDuplicates + ". Очистите их, чтобы избежать ошибок дублирования в штатном стартере 1С.");
            f.ActionButton("Очистить дубликаты в ibases.v8i…", () => { if (CleanOfficialDuplicates(f)) f.SetError(StatusText.Text); });
        }
        int local = officialLists == null ? 0 : catalog.Bases.Count(b => b.Version != "7.7" && !officialLists.Contains(b.Id));
        f.Note("F5 перечитывает списки. При конфликте с другим приложением сохранение останавливается и предлагает обновить список. Снимки и возврат доступны через сервисное меню.");
        f.Note("Записи прежнего каталога, которых нет в источниках: " + local + ". Они сохранены локально. Их можно передать через «Согласовать со списком 1С»; изменение такой записи также регистрирует её в штатном списке. При первом чтении штатные свойства существующих ID берутся из 1С; прежний каталог сохраняется снимком.");
        f.SetAcceptText("Закрыть"); return f;
    }
    private void OfficialLists_Click(object sender, RoutedEventArgs e)
    { var f = CreateOfficialListsDialog(); f.Owner = SettingsOwner; f.ShowDialog(); }
    private async void ReloadOfficialLists_Click(object sender, RoutedEventArgs e)
    { if (operations.Count == 0) await RefreshOfficialListsAsync(); }
}
