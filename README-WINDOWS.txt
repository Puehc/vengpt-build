VENTROX MANAGER — WINDOWS

VentroxManager is a standalone Windows WPF application. It does not require license keys, a license server, account activation, or a separate License Center.

BUILD
- Install .NET 8 SDK on Windows: https://dotnet.microsoft.com/download/dotnet/8.0
- Extract the repository.
- Open PowerShell in the extracted folder.
- Run: .\build-windows.ps1
- The self-contained single-file executable is created at:
  VentroxManager\bin\Release\net8.0-windows\win-x64\publish\VentroxManager.exe

FEATURES
- Add Roblox usernames manually or import them from TXT.
- Check usernames through the public Roblox Users API.
- View statuses: Not checked, Checking, Valid, Invalid, or Check error.
- Only valid usernames can be added to the queue.
- Configure Roblox Place ID and open its public game page.
- Event log and account queue management.

IMPORTANT
- Username validation confirms that a public username exists; it does not verify an authenticated Roblox session.
- The application does not request or store Roblox passwords or cookies.
- Queue functions manage usernames only; they do not automate Roblox login or game joining.
