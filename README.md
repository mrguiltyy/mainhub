# GuIlty Account Manager

Roblox account manager — clean rewrite. No sketchy code, no external calls except Roblox APIs.

## Requirements
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Windows 10/11

## Build & Run

```
cd "GuIlty Account Manager"
dotnet restore
dotnet run
```

Or open `GuIlty Account Manager.sln` in Visual Studio 2022 and hit F5.

## Data Storage
Account data is stored in `%AppData%\GuIltyAccountManager\` encrypted with Windows DPAPI
(tied to your Windows user account — no passwords to manage).

## Local API Server
Disabled by default. When enabled, binds to `127.0.0.1` only.
Every request requires the token shown in Settings.

Endpoints: LaunchAccount, GetAccounts*, GetCookie*, GetField, SetField, GetAlias, SetAlias
(* disabled by default, opt-in in Settings)

## Themes
Dark Purple / Dark Red / All Black / Dark Blue — switch in Settings, saves automatically.

## Event automation (Instances tab)
1. Launch accounts and click **CASCADE** (all windows same size — required for synced clicks).
2. **TRADING** / **TP ALL** run saved click macros on every Roblox window using relative positions.
3. Calibrate once per macro: select macro → hover lead (top-left) window → **PICK CLICK** → **SAVE**.
4. **Record path**: toggle on, pick multiple clicks, **RUN PATH** replays on all accounts.
5. Macros saved in `%AppData%\GuIltyAccountManager\macros.json`.
