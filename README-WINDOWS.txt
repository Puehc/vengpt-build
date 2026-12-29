VENTROX — WINDOWS PACKAGE

Projects:
1) VentroxManager — Windows WPF client with license activation, account list, username import/check, queue management, settings and event log.
2) VentroxLicenseCenter — one WPF application combining License Manager GUI and the License API server. There is no separate LicenseServer app.

BUILD
- Install .NET 8 SDK on Windows: https://dotnet.microsoft.com/download/dotnet/8.0
- Extract the archive.
- Open PowerShell in the extracted folder.
- Run: .uild-windows.ps1
- Published EXE files are in each project bin\Release
et8.0-windows\win-x64\publish folder.

FIRST START
1) Start VentroxLicenseCenter.exe.
2) Open Server. Enter a long random admin key (at least 24 characters) and port 7001. Click Start server.
3) Open Licenses. Server URL should be http://127.0.0.1:7001. Enter the same admin key. Create licenses.
4) In VentroxManager Settings, configure the License API URL. For same PC use http://127.0.0.1:7001/ (the client currently permits HTTP only for localhost). For remote clients deploy behind HTTPS reverse proxy and use the public HTTPS URL.
5) Keep License Center running while clients validate licenses.

IMPORTANT LIMITATIONS / SECURITY
- The embedded API binds to 127.0.0.1 over HTTP only. For remote clients, place a properly configured HTTPS reverse proxy on the same server and proxy to 127.0.0.1:7001. Do not expose the embedded HTTP listener directly to the internet.
- License Center must remain running for client checks. Closing it stops the API. Data is stored under %LOCALAPPDATA%\VentroxLicenseCenter\Data\licenses.json.
- Ventrox Manager username check uses the public Roblox username lookup API. This confirms only that a username exists; it does NOT verify an authenticated Roblox session. No passwords or cookies are requested or stored.
- Queue functions add/remove valid usernames. “Open game page” opens the configured Roblox place page; it does not automate account login or game joining.
- The Roblox account manager is a functional account-list/queue UI prototype, not a complete automated Roblox session runner.
- This source has not been compiled in this environment. Build and test on Windows before distribution.
