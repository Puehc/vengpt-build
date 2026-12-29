using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.IO;

namespace VentroxLicenseCenter;

public sealed class LicenseApiHost : IAsyncDisposable
{
    private WebApplication? _app;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string _adminKey = "";
    private string _dataFile = "";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    public bool IsRunning => _app is not null;
    public string BaseUrl { get; private set; } = "";

    public async Task StartAsync(int port, string adminKey)
    {
        if (IsRunning) throw new InvalidOperationException("Server already running.");
        if (string.IsNullOrWhiteSpace(adminKey) || adminKey.Length < 24) throw new InvalidOperationException("Admin API key must be at least 24 characters.");
        _adminKey = adminKey;
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VentroxLicenseCenter", "Data");
        Directory.CreateDirectory(folder);
        _dataFile = Path.Combine(folder, "licenses.json");
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
        var app = builder.Build();
        app.MapGet("/", () => Results.Ok(new { service = "Ventrox License API", version = "1.0" }));
        app.MapPost("/api/admin/licenses", async (HttpRequest req, CreateLicenseRequest body) =>
        {
            if (!IsAdmin(req)) return Results.Unauthorized();
            if (body.Days < 1 || body.Days > 36500 || body.Quantity < 1 || body.Quantity > 500) return Results.BadRequest(new { error = "Days 1..36500; quantity 1..500." });
            await _gate.WaitAsync(); try { var rows = await Load(); var created = new List<LicenseRecord>(); for (int i=0;i<body.Quantity;i++) { var now=DateTimeOffset.UtcNow; var row=new LicenseRecord { Key=MakeKey(), Plan=body.Plan ?? $"{body.Days} days", CreatedUtc=now, ExpiresUtc=body.Days>=36500 ? DateTimeOffset.MaxValue : now.AddDays(body.Days), Note=body.Note ?? "" }; rows.Add(row); created.Add(row); } await Save(rows); return Results.Ok(created.Select(PublicView.From)); } finally { _gate.Release(); }
        });
        app.MapGet("/api/admin/licenses", async (HttpRequest req) => { if (!IsAdmin(req)) return Results.Unauthorized(); await _gate.WaitAsync(); try { return Results.Ok((await Load()).Select(PublicView.From)); } finally { _gate.Release(); } });
        app.MapPost("/api/admin/licenses/{key}/revoke", async (HttpRequest req,string key) => await Update(req,key,x=>x.Revoked=true));
        app.MapPost("/api/admin/licenses/{key}/restore", async (HttpRequest req,string key) => await Update(req,key,x=>x.Revoked=false));
        app.MapPost("/api/admin/licenses/{key}/unbind", async (HttpRequest req,string key) => await Update(req,key,x=>{x.DeviceId=null;x.Revoked=false;}));
        app.MapPost("/api/license/activate", async (ActivateRequest body) =>
        {
            if (string.IsNullOrWhiteSpace(body.Key)||string.IsNullOrWhiteSpace(body.DeviceId)) return Results.BadRequest(new LicenseResponse(false,"Missing key or device ID."));
            await _gate.WaitAsync(); try { var rows=await Load(); var row=rows.FirstOrDefault(x=>x.Key==body.Key.Trim()); if(row is null)return Results.Ok(new LicenseResponse(false,"License not found.")); var failure=Validate(row,body.DeviceId); if(failure is not null)return Results.Ok(new LicenseResponse(false,failure)); if(row.DeviceId is null){row.DeviceId=body.DeviceId;await Save(rows);} return Results.Ok(new LicenseResponse(true,"License activated.",row.ExpiresUtc)); } finally {_gate.Release();}
        });
        app.MapPost("/api/license/validate", async (ValidateRequest body) =>
        {
            if (string.IsNullOrWhiteSpace(body.Key)||string.IsNullOrWhiteSpace(body.DeviceId)) return Results.BadRequest(new LicenseResponse(false,"Missing key or device ID."));
            await _gate.WaitAsync(); try { var row=(await Load()).FirstOrDefault(x=>x.Key==body.Key.Trim()); if(row is null)return Results.Ok(new LicenseResponse(false,"License not found.")); var failure=Validate(row,body.DeviceId); return Results.Ok(failure is null?new LicenseResponse(true,"License valid.",row.ExpiresUtc):new LicenseResponse(false,failure)); } finally {_gate.Release();}
        });
        await app.StartAsync(); _app=app; BaseUrl=$"http://127.0.0.1:{port}/";
    }

    private async Task<IResult> Update(HttpRequest req,string key,Action<LicenseRecord> change)
    { if(!IsAdmin(req))return Results.Unauthorized(); await _gate.WaitAsync(); try {var rows=await Load();var row=rows.FirstOrDefault(x=>x.Key==key);if(row is null)return Results.NotFound();change(row);await Save(rows);return Results.Ok(PublicView.From(row));}finally{_gate.Release();} }
    private bool IsAdmin(HttpRequest req)
    { if(!req.Headers.TryGetValue("X-Admin-Key",out var v))return false;var a=Encoding.UTF8.GetBytes(v.ToString());var b=Encoding.UTF8.GetBytes(_adminKey);return a.Length==b.Length&&CryptographicOperations.FixedTimeEquals(a,b); }
    private async Task<List<LicenseRecord>> Load()
    { if(!File.Exists(_dataFile))return new();await using var fs=File.OpenRead(_dataFile);return await JsonSerializer.DeserializeAsync<List<LicenseRecord>>(fs)??new(); }
    private async Task Save(List<LicenseRecord> rows)
    { var tmp=_dataFile+".tmp";await using(var fs=File.Create(tmp))await JsonSerializer.SerializeAsync(fs,rows,JsonOptions);File.Move(tmp,_dataFile,true); }
    private static string? Validate(LicenseRecord r,string device)
    { if(r.Revoked)return "License has been revoked.";if(DateTimeOffset.UtcNow>=r.ExpiresUtc)return "License has expired.";if(r.DeviceId is not null&&!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(r.DeviceId),Encoding.UTF8.GetBytes(device)))return "License is already bound to another PC.";return null; }
    private static string MakeKey(){var h=Convert.ToHexString(RandomNumberGenerator.GetBytes(20));return "VENTROX-"+string.Join("-",Enumerable.Range(0,4).Select(i=>h.Substring(i*10,10)));}
    public async Task StopAsync(){if(_app is null)return;var a=_app;_app=null;await a.StopAsync();await a.DisposeAsync();BaseUrl="";}
    public async ValueTask DisposeAsync(){await StopAsync();_gate.Dispose();}
    private sealed class LicenseRecord{public string Key{get;set;}="";public string Plan{get;set;}="";public DateTimeOffset CreatedUtc{get;set;}public DateTimeOffset ExpiresUtc{get;set;}public bool Revoked{get;set;}public string? DeviceId{get;set;}public string Note{get;set;}="";}
    public sealed record CreateLicenseRequest(int Days,int Quantity=1,string? Plan=null,string? Note=null);
    public sealed record ActivateRequest(string Key,string DeviceId);
    public sealed record ValidateRequest(string Key,string DeviceId);
    private sealed record LicenseResponse(bool Valid,string Message,DateTimeOffset? ExpiresUtc=null);
    private sealed record PublicView(string Key,string Plan,DateTimeOffset CreatedUtc,DateTimeOffset ExpiresUtc,bool Revoked,bool Bound,string Note){public static PublicView From(LicenseRecord x)=>new(x.Key,x.Plan,x.CreatedUtc,x.ExpiresUtc,x.Revoked,x.DeviceId is not null,x.Note);}
}
