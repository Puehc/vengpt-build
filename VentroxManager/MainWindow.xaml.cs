using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using System.Windows.Controls;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows;
using System.Diagnostics;
using Microsoft.Win32;

namespace VentroxManager;

public partial class MainWindow : Window
{
    private static readonly HttpClient Roblox = new() { BaseAddress = new Uri("https://users.roblox.com/") };
    private readonly ObservableCollection<AccountItem> _accounts = new();
    private readonly ObservableCollection<AccountItem> _queue = new();
    private readonly string _settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ventrox", "settings.json");
    private string _placeId = "10449761463";
    private string _jobId = "";
    private string _selectedBrowserPath = "";
    private bool _loadingBrowserSettings;

    public MainWindow()
    {
        InitializeComponent();
        AccountsGrid.ItemsSource = _accounts; QueueGrid.ItemsSource = _queue;
        LoadSettings();
        ApplyLanguage(true);
        _ = RefreshBrowsersAsync(false);
        AccountsGrid.SelectionChanged += (_, _) => { };
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var choice = new AccountAddChoiceWindow { Owner = this };
        if (choice.ShowDialog() != true) return;
        if (choice.LoginSelected)
        {
            try
            {
                if (!OpenInSelectedBrowser("https://www.roblox.com/login"))
                    throw new InvalidOperationException(IsEnglish
                        ? "No supported browser was found. Select or install Chrome or Edge in Settings."
                        : "Поддерживаемый браузер не найден. Выберите или установите Chrome или Edge в настройках.");

                var continueAdding = MessageBox.Show(this,
                    IsEnglish
                        ? "Complete the Roblox sign-in in the Guest browser. When you are finished, return here and click OK to add the account by username."
                        : "Завершите вход в Roblox в гостевом браузере. После входа вернитесь сюда и нажмите OK, чтобы добавить аккаунт по Username.",
                    IsEnglish ? "Roblox sign-in" : "Вход в Roblox",
                    MessageBoxButton.OKCancel,
                    MessageBoxImage.Information);
                if (continueAdding == MessageBoxResult.OK)
                    AddUsernameDialog();
            }
            catch (Exception ex)
            {
                SetStatus((IsEnglish ? "Could not open browser: " : "Не удалось открыть браузер: ") + ex.Message);
            }
            return;
        }
        MessageBox.Show(this, "Вставка и извлечение Roblox cookie не поддерживаются: cookie предоставляет доступ к аккаунту. Используйте вход на официальном сайте Roblox.", "Cookie аккаунта", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void AddUsernameDialog()
    {
        var dialog = new Window { Title = "Добавить аккаунт", Width = 360, Height = 170, WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = this, ResizeMode = ResizeMode.NoResize, Background = System.Windows.Media.Brushes.White };
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = "Введите Roblox Username:", Margin = new Thickness(0,0,0,8), Foreground = System.Windows.Media.Brushes.Black });
        var input = new TextBox { Height = 28, Margin = new Thickness(0,0,0,12) };
        panel.Children.Add(input);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var add = new Button { Content = "Добавить", Width = 90, Margin = new Thickness(0,0,8,0), IsDefault = true };
        var cancel = new Button { Content = "Отмена", Width = 90, IsCancel = true };
        add.Click += (_, _) => { dialog.DialogResult = true; dialog.Close(); };
        buttons.Children.Add(add); buttons.Children.Add(cancel); panel.Children.Add(buttons); dialog.Content = panel;
        if (dialog.ShowDialog() != true) return;
        var name = input.Text.Trim().TrimStart('@');
        if (string.IsNullOrWhiteSpace(name)) { SetStatus("Username не указан."); return; }
        if (_accounts.Any(a => a.Username.Equals(name, StringComparison.OrdinalIgnoreCase))) { SetStatus("Этот аккаунт уже добавлен."); return; }
        _accounts.Add(new AccountItem { Username = name, Status = "Добавлен", Added = DateTime.Now.ToString("dd.MM.yyyy HH:mm") });
        UpdateCounts(); Log("Добавлен аккаунт: " + name); SetStatus("Аккаунт добавлен. Факт авторизации не проверялся.");
    }

    private async void Check_Click(object sender, RoutedEventArgs e)
    {
        if (_accounts.Count == 0) { SetStatus("Список аккаунтов пуст."); return; }
        foreach (var item in _accounts) item.Status = "Проверяется";
        AccountsGrid.Items.Refresh();
        int valid = 0;
        foreach (var group in _accounts.ToList().Chunk(100))
        {
            try
            {
                var response = await Roblox.PostAsJsonAsync("v1/usernames/users", new { usernames = group.Select(x => x.Username).ToArray(), excludeBannedUsers = false });
                response.EnsureSuccessStatusCode();
                var data = await response.Content.ReadFromJsonAsync<RobloxLookup>();
                var found = data?.Data?.Select(x => x.RequestedUsername).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in group) { item.Status = found.Contains(item.Username) ? "Валидный" : "Невалидный"; if (item.Status == "Валидный") valid++; }
            }
            catch { foreach (var item in group) item.Status = "Ошибка проверки"; }
        }
        AccountsGrid.Items.Refresh(); UpdateCounts(); SetStatus($"Проверка завершена. Найдено имён: {valid} из {_accounts.Count}."); Log("Проверка usernames завершена.");
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var selected = AccountsGrid.SelectedItems.Cast<AccountItem>().ToList();
        foreach (var item in selected) { _accounts.Remove(item); _queue.Remove(item); }
        UpdateCounts(); SetStatus($"Удалено: {selected.Count}");
    }

    private void QueueAdd_Click(object sender, RoutedEventArgs e)
    {
        var selected = AccountsGrid.SelectedItems.Cast<AccountItem>().ToList();
        int added = 0;
        foreach (var item in selected.Where(x => x.Status == "Валидный")) if (!_queue.Contains(item)) { _queue.Add(item); added++; }
        SetStatus($"В очередь добавлено: {added}. Невалидные и непроверенные аккаунты не добавляются.");
    }

    private void Run_Click(object sender, RoutedEventArgs e)
    {
        var place = PlaceIdBox.Text.Trim();
        if (!long.TryParse(place, out _)) { SetStatus(IsEnglish ? "Enter a valid Place ID." : "Укажите корректный Place ID."); return; }
        var entered = JobIdBox.Text.Trim();
        var job = ExtractJobId(entered) ?? entered;
        if (string.IsNullOrWhiteSpace(job)) { SetStatus(IsEnglish ? "Enter a Job ID or supported server link." : "Укажите Job ID или поддерживаемую ссылку на сервер."); return; }
        JobIdBox.Text = job;
        _placeId = place; _jobId = job;
        Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
        File.WriteAllText(_settingsPath, JsonSerializer.Serialize(new AppSettings(_placeId, _jobId, _selectedBrowserPath)));
        var target = $"https://www.roblox.com/games/start?placeId={Uri.EscapeDataString(place)}&gameInstanceId={Uri.EscapeDataString(job)}";
        try
        {
            if (!OpenInSelectedBrowser(target)) { SetStatus(IsEnglish ? "Microsoft Edge or Google Chrome was not found. Install one to open Roblox in Guest mode." : "Не найден Microsoft Edge или Google Chrome. Установите один из них для открытия Roblox в гостевом режиме."); return; }
            SetStatus(IsEnglish ? "Opening the selected Roblox server in a separate Guest browser session." : "Открываю выбранный сервер Roblox в отдельном гостевом сеансе браузера.");
        }
        catch (Exception ex) { SetStatus((IsEnglish ? "Could not open Roblox: " : "Не удалось открыть Roblox: ") + ex.Message); }
    }

    private void QueueRemove_Click(object sender, RoutedEventArgs e)
    { foreach (var item in QueueGrid.SelectedItems.Cast<AccountItem>().ToList()) _queue.Remove(item); SetStatus("Выбранные аккаунты удалены из очереди."); }
    private void QueueClear_Click(object sender, RoutedEventArgs e) { _queue.Clear(); SetStatus("Очередь очищена."); }
    private void OpenGame_Click(object sender, RoutedEventArgs e)
    {
        if (!long.TryParse(_placeId, out _)) { SetStatus("Некорректный Place ID в настройках."); return; }
        if (!OpenInSelectedBrowser($"https://www.roblox.com/games/{_placeId}")) { SetStatus(IsEnglish ? "Microsoft Edge or Google Chrome was not found." : "Не найден Microsoft Edge или Google Chrome."); return; }
        SetStatus(IsEnglish ? "Roblox opened in a separate Guest browser session." : "Страница Roblox открыта в отдельном гостевом сеансе браузера.");
    }

    private void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!long.TryParse(PlaceIdBox.Text.Trim(), out _)) { SetStatus(IsEnglish ? "Place ID must be a number." : "Place ID должен быть числом."); return; }
        _placeId = PlaceIdBox.Text.Trim();
        var entered = JobIdBox.Text.Trim();
        _jobId = ExtractJobId(entered) ?? entered;
        JobIdBox.Text = _jobId;
        Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
        File.WriteAllText(_settingsPath, JsonSerializer.Serialize(new AppSettings(_placeId, _jobId, _selectedBrowserPath)));
        SetStatus(IsEnglish ? "Settings saved." : "Настройки сохранены.");
    }

    private bool OpenInSelectedBrowser(string url)
    {
        var browser = BrowserBox?.SelectedItem as BrowserOption;
        var path = browser?.Path;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
        var exe = Path.GetFileName(path).ToLowerInvariant();
        var mode = exe switch { "firefox.exe" => "-private-window", "opera.exe" => "--private", "vivaldi.exe" => "--incognito", _ => "--guest" };
        Process.Start(new ProcessStartInfo(path, mode + " \"" + url + "\"") { UseShellExecute = false });
        return true;
    }

    private async void RefreshBrowsers_Click(object sender, RoutedEventArgs e) => await RefreshBrowsersAsync(true);

    private void Browser_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingBrowserSettings || BrowserBox?.SelectedItem is not BrowserOption selected) return;
        _selectedBrowserPath = selected.Path;
    }

    private async Task RefreshBrowsersAsync(bool showStatus)
    {
        if (BrowserBox == null) return;
        _loadingBrowserSettings = true;
        if (RefreshBrowsersButton != null) RefreshBrowsersButton.IsEnabled = false;
        if (BrowserScanStatus != null) BrowserScanStatus.Text = IsEnglish ? "Searching all fixed drives for browsers..." : "Поиск браузеров на всех локальных дисках...";
        try
        {
            var found = await Task.Run(DiscoverBrowsers);
            BrowserBox.ItemsSource = found;
            var preferred = found.FirstOrDefault(x => x.Path.Equals(_selectedBrowserPath, StringComparison.OrdinalIgnoreCase)) ?? found.FirstOrDefault(x => x.Name == "Google Chrome") ?? found.FirstOrDefault();
            BrowserBox.SelectedItem = preferred;
            _selectedBrowserPath = preferred?.Path ?? "";
            if (BrowserScanStatus != null) BrowserScanStatus.Text = found.Count == 0 ? (IsEnglish ? "No supported browsers found." : "Поддерживаемые браузеры не найдены.") : (IsEnglish ? "Found " + found.Count + " browser(s). Chrome is preferred." : "Найдено браузеров: " + found.Count + ". Chrome выбран по умолчанию.");
            if (showStatus) SetStatus(IsEnglish ? "Browser scan complete: " + found.Count + " found." : "Поиск завершён: " + found.Count);
        }
        catch (Exception ex) { if (BrowserScanStatus != null) BrowserScanStatus.Text = ex.Message; }
        finally { _loadingBrowserSettings = false; if (RefreshBrowsersButton != null) RefreshBrowsersButton.IsEnabled = true; }
    }

    private static List<BrowserOption> DiscoverBrowsers()
    {
        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["chrome.exe"] = "Google Chrome",
            ["msedge.exe"] = "Microsoft Edge",
            ["brave.exe"] = "Brave",
            ["firefox.exe"] = "Mozilla Firefox",
            ["opera.exe"] = "Opera",
            ["vivaldi.exe"] = "Vivaldi"
        };
        var found = new Dictionary<string, BrowserOption>(StringComparer.OrdinalIgnoreCase);

        void AddPath(string? candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate)) return;
            try
            {
                candidate = Environment.ExpandEnvironmentVariables(candidate.Trim().Trim('"'));
                if (Directory.Exists(candidate))
                {
                    foreach (var name in labels.Keys)
                    {
                        var nested = Path.Combine(candidate, name);
                        if (File.Exists(nested)) AddPath(nested);
                    }
                    return;
                }
                if (!File.Exists(candidate)) return;
                var exeName = Path.GetFileName(candidate);
                if (labels.TryGetValue(exeName, out var label))
                    found[Path.GetFullPath(candidate)] = new BrowserOption(label, Path.GetFullPath(candidate));
            }
            catch { }
        }

        // Standard installation locations for system-wide and per-user installs.
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
        }.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        foreach (var root in roots)
        {
            AddPath(Path.Combine(root, "Google", "Chrome", "Application", "chrome.exe"));
            AddPath(Path.Combine(root, "Microsoft", "Edge", "Application", "msedge.exe"));
            AddPath(Path.Combine(root, "BraveSoftware", "Brave-Browser", "Application", "brave.exe"));
            AddPath(Path.Combine(root, "Mozilla Firefox", "firefox.exe"));
            AddPath(Path.Combine(root, "Programs", "Opera", "opera.exe"));
            AddPath(Path.Combine(root, "Opera", "opera.exe"));
            AddPath(Path.Combine(root, "Vivaldi", "Application", "vivaldi.exe"));
            AddPath(Path.Combine(root, "Programs", "Vivaldi", "Application", "vivaldi.exe"));
        }

        // Windows App Paths registry entries cover custom install folders and other drives.
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                foreach (var exe in labels.Keys)
                {
                    using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exe);
                    AddPath(key?.GetValue(null) as string);
                }
            }
            catch { }
            try
            {
                using var hive = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, view);
                foreach (var exe in labels.Keys)
                {
                    using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exe);
                    AddPath(key?.GetValue(null) as string);
                }
            }
            catch { }
        }

        // Also check folders explicitly listed in PATH.
        var pathValue = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var folder in pathValue.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            foreach (var exe in labels.Keys)
                AddPath(Path.Combine(folder.Trim().Trim('"'), exe));

        return found.Values
            .OrderBy(x => x.Name == "Google Chrome" ? 0 : x.Name == "Microsoft Edge" ? 1 : 2)
            .ThenBy(x => x.Name)
            .ToList();
    }

    private static string? ExtractJobId(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        if (Guid.TryParse(input, out var direct)) return direct.ToString();
        if (Uri.TryCreate(input, UriKind.Absolute, out var uri))
        {
            var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
            foreach (var pair in query)
            {
                var parts = pair.Split('=', 2);
                if (parts.Length == 2 && new[] { "gameInstanceId", "jobId", "serverId", "serverInstanceId", "instanceId" }.Contains(Uri.UnescapeDataString(parts[0]), StringComparer.OrdinalIgnoreCase))
                {
                    var value = Uri.UnescapeDataString(parts[1]);
                    if (Guid.TryParse(value, out var id)) return id.ToString();
                    if (!string.IsNullOrWhiteSpace(value)) return value;
                }
            }
            var last = uri.Segments.LastOrDefault()?.Trim('/');
            if (Guid.TryParse(last, out var pathId)) return pathId.ToString();
        }
        return null;
    }

    private bool IsEnglish => LanguageBox?.SelectedIndex != 1;
    private void Language_Changed(object sender, SelectionChangedEventArgs e) => ApplyLanguage(IsEnglish);
    private void ApplyLanguage(bool english)
    {
        if (PageTitle == null) return;
        PageTitle.Text = english ? "Home" : "Главная";
        PageSubtitle.Text = english ? "Manage your accounts" : "Управление аккаунтами";
        var buttons = new Dictionary<string, string>
        {
            ["Home"]="Главная", ["Queue"]="Очередь", ["Settings"]="Настройки", ["About"]="О программе",
            ["Add account"]="Добавить аккаунт", ["Check accounts"]="Проверить аккаунты",
            ["Delete selected"]="Удалить выбранные", ["Run"]="Запустить",
            ["Remove from queue"]="Убрать из очереди", ["Clear queue"]="Очистить очередь",
            ["Open game page"]="Открыть страницу игры", ["Save settings"]="Сохранить настройки"
        };
        foreach (var b in FindVisualChildren<Button>(this))
        {
            var key = buttons.FirstOrDefault(p => p.Key == b.Content?.ToString());
            var en = buttons.Keys.FirstOrDefault(k => buttons[k] == b.Content?.ToString());
            if (english && en != null) b.Content = en;
            else if (!english && key.Key != null) b.Content = key.Value;
        }
        var texts = new Dictionary<string, string>
        {
            ["ACCOUNTS"]="СПИСОК АККАУНТОВ", ["ACCOUNT QUEUE"]="ОЧЕРЕДЬ АККАУНТОВ",
            ["Accounts: 0"]="Аккаунтов: 0", ["Event log"]="Журнал событий",
            ["Place ID"]="ID плейса", ["Job ID / RoQol link"]="Job ID / ссылка RoQol",
            ["Language"]="Язык", ["SETTINGS"]="НАСТРОЙКИ", ["GAME SETTINGS"]="НАСТРОЙКИ ИГРЫ"
        };
        foreach (var t in FindVisualChildren<TextBlock>(this))
        {
            var key = texts.FirstOrDefault(p => p.Value == t.Text);
            if (english && key.Key != null) t.Text = key.Key;
            else if (!english && texts.TryGetValue(t.Text, out var translated)) t.Text = translated;
        }
        foreach (var grid in FindVisualChildren<DataGrid>(this))
            foreach (var col in grid.Columns)
            {
                if (english && col.Header?.ToString() == "Статус") col.Header = "Status";
                else if (english && col.Header?.ToString() == "Добавлен") col.Header = "Added";
                else if (!english && col.Header?.ToString() == "Status") col.Header = "Статус";
                else if (!english && col.Header?.ToString() == "Added") col.Header = "Добавлен";
            }
        if (AccountCount != null) AccountCount.Text = english ? $"Accounts: {_accounts.Count}   •   In queue: {_queue.Count}" : $"Аккаунтов: {_accounts.Count}   •   В очереди: {_queue.Count}";
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T typed) yield return typed;
            foreach (var descendant in FindVisualChildren<T>(child)) yield return descendant;
        }
    }

    private void ShowView(string view, string title, string subtitle)
    {
        AccountsView.Visibility = view == "accounts" ? Visibility.Visible : Visibility.Collapsed;
        QueueView.Visibility = view == "queue" ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = view == "settings" ? Visibility.Visible : Visibility.Collapsed;
        AboutView.Visibility = view == "about" ? Visibility.Visible : Visibility.Collapsed;
        PageTitle.Text = title; PageSubtitle.Text = subtitle;
    }
    private void AccountsNav_Click(object s, RoutedEventArgs e) => ShowView("accounts", IsEnglish ? "Home" : "Главная", IsEnglish ? "Manage your accounts" : "Управление аккаунтами");
    private void QueueNav_Click(object s, RoutedEventArgs e) => ShowView("queue", IsEnglish ? "Queue" : "Очередь", IsEnglish ? "Manage queued accounts" : "Управление аккаунтами в очереди");
    private void SettingsNav_Click(object s, RoutedEventArgs e) => ShowView("settings", IsEnglish ? "Settings" : "Настройки", IsEnglish ? "Application settings" : "Настройки приложения");
    private void AboutNav_Click(object s, RoutedEventArgs e) => ShowView("about", IsEnglish ? "About" : "О программе", IsEnglish ? "Information and event log" : "Информация и журнал событий");
    private void UpdateCounts() => AccountCount.Text = IsEnglish ? $"Accounts: {_accounts.Count}   •   In queue: {_queue.Count}" : $"Аккаунтов: {_accounts.Count}   •   В очереди: {_queue.Count}";
    private void SetStatus(string message) => StatusText.Text = message;
    private void Log(string message) { if (LogBox != null) LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}\n"); }

    private void LoadSettings()
    {
        try { if (File.Exists(_settingsPath)) { var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_settingsPath)); if (s != null) { _placeId = s.PlaceId; _jobId = s.JobId ?? ""; _selectedBrowserPath = s.BrowserPath ?? ""; } } } catch { }
        PlaceIdBox.Text = _placeId;
        JobIdBox.Text = _jobId;
    }
    private sealed record AppSettings(string PlaceId, string? JobId = null, string? BrowserPath = null);
}


public sealed record BrowserOption(string Name, string Path);

public sealed class AccountAddChoiceWindow : Window
{
    public bool LoginSelected { get; private set; }
    public AccountAddChoiceWindow()
    {
        Title = "Добавить аккаунт"; Width = 390; Height = 205;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ResizeMode = ResizeMode.NoResize;
        Background = System.Windows.Media.Brushes.White;
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock { Text = "Выберите способ добавления аккаунта", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = System.Windows.Media.Brushes.Black, Margin = new Thickness(0,0,0,16) });
        var login = new Button { Content = "Логин и пароль (войти в браузере)", Height = 36, Margin = new Thickness(0,0,0,10) };
        var cookie = new Button { Content = "Cookie аккаунта", Height = 36, Margin = new Thickness(0,0,0,10) };
        var cancel = new Button { Content = "Отмена", Height = 30, Width = 90, HorizontalAlignment = HorizontalAlignment.Right, IsCancel = true };
        login.Click += (_, _) => { LoginSelected = true; DialogResult = true; };
        cookie.Click += (_, _) => { LoginSelected = false; DialogResult = true; Close(); };
        panel.Children.Add(login); panel.Children.Add(cookie); panel.Children.Add(cancel); Content = panel;
    }
}

public sealed class AccountItem : System.ComponentModel.INotifyPropertyChanged
{
    private string _status = "Не проверен";
    public string Username { get; set; } = "";
    public string Status { get => _status; set { _status = value; PropertyChanged?.Invoke(this, new(nameof(Status))); } }
    public string Added { get; set; } = "";
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
}
public sealed class RobloxLookup { public List<RobloxUser>? Data { get; set; } }
public sealed class RobloxUser { public string RequestedUsername { get; set; } = ""; }
