# MLBB Overlay Controller

A Windows desktop app for running Mobile Legends: Bang Bang tournament broadcasts in OBS Studio. An operator manages the draft, triggers match events, and plays custom graphics through a single 1920 × 1080 Browser Source. A separate bracket screen tracks tournament results.

## Run from source

You’ll need Windows, the .NET 10 SDK, and the Microsoft Edge WebView2 Runtime for the overlay editor and bracket. To broadcast, run OBS Studio on the same PC.

From the repository root in PowerShell:

```powershell
cd .\overlay-controller-mlbb
dotnet build .\overlay-controller-mlbb.slnx
dotnet run --project .\overlay-controller-mlbb\overlay-controller-mlbb.csproj
```

You can also open [the solution](overlay-controller-mlbb/overlay-controller-mlbb.slnx) in Visual Studio with the **.NET desktop development** workload and .NET 10 support, then press **F5**. On first launch, the app creates its local data folders and applies its SQLite migrations.

## Get your first overlay into OBS

1. Start the controller and open **Connection settings**. Copy the Browser Source URL. The default is `http://127.0.0.1:5055/overlay`.
2. In your OBS scene, add a **Browser** source above the game capture. Paste the URL and set the width to **1920** and height to **1080**.
3. Before going live, click **Show test (3 seconds)** in the app. A test graphic should appear in OBS and clear itself. Keep the controller running while broadcasting.
4. Open **Controller**, enter two team names, and select **Open controller**. In **Draft Pick**, choose a hero for a player slot to update the draft graphic.

The local overlay server delivers graphics through SignalR. The separate OBS WebSocket connection provides connection status and automatic reconnection. To use it, enable the WebSocket server in OBS, enter its port (default `4455`) and password in **Connection settings**, then select **Save and connect**.

## Start menu

| Screen | What you can do |
| --- | --- |
| **Controller** | Load tournament profiles, set up teams and players, manage picks and bans, and trigger kills, objectives, postgame results, and ads. Use **Hide all overlays** for an immediate cut. Configure event timing, queue behavior, and hotkeys in Controller settings. |
| **Database** | Add, edit, and search heroes. Bulk-import artwork by naming files such as `Layla_icon.png`, `Layla_splash.png`, and `Layla_full.png`, then choosing **Import folder**. |
| **Design x Animation** | Build overlays with text, images, hero art, live placeholders, timers, video, and animations. **Preview animation** plays in the editor. **Play in OBS** saves the design and sends it to the live overlay. Share designs and their overlay assets using `.mlbbpack` files. |
| **Score / Bracket** | Enter teams in seed order to generate a single-elimination bracket with automatic byes. Rename teams or enter scores directly on match cards. Winners advance and the bracket is saved locally. |
| **About** | View the creator credit for Neiljan. |

## Rehearsal and troubleshooting

- **Preview without OBS.** Open `http://127.0.0.1:5055/overlay?bg=1&debug=1` in a browser while the app is running. This view adds a background, connection status, and placeholder cards for missing designs. Use the plain `/overlay` URL in OBS.
- **One event looks blank.** The app includes draft and multikill graphics. Other events need a saved design or a matching hand-coded template to appear on air. Check the design status in **Design x Animation**.
- **Every overlay looks blank.** Check the server status, copy the current URL again, and run the three-second test. Restart the app after changing the overlay server port.
- **Rehearsing with an incomplete roster.** **Test mode** fills empty placeholders with sample data, including on the OBS output. Turn it off before the live match.

## Local data and recovery

The app stores user data under `%APPDATA%\MlbbOverlay\`.

| Location | Contents |
| --- | --- |
| `app.db` | Hero records, profiles, teams, players, and saved overlay designs |
| `images\` | Hero art, team logos, and overlay media |
| `matchstate.json` and `matchstate.json.bak` | Current match and previous autosave |
| `settings.json` | Controller preferences, hotkeys, server settings, and the OBS password if configured. Keep this file private. |
| `webview2\` | Embedded browser profile, including the locally saved bracket |

Match autosave checks for changes every two seconds and saves again on exit. The status bar shows the last successful save or a retry warning. On startup, the app offers to restore a saved match and checks the previous save if the latest file is missing or unreadable.

## Project layout

The [WPF project](overlay-controller-mlbb/overlay-controller-mlbb/) uses C# and MVVM. `Views/` and `ViewModels/` contain the desktop screens, `Services/` coordinates match actions and overlay playback, and `Data/` contains the EF Core database context and migrations.

The [web assets](overlay-controller-mlbb/overlay-controller-mlbb/wwwroot/) include the OBS renderer in `overlay/`, built-in templates in `handcoded/`, the design editor in `editor/`, and the interactive bracket in `tournament/`.
