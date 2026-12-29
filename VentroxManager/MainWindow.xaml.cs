using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using System.Windows.Controls;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows;
using System.Diagnostics;

namespace VentroxManager;

public partial class MainWindow : Window
{
    private static readonly HttpClient Roblox = new() { BaseAddress = new Uri("https://users.roblox.com/") };
    private readonly ObservableCollection<AccountItem> _accounts = new();
    private readonly ObservableCollection<AccountItem> _queue = new();
    private readonly string _settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ventrox", "settings.json");
    private string _placeId = "10449761463";

    public MainWindow()
    {
        InitializeComponent();
        AccountsGrid.ItemsSource = _accounts; QueueGrid.ItemsSource = _queue;
        LoadSettings();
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
                Process.Start(new ProcessStartInfo("https://www.roblox.com/login") { UseShellExecute = true });
                MessageBox.Show(this, "Войдите на официальном сайте Roblox в открывшемся браузере. Приложение не получает и не сохраняет пароль. После входа вернитесь сюда и укажите Username.", "Вход через браузер", MessageBoxButton.OK, MessageBoxImage.Information);
                AddUsernameDialog();
            }
            catch (Exception ex) { SetStatus("Не удалось открыть браузер: " + ex.Message); }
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

    private void QueueRemove_Click(object sender, RoutedEventArgs e)
    { foreach (var item in QueueGrid.SelectedItems.Cast<AccountItem>().ToList()) _queue.Remove(item); SetStatus("Выбранные аккаунты удалены из очереди."); }
    private void QueueClear_Click(object sender, RoutedEventArgs e) { _queue.Clear(); SetStatus("Очередь очищена."); }
    private void OpenGame_Click(object sender, RoutedEventArgs e)
    {
        if (!long.TryParse(_placeId, out _)) { SetStatus("Некорректный Place ID в настройках."); return; }
        Process.Start(new ProcessStartInfo($"https://www.roblox.com/games/{_placeId}") { UseShellExecute = true });
        SetStatus("Открыта страница Roblox. Автоматический вход в аккаунты не выполняется.");
    }

    private void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!long.TryParse(PlaceIdBox.Text.Trim(), out _)) { SetStatus("Place ID должен быть числом."); return; }
        _placeId = PlaceIdBox.Text.Trim();
        Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
        File.WriteAllText(_settingsPath, JsonSerializer.Serialize(new AppSettings(_placeId)));
        SetStatus("Настройки сохранены.");
    }

    private void ShowView(string view, string title, string subtitle)
    {
        AccountsView.Visibility = view == "accounts" ? Visibility.Visible : Visibility.Collapsed;
        QueueView.Visibility = view == "queue" ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = view == "settings" ? Visibility.Visible : Visibility.Collapsed;
        AboutView.Visibility = view == "about" ? Visibility.Visible : Visibility.Collapsed;
        PageTitle.Text = title; PageSubtitle.Text = subtitle;
    }
    private void AccountsNav_Click(object s, RoutedEventArgs e) => ShowView("accounts", "Аккаунты", "Добавление, импорт и проверка Roblox usernames");
    private void QueueNav_Click(object s, RoutedEventArgs e) => ShowView("queue", "Очередь", "Управление аккаунтами в очереди");
    private void SettingsNav_Click(object s, RoutedEventArgs e) => ShowView("settings", "Настройки", "Параметры Roblox");
    private void AboutNav_Click(object s, RoutedEventArgs e) => ShowView("about", "О программе", "Информация и журнал событий");
    private void UpdateCounts() => AccountCount.Text = $"Аккаунтов: {_accounts.Count}   •   В очереди: {_queue.Count}";
    private void SetStatus(string message) => StatusText.Text = message;
    private void Log(string message) { if (LogBox != null) LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}\n"); }

    private void LoadSettings()
    {
        try { if (File.Exists(_settingsPath)) { var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_settingsPath)); if (s != null) _placeId = s.PlaceId; } } catch { }
        PlaceIdBox.Text = _placeId;
    }
    private sealed record AppSettings(string PlaceId);
}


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
        login.Click += (_, _) => { LoginSelected = true; DialogResult = true; Close(); };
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
