using System.Net.Http;
using System.Net.Http.Json;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace VentroxLicenseCenter;

public partial class MainWindow : Window
{
    private readonly LicenseApiHost _host = new();
    private readonly HttpClient _http = new();
    private string _baseUrl = "http://127.0.0.1:7001/";
    private List<LicenseRow> _rows = new();
    public MainWindow(){InitializeComponent();UrlBox.Text=_baseUrl;}

    private async void Start_Click(object sender,RoutedEventArgs e)
    {
        try { if(!int.TryParse(PortBox.Text,out var port)||port<1024||port>65535)throw new InvalidOperationException("Port must be between 1024 and 65535.");await _host.StartAsync(port,ServerKeyBox.Password);_baseUrl=_host.BaseUrl;UrlBox.Text=_baseUrl;DashUrl.Text=_baseUrl;SetServerState(true);SetStatus("License API запущен."); }
        catch(Exception ex){SetStatus("Ошибка запуска: "+ex.Message);MessageBox.Show(ex.Message,"Ventrox License Center",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
    private async void Stop_Click(object sender,RoutedEventArgs e){await _host.StopAsync();SetServerState(false);SetStatus("Сервер остановлен.");}
    private void SetServerState(bool running){DashServer.Text=running?"Работает":"Остановлен";ServerStatus.Text=running?$"API слушает порт {PortBox.Text}":"Сервер остановлен";}

    private async void Generate_Click(object sender,RoutedEventArgs e)
    {
        try {if(!int.TryParse(DaysBox.Text,out var days)||days<1||!int.TryParse(QtyBox.Text,out var qty)||qty<1||qty>500)throw new InvalidOperationException("Укажи срок 1–36500 дней и количество 1–500.");ConfigureClient();using var response=await _http.PostAsJsonAsync("api/admin/licenses",new{Days=days,Quantity=qty,Plan=$"{days} days",Note=""});var body=await response.Content.ReadAsStringAsync();if(!response.IsSuccessStatusCode){SetStatus($"Ошибка API {(int)response.StatusCode}: {body}");return;}SetStatus($"Создано лицензий: {qty}");await Refresh();}
        catch(Exception ex){SetStatus(ex.Message);}
    }
    private void ConfigureClient(){var raw=UrlBox.Text.Trim();if(!Uri.TryCreate(raw,UriKind.Absolute,out var uri)||(uri.Scheme!="https"&&uri.Host!="localhost"&&uri.Host!="127.0.0.1"))throw new InvalidOperationException("Для удалённого сервера используй HTTPS. HTTP разрешён только локально.");_http.BaseAddress=new Uri(uri.ToString().TrimEnd('/')+"/");_http.DefaultRequestHeaders.Remove("X-Admin-Key");_http.DefaultRequestHeaders.Add("X-Admin-Key",AdminKeyBox.Password.Trim());}
    private async void Refresh_Click(object sender,RoutedEventArgs e)=>await Refresh();
    private async Task Refresh(){try{ConfigureClient();_rows=await _http.GetFromJsonAsync<List<LicenseRow>>("api/admin/licenses")??new();GridLicenses.ItemsSource=_rows;DashCount.Text=_rows.Count.ToString();SetStatus($"Загружено лицензий: {_rows.Count}");}catch(Exception ex){SetStatus("Не удалось загрузить: "+ex.Message);}}
    private async Task Action(string action){if(GridLicenses.SelectedItem is not LicenseRow row){SetStatus("Сначала выбери лицензию.");return;}try{ConfigureClient();using var response=await _http.PostAsync($"api/admin/licenses/{Uri.EscapeDataString(row.Key)}/{action}",null);if(!response.IsSuccessStatusCode){SetStatus($"Ошибка API: {(int)response.StatusCode}");return;}await Refresh();}catch(Exception ex){SetStatus(ex.Message);}}
    private async void Revoke_Click(object s,RoutedEventArgs e)=>await Action("revoke");
    private async void Restore_Click(object s,RoutedEventArgs e)=>await Action("restore");
    private async void Unbind_Click(object s,RoutedEventArgs e)=>await Action("unbind");
    private void Copy_Click(object s,RoutedEventArgs e){if(GridLicenses.SelectedItem is LicenseRow r){Clipboard.SetText(r.Key);SetStatus("Ключ скопирован.");}else SetStatus("Выбери лицензию.");}
    private void Show(string name,string title,string subtitle){DashboardView.Visibility=name=="dashboard"?Visibility.Visible:Visibility.Collapsed;LicensesView.Visibility=name=="licenses"?Visibility.Visible:Visibility.Collapsed;ServerView.Visibility=name=="server"?Visibility.Visible:Visibility.Collapsed;SettingsView.Visibility=name=="settings"?Visibility.Visible:Visibility.Collapsed;PageTitle.Text=title;PageSubtitle.Text=subtitle;}
    private void DashboardNav_Click(object s,RoutedEventArgs e)=>Show("dashboard","Обзор","Состояние сервера и статистика лицензий");
    private async void LicensesNav_Click(object s,RoutedEventArgs e){Show("licenses","Лицензии","Создание, отзыв, восстановление и отвязка лицензий");if(_host.IsRunning)await Refresh();}
    private void ServerNav_Click(object s,RoutedEventArgs e)=>Show("server","Сервер","Управление встроенным API");
    private void SettingsNav_Click(object s,RoutedEventArgs e)=>Show("settings","Настройки","Хранение базы лицензий");
    private void OpenData_Click(object s,RoutedEventArgs e){var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VentroxLicenseCenter","Data");Directory.CreateDirectory(path);Process.Start(new ProcessStartInfo(path){UseShellExecute=true});}
    private void SetStatus(string text)=>StatusText.Text=text;
    private async void Window_Closing(object? sender,System.ComponentModel.CancelEventArgs e){if(_host.IsRunning)await _host.StopAsync();}
}
public sealed class LicenseRow{public string Key{get;set;}="";public string Plan{get;set;}="";public DateTimeOffset CreatedUtc{get;set;}public DateTimeOffset ExpiresUtc{get;set;}public bool Revoked{get;set;}public bool Bound{get;set;}public string Note{get;set;}="";}
