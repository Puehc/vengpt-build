using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using System.Windows.Controls;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
using System.Diagnostics;

namespace VentroxManager;

public partial class MainWindow : Window
{
    private static readonly HttpClient Roblox = new() { BaseAddress = new Uri("https://users.roblox.com/") };
    private readonly ObservableCollection<AccountItem> _accounts = new();
    private readonly ObservableCollection<AccountItem> _queue = new();
    private readonly HttpClient _licenseHttp = new();
    private readonly string _deviceId = GetDeviceId();
    private readonly string _statePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ventrox", "license.dat");
    private readonly string _settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ventrox", "settings.json");
    private string _apiUrl = "http://127.0.0.1:7001/";
    private string _placeId = "10449761463";

    public MainWindow()
    {
        InitializeComponent();
        AccountsGrid.ItemsSource = _accounts; QueueGrid.ItemsSource = _queue;
        LoadSettings();
        AccountsGrid.SelectionChanged += (_, _) => { };
        Loaded += async (_, _) => await EnsureLicensed();
    }

    private async Task EnsureLicensed()
    {
        try
        {
            _licenseHttp.BaseAddress = new Uri(_apiUrl);
            var saved = LoadSaved();
            if (saved is not null)
            {
                using var check = await _licenseHttp.PostAsJsonAsync("api/license/validate", new { Key = saved, DeviceId = _deviceId });
                var result = await check.Content.ReadFromJsonAsync<LicenseResult>();
                if (result?.Valid == true) { Log("Лицензия проверена."); return; }
                if (File.Exists(_statePath)) File.Delete(_statePath);
                MessageBox.Show(result?.Message ?? "License validation failed.", "Ventrox license", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            var dialog = new LicenseWindow(_licenseHttp, _deviceId) { Owner = this };
            if (dialog.ShowDialog() != true) { Close(); return; }
            SaveProtected(dialog.ActivatedKey!); Log("Лицензия активирована.");
        }
        catch (Exception ex) { MessageBox.Show("Не удалось связаться с License Center.\n" + ex.Message, "Проверка лицензии", MessageBoxButton.OK, MessageBoxImage.Error); Close(); }
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var name = UsernameBox.Text.Trim().TrimStart('@');
        if (string.IsNullOrWhiteSpace(name)) { SetStatus("Введите Roblox username."); return; }
        if (_accounts.Any(x => x.Username.Equals(name, StringComparison.OrdinalIgnoreCase))) { SetStatus("Этот аккаунт уже добавлен."); return; }
        _accounts.Add(new AccountItem { Username = name, Status = "Не проверен", Added = DateTime.Now.ToString("dd.MM.yyyy HH:mm") });
        UsernameBox.Clear(); UpdateCounts(); Log("Добавлен аккаунт: " + name);
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*", Title = "Импорт usernames" };
        if (dlg.ShowDialog() != true) return;
        int added = 0;
        foreach (var raw in File.ReadAllLines(dlg.FileName))
        {
            var name = raw.Trim().TrimStart('@');
            if (name.Length == 0 || _accounts.Any(x => x.Username.Equals(name, StringComparison.OrdinalIgnoreCase))) continue;
            _accounts.Add(new AccountItem { Username = name, Status = "Не проверен", Added = DateTime.Now.ToString("dd.MM.yyyy HH:mm") }); added++;
        }
        UpdateCounts(); Log($"Импортировано аккаунтов: {added}"); SetStatus($"Добавлено: {added}");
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
        if (!Uri.TryCreate(ApiUrlBox.Text.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != "https" && uri.Host != "localhost")) { SetStatus("Укажи корректный HTTPS URL сервера (HTTP разрешён только для localhost)."); return; }
        if (!long.TryParse(PlaceIdBox.Text.Trim(), out _)) { SetStatus("Place ID должен быть числом."); return; }
        _apiUrl = uri.ToString().TrimEnd('/') + "/"; _placeId = PlaceIdBox.Text.Trim();
        Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
        File.WriteAllText(_settingsPath, JsonSerializer.Serialize(new AppSettings(_apiUrl, _placeId)));
        SetStatus("Настройки сохранены. Перезапусти приложение для повторной проверки лицензии.");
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
    private void SettingsNav_Click(object s, RoutedEventArgs e) => ShowView("settings", "Настройки", "Адрес сервера лицензий и Roblox Place ID");
    private void AboutNav_Click(object s, RoutedEventArgs e) => ShowView("about", "О программе", "Информация и журнал событий");
    private void UpdateCounts() => AccountCount.Text = $"Аккаунтов: {_accounts.Count}   •   В очереди: {_queue.Count}";
    private void SetStatus(string message) => StatusText.Text = message;
    private void Log(string message) { if (LogBox != null) LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}\n"); }

    private void LoadSettings()
    {
        try { if (File.Exists(_settingsPath)) { var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_settingsPath)); if (s != null) { _apiUrl = s.ApiUrl; _placeId = s.PlaceId; } } } catch { }
        ApiUrlBox.Text = _apiUrl; PlaceIdBox.Text = _placeId;
    }
    private string? LoadSaved()
    {
        if (!File.Exists(_statePath)) return null;
        try { var encrypted = Convert.FromBase64String(File.ReadAllText(_statePath)); return Encoding.UTF8.GetString(ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser)); } catch { return null; }
    }
    private void SaveProtected(string key)
    { Directory.CreateDirectory(Path.GetDirectoryName(_statePath)!); var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(key), null, DataProtectionScope.CurrentUser); File.WriteAllText(_statePath, Convert.ToBase64String(bytes)); }
    private static string GetDeviceId()
    { var raw = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography", "MachineGuid", null)?.ToString() ?? Environment.MachineName; return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("VENTROX|" + raw))); }
    private sealed record AppSettings(string ApiUrl, string PlaceId);
}

public sealed class AccountItem : System.ComponentModel.INotifyPropertyChanged
{
    private string _status = "Не проверен";
    public string Username { get; set; } = "";
    public string Status { get => _status; set { _status = value; PropertyChanged?.Invoke(this, new(nameof(Status))); } }
    public string Added { get; set; } = "";
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
}
public sealed class LicenseResult { public bool Valid { get; set; } public string Message { get; set; } = ""; }
public sealed class RobloxLookup { public List<RobloxUser>? Data { get; set; } }
public sealed class RobloxUser { public string RequestedUsername { get; set; } = ""; }

public sealed class LicenseWindow : Window
{
    private readonly HttpClient _http; private readonly string _device;
    private readonly TextBox _key = new() { Width = 340 };
    private readonly TextBlock _status = new() { Foreground = System.Windows.Media.Brushes.OrangeRed, TextWrapping = System.Windows.TextWrapping.Wrap, Margin = new Thickness(4) };
    public string? ActivatedKey { get; private set; }
    public LicenseWindow(HttpClient http, string device)
    {
        _http = http; _device = device; Title = "Ventrox activation"; Width = 440; Height = 260; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFrom("#10131A")!;
        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = "Activate Ventrox", FontSize = 22, FontWeight = FontWeights.Bold, Foreground = System.Windows.Media.Brushes.White, Margin = new Thickness(4,4,4,10) });
        panel.Children.Add(new TextBlock { Text = "Введи лицензионный ключ. Он будет сохранён для текущего пользователя Windows.", Foreground = System.Windows.Media.Brushes.LightGray, TextWrapping = System.Windows.TextWrapping.Wrap, Margin = new Thickness(4) });
        panel.Children.Add(_key); panel.Children.Add(_status);
        var button = new Button { Content = "Активировать", HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 110 };
        button.Click += async (_, _) => await Activate(); panel.Children.Add(button); Content = panel;
    }
    private async Task Activate()
    {
        try { _status.Text = "Проверка лицензии..."; using var response = await _http.PostAsJsonAsync("api/license/activate", new { Key = _key.Text.Trim(), DeviceId = _device }); var result = await response.Content.ReadFromJsonAsync<LicenseResult>(); if (result?.Valid == true) { ActivatedKey = _key.Text.Trim(); DialogResult = true; Close(); } else _status.Text = result?.Message ?? "Активация не удалась."; }
        catch (Exception ex) { _status.Text = "Сервер недоступен: " + ex.Message; }
    }
}
