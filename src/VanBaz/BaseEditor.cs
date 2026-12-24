using System.IO;

namespace VanBaz;

public class BaseEditor : FormDialog
{
    private bool isCommonSource;
    public void UseCommonSource()
    {
        isCommonSource = true;
        foreach (string key in new[] { "name", "kind", "location", "server", "reference", "url", "version", "client", "wa" }) SetEnabled(key, false);
        Field("name").ToolTip = "Имя и подключение заданы общим списком. Личная группа, избранное и параметры ВанБаз доступны для изменения.";
    }
    public BaseEntry Result { get; private set; }
    private readonly List<ConfigurationSource> configurations;
    private readonly bool enableLegacy77;
    public BaseEditor(BaseEntry entry, List<PlatformInfo> platforms, List<string> groups, List<ConfigurationSource>? configurations = null, bool allowLock = false, bool enableLegacy77 = false, ParameterExamples? examples = null, Func<BaseEntry, System.Windows.Window, Task<BridgeResult?>>? metadataReader = null) : base("Свойства информационной базы", 690, 540)
    {
        this.configurations = configurations ?? new();
        this.enableLegacy77 = enableLegacy77;
        Result = entry;
        TopText("name", "Наименование", entry.Name);
        Section("1. Сведения");
        Text("description", "Комментарий", entry.Description);
        Text("notes", "Примечание", entry.Notes, true);
        Text("configversion", "Релиз конфигурации", entry.ConfigurationVersion);
        Text("configname", "Имя конфигурации", entry.ConfigurationName);
        bool readingMetadata = false;
        var detect = new System.Windows.Controls.Button { Content = "Определить версию…", HorizontalAlignment = System.Windows.HorizontalAlignment.Left, ToolTip = "Прочитать имя и релиз конфигурации через зарегистрированный COMConnector. Подключение выполняется только после подтверждения." };
        Element(detect);
        detect.Click += async (_, _) =>
        {
            if (readingMetadata || metadataReader == null || !Save()) return;
            try
            {
                readingMetadata = true; ((System.Windows.UIElement)Content).IsEnabled = false;
                var result = await metadataReader(Result.Copy(), this);
                if (result != null) { SetText("configname", result.Name); SetText("configversion", result.Version); }
            }
            catch (Exception ex) { SetError(ex.Message); }
            finally { readingMetadata = false; ((System.Windows.UIElement)Content).IsEnabled = true; }
        };
        Closing += (_, e) => { if (readingMetadata) { e.Cancel = true; SetError("Дождитесь завершения чтения конфигурации."); } };
        string Label(ConfigurationSource c) => c.Name + " [" + c.Id + "]";
        Choice("configsource", "Источник релизов", this.configurations.FirstOrDefault(c => c.Id == entry.ConfigurationId) is { } selected ? Label(selected) : "", new[] { "" }.Concat(this.configurations.Select(Label)));
        Text("updateurl", "Свой UpdInfo.txt", entry.UpdateInfoUrl);
        Choice("group", "Группа", entry.Group, groups, true);
        ActionButton("Выбрать группу…", () => { var picker = new GroupSelectionWindow(groups, Value("group")) { Owner = this }; if (picker.ShowDialog() == true) { var group = (System.Windows.Controls.ComboBox)Field("group"); group.Text = picker.SelectedGroup; } });
        Check("favorite", "В избранном", entry.Favorite);
        Heading("Используемая платформа");
        Choice("version", "Версия платформы", entry.Version, new[] { "8.3", "8.4", "8.5", "8.2", "8.1", "7.7" }.Concat(platforms.Select(p => p.Version)).Where(v => enableLegacy77 || v != "7.7").Distinct(), true);
        Choice("client", "Режим", entry.Client, new[] { "Авто", "Обычный режим", "Толстый клиент", "Толстый управляемый", "Тонкий клиент" });
        Choice("arch", "Разрядность", entry.Architecture, new[] { "Авто", "x64", "x86" });
        BrowseText("exe", "Исполняемый файл", entry.Executable, false, enableLegacy77 ? "Клиент 1С|1cv8.exe;1cv8c.exe;1cv7*.exe" : "Клиент 1С|1cv8.exe;1cv8c.exe");
        Note("Закреплённый файл имеет приоритет. " + PlatformSelector.Hint);
        Heading("Параметры запуска");
        var arguments = Text("args", "Доп. параметры", entry.ExtraArguments);
        (examples ?? ParameterExamples.Empty).Attach(this, arguments);
        BrowseText("epf", "Внешняя обработка", entry.ExternalProcessor, false, "Обработки и отчёты 1С|*.epf;*.erf|Все файлы|*.*");
        Section("2. Подключение");
        Choice("kind", "Тип базы", entry.Kind switch { "Server" => "На сервере 1С", "Web" => "Веб-публикация", _ => "В каталоге" }, new[] { "В каталоге", "На сервере 1С", "Веб-публикация" });
        BrowseText("location", "Каталог базы", entry.Kind == "File" ? entry.Location : "", true);
        string normalizedServer = entry.Location.Replace('\\', '/'); int serverDivider = normalizedServer.LastIndexOf('/'); var serverParts = serverDivider < 0 ? new[] { normalizedServer } : new[] { normalizedServer[..serverDivider], normalizedServer[(serverDivider + 1)..] };
        Text("server", "Кластер серверов", entry.Kind == "Server" ? serverParts[0] : "");
        Text("reference", "Имя базы на сервере", entry.Kind == "Server" && serverParts.Length == 2 ? serverParts[1] : "");
        Check("checkagent", "Перед запуском проверять версию агента сервера", entry.CheckServerAgent);
        Text("url", "Адрес публикации", entry.Kind == "Web" ? entry.Location : "");
        var web = entry.WebOptions ?? new();
        Choice("webspeed", "Скорость соединения", web.Speed, new[] { "По умолчанию", "Выбирать при запуске", "Обычная", "Низкая" });
        Choice("webauth", "Вход на веб-сервер", web.Authentication, new[] { "По умолчанию", "Windows", "Запрашивать" });
        Text("webuser", "Пользователь HTTP", web.User);
        Choice("webproxy", "Прокси тонкого клиента", web.Proxy, new[] { "По умолчанию", "Без прокси", "Указать" });
        Text("webproxyserver", "Сервер прокси", web.ProxyServer); Text("webproxyport", "Порт прокси", web.ProxyPort.ToString()); Text("webproxyuser", "Пользователь прокси", web.ProxyUser);
        void ConnectionState()
        {
            SetVisible("location", Value("kind") == "В каталоге");
            SetVisible("server", Value("kind") == "На сервере 1С"); SetVisible("reference", Value("kind") == "На сервере 1С");
            SetVisible("checkagent", Value("kind") == "На сервере 1С");
            SetVisible("url", Value("kind") == "Веб-публикация");
            foreach (string field in new[] { "webspeed", "webauth", "webuser", "webproxy", "webproxyserver", "webproxyport", "webproxyuser" }) SetVisible(field, Value("kind") == "Веб-публикация");
            foreach (string field in new[] { "webproxyserver", "webproxyport", "webproxyuser" }) SetEnabled(field, Value("webproxy") == "Указать");
        }
        ((System.Windows.Controls.ComboBox)Field("webproxy")).SelectionChanged += (_, _) => ConnectionState();
        ((System.Windows.Controls.ComboBox)Field("kind")).SelectionChanged += (_, _) => ConnectionState(); ConnectionState();
        Section("3. Аутентификация");
        Choice("wa", "Вход Windows", entry.WindowsAuthentication, new[] { "Авто", "Да", "Нет" });
        void FillLastUser(string targetKey, System.Windows.Controls.Button anchor)
        {
            var probe = Result.Copy();
            probe.Version = PlatformSelector.Normalize(Value("version"));
            probe.Kind = isCommonSource ? Result.Kind : Value("kind") switch { "На сервере 1С" => "Server", "Веб-публикация" => "Web", _ => "File" };
            var users = BaseProfileDirectories.ReadLastUsers(probe);
            if (users.Count == 0)
            {
                SetError("Не найдены последние пользователи в профиле 1С (lognhist.reg / def.usr). База ещё не открывалась на этом ПК.");
                return;
            }
            if (users.Count == 1)
            {
                SetText(targetKey, users[0]);
                SetError("");
                return;
            }
            var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (string u in users)
            {
                var item = new System.Windows.Controls.MenuItem { Header = new System.Windows.Controls.TextBlock { Text = u } };
                item.Click += (_, _) => { SetText(targetKey, u); SetError(""); };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }
        Heading("1С:Предприятие");
        Check("entlogin", "Использовать указанного пользователя", entry.EnterpriseLogin);
        Text("entuser", "Пользователь", entry.UserName);
        System.Windows.Controls.Button entLastUser = null!;
        entLastUser = RowButton("entuser", "Из 1С", "Подставить имя последнего пользователя из профиля базы 1С (lognhist.reg / def.usr)", () => FillLastUser("entuser", entLastUser));
        Password("entpass", "Пароль", entry.EnterpriseSecret, entry.EnterprisePasswordMissing);
        Heading("Конфигуратор");
        ActionButton("Скопировать логин и пароль из Предприятия", () =>
        {
            string entUser = Value("entuser"), entPass = PasswordText("entpass");
            if (entUser.Length == 0 && entPass.Length == 0) { SetError("В разделе «1С:Предприятие» не указаны логин и пароль."); return; }
            SetChecked("cfglogin", true);
            SetText("cfguser", entUser);
            SetPassword("cfgpass", entPass);
            SetError("");
        });
        Check("cfglogin", "Использовать указанного пользователя", entry.DesignerLogin);
        Text("cfguser", "Пользователь", entry.DesignerUser);
        System.Windows.Controls.Button cfgLastUser = null!;
        cfgLastUser = RowButton("cfguser", "Из 1С", "Подставить имя последнего пользователя из профиля базы 1С (lognhist.reg / def.usr)", () => FillLastUser("cfguser", cfgLastUser));
        Password("cfgpass", "Пароль", entry.DesignerSecret, entry.DesignerPasswordMissing);
        Note("Если поле «Пользователь» оставить пустым, при запуске подставится общий логин и пароль из настроек ВанБаз (если заданы).");
        Heading("Хранилище конфигурации");
        Check("repositoryuse", "Подключать хранилище в Конфигураторе", entry.UseRepository);
        Text("repository", "Адрес хранилища", entry.Repository);
        Text("repouser", "Пользователь", entry.RepositoryUser);
        Password("repopass", "Пароль", entry.RepositorySecret, entry.RepositoryPasswordMissing);
        Section("4. Прочие свойства");
        Choice("doubleclick", "Двойной щелчок", entry.DoubleClickAction, new[] { "Предприятие", "Предприятие с аутентификацией", "Предприятие с параметрами", "Конфигуратор", "Свойства" });
        Check("admin", "Запускать 1С от имени администратора", entry.RunAsAdmin);
        Note("Последний запуск: " + (entry.LastLaunch?.ToString("dd.MM.yyyy HH:mm") ?? "нет данных"));
        Note("Идентификатор: " + entry.Id);
        Note(entry.ListSources.Count == 0 ? "Источник списка не зафиксирован. Он появится после импорта или согласования." : "Источники регистрации:\n" + string.Join("\n", entry.ListSources));
        Check("nodelete", "Запретить удаление записи из списка", entry.DisallowDelete);
        Section("5. Блокировка");
        Element(new SessionLockPanel(entry.Copy(), allowLock));
        void AuthenticationState()
        {
            foreach (var name in new[] { "entuser", "entpass" }) SetEnabled(name, Flag("entlogin"));
            foreach (var name in new[] { "cfguser", "cfgpass" }) SetEnabled(name, Flag("cfglogin"));
            foreach (var name in new[] { "repository", "repouser", "repopass" }) SetEnabled(name, Flag("repositoryuse"));
        }
        foreach (string name in new[] { "entlogin", "cfglogin", "repositoryuse" })
        { var check = (System.Windows.Controls.CheckBox)Field(name); check.Checked += (_, _) => AuthenticationState(); check.Unchecked += (_, _) => AuthenticationState(); }
        AuthenticationState();
        void MetadataAvailability()
        {
            bool legacy = Value("version") == "7.7";
            bool supportsDefUsr = !legacy && Value("kind") != "Веб-публикация";
            entLastUser.Visibility = cfgLastUser.Visibility = supportsDefUsr ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
            detect.IsEnabled = metadataReader != null && Value("kind") != "Веб-публикация" && !legacy; detect.Visibility = legacy ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
            foreach (string field in new[] { "configversion", "configname", "configsource", "updateurl", "client", "arch", "epf", "wa", "repositoryuse", "repository", "repouser", "repopass" }) SetVisible(field, !legacy);
            SetSectionVisible("5. Блокировка", !legacy); SetEnabled("kind", !legacy);
        }
        Loaded += (_, _) => MetadataAvailability();
        ((System.Windows.Controls.ComboBox)Field("kind")).SelectionChanged += (_, _) => MetadataAvailability();
        Field("version").AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new System.Windows.Controls.TextChangedEventHandler((_, _) => MetadataAvailability()));
        ((System.Windows.Controls.ComboBox)Field("version")).SelectionChanged += (_, _) => Dispatcher.BeginInvoke(new Action(MetadataAvailability));
        MetadataAvailability(); Validate = () => !readingMetadata && Save();
    }
    public void UseNewNamePolicy(Preferences preferences)
    {
        if (!preferences.NewBaseNameFromFolder && !preferences.NewBaseNameWithDate) return;
        var name = (System.Windows.Controls.TextBox)Field("name");
        var folder = (System.Windows.Controls.TextBox)Field("location");
        string generated = name.Text;
        void Update()
        {
            if (name.Text != generated || Value("kind") != "В каталоге") return;
            string basis = preferences.NewBaseNameFromFolder && folder.Text.Trim().Length > 0 ? Path.GetFileName(folder.Text.Trim().TrimEnd('\\', '/')) : "Новая база";
            if (basis.Length == 0) basis = "Новая база";
            generated = basis + (preferences.NewBaseNameWithDate ? " " + DateTime.Today.ToString("dd.MM.yyyy") : ""); name.Text = generated;
        }
        folder.TextChanged += (_, _) => Update(); Update();
    }
    private bool Save()
    {
        string name = isCommonSource ? Result.Name : Value("name"), location = Value("location"), version = isCommonSource ? Result.Version : PlatformSelector.Normalize(Value("version")), exe = Value("exe").Trim('"');
        if (!V8iImporter.IsValidName(name)) return SetError("Укажите корректное наименование.");
        string kind = isCommonSource ? Result.Kind : Value("kind") switch { "На сервере 1С" => "Server", "Веб-публикация" => "Web", _ => "File" };
        if (isCommonSource) location = Result.Location;
        else
        {
            if (kind == "Server") location = Value("server") + "/" + Value("reference");
            if (kind == "Web") location = Value("url");
        }
        if (location.Length == 0 || location.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0) return SetError("Укажите адрес базы.");
        if (version == "7.7" && !enableLegacy77) return SetError("Включите поддержку 1С 7.7 в настройках программы → Окно и запуск.");
        if (version == "7.7" && (kind != "File" || exe.Length == 0)) return SetError("Для 7.7 укажите каталог базы и установленный 1cv7*.exe.");
        if (kind == "File" && !Path.IsPathFullyQualified(location)) return SetError("Нужен полный путь к каталогу базы.");
        if (kind == "Server") { location = location.Replace('\\', '/'); if (location.IndexOf('/') <= 0 || location.EndsWith('/')) return SetError("Формат подключения: сервер/имя_базы."); }
        if (kind == "Web" && (!Uri.TryCreate(location, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))) return SetError("Укажите адрес http:// или https://.");
        if (version != "7.7" && !PlatformSelector.Valid(version)) return SetError("Укажите версию платформы, например 8.3 или 8.3.27.1719.");
        if (exe.Length > 0 && (!Path.IsPathFullyQualified(exe) || !(new[] { "1cv8.exe", "1cv8c.exe" }.Contains(Path.GetFileName(exe), StringComparer.OrdinalIgnoreCase) || version == "7.7" && Path.GetFileName(exe).StartsWith("1cv7", StringComparison.OrdinalIgnoreCase) && Path.GetExtension(exe).Equals(".exe", StringComparison.OrdinalIgnoreCase)))) return SetError("Исполняемый файл: 1cv8.exe / 1cv8c.exe либо 1cv7*.exe для 7.7.");
        var args = LaunchService.SplitArguments(Value("args"));
        if (version != "7.7")
        {
            var parsed = LaunchArguments.Parse(Value("args"));
            if (parsed.Any(a => a.Secret || a.Key == "/N")) return SetError("Пользователь, пароль и код разрешения задаются в отдельных полях базы или профиля запуска, не в сохраняемой строке ключей.");
            var preview = new System.Diagnostics.ProcessStartInfo(); preview.ArgumentList.Add("ENTERPRISE"); LaunchArguments.Append(preview, Value("args"));
        }
        if (args.Any(a => new[] { "/F", "/S", "/WS", "/N", "/P", "/DumpIB", "/RestoreIB", "/DumpCfg", "/LoadCfg" }.Contains(a, StringComparer.OrdinalIgnoreCase))) return SetError("Подключение и вход задаются в своих разделах; операции резервирования в ВанБаз не поддерживаются.");
        Result.Name = name; Result.Kind = kind; Result.Location = location; Result.Version = version; Result.Executable = exe;
        Result.Group = Value("group").Trim('/', '\\').Replace('\\', '/'); Result.Description = Value("description"); Result.Notes = Value("notes"); Result.ConfigurationVersion = Value("configversion");
        if (Value("updateurl").Length > 0) ConfigurationService.Https(Value("updateurl"));
        Result.ConfigurationName = Value("configname"); Result.UpdateInfoUrl = Value("updateurl");
        Result.ConfigurationId = configurations.FirstOrDefault(c => c.Name + " [" + c.Id + "]" == Value("configsource"))?.Id ?? "";
        Result.Favorite = Flag("favorite"); Result.Client = isCommonSource ? Result.Client : Value("client"); Result.Architecture = Value("arch"); Result.ExtraArguments = Value("args"); Result.ExternalProcessor = Value("epf");
        Result.WindowsAuthentication = isCommonSource ? Result.WindowsAuthentication : Value("wa"); Result.EnterpriseLogin = Flag("entlogin"); Result.DesignerLogin = Flag("cfglogin");
        if (kind == "Web" && Value("webproxy") == "Указать" && (Value("webproxyserver").Length == 0 || !int.TryParse(Value("webproxyport"), out int proxyPort) || proxyPort is < 1 or > 65535)) return SetError("Укажите сервер прокси и порт от 1 до 65535.");
        Result.WebOptions = new() { Speed = Value("webspeed"), Authentication = Value("webauth"), User = Value("webuser"), Proxy = Value("webproxy"), ProxyServer = Value("webproxyserver"), ProxyPort = int.TryParse(Value("webproxyport"), out int port) ? port : 8080, ProxyUser = Value("webproxyuser") };
        Result.UserName = Value("entuser"); Result.DesignerUser = Value("cfguser");
        Result.EnterpriseSecret = Secret("entpass", Result.EnterpriseSecret); Result.DesignerSecret = Secret("cfgpass", Result.DesignerSecret);
        if (PasswordChanged("entpass")) Result.EnterprisePasswordMissing = false;
        if (PasswordChanged("cfgpass")) Result.DesignerPasswordMissing = false;
        Result.UseRepository = Flag("repositoryuse"); Result.Repository = Value("repository"); Result.RepositoryUser = Value("repouser"); Result.RepositorySecret = Secret("repopass", Result.RepositorySecret);
        if (PasswordChanged("repopass")) Result.RepositoryPasswordMissing = false;
        Result.DoubleClickAction = Value("doubleclick");
        Result.RunAsAdmin = Flag("admin"); Result.CheckServerAgent = Flag("checkagent"); Result.DisallowDelete = Flag("nodelete"); return true;
    }
}
