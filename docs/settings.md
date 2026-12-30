# Settings file

`%LOCALAPPDATA%\MW3Mod\settings.ini`, re-read every 250 ms while the game runs, so edits
apply without a restart.

| Key | Meaning |
| --- | --- |
| `[FOV] Enabled` | 1 applies the override, 0 restores your own dvars |
| `[FOV] Affected` | 1 scales ADS with your FOV, 0 keeps the aiming FOV fixed |
| `[FOV] Value` | total hipfire FOV, clamped to 40..130 |
| `[Aim] Enabled` | 1 applies the aiming zoom, 0 leaves the weapon data alone |
| `[Aim] Zoom` | how much a 1x sight zooms, 1.0 = no zoom, 1.1 = default, 1.35 max |
| `[Aim] Flat` | 0 keeps scopes magnified, 1 gives every weapon the same zoom |
| `[Flinch] Enabled` | 1 applies the flinch scaling, 0 restores your own dvars |
| `[Flinch] Strength` | 0..1, how hard damage kicks the view. 1 = stock, 0 = no kick |
| `[Blur] Enabled` | 1 leaves the blur that lands with a hit, 0 removes it |
| `[Blur] Strength` | 0..1, how heavy that blur is. 1 = stock, 0 = the same as Enabled=0 |
| `[Recoil] Enabled` | 1 scales the gun's own kick, 0 leaves the weapon data alone |
| `[Recoil] Strength` | 0..1, how far the gun kicks when you fire. 1 = stock, 0 = no kick |
| `[Sway] Enabled` | 1 scales how far the gun drifts while aiming and moving, 0 leaves it untouched |
| `[Sway] Strength` | 0..1, how far the gun drifts. 1 = stock, 0 = no drift |
| `[Flash] Enabled` | 1 leaves the muzzle flash and its smoke puff, 0 removes both |
| `[Spread] Enabled` | 1 applies the spread scaling, 0 leaves the weapon data alone |
| `[Spread] Accuracy` | 0..1, how much of the hipfire cone is removed. 1 = every hipfire bullet through the crosshair |
| `[Spread] AimAccuracy` | 0..1, how much of the aimed cone is removed. 1 = every aimed bullet through the sight |
| `[Spread] Bloom` | 0..1, how much of the per-shot cone growth is removed. 1 = sustained fire stays as tight as the first shot |
| `[Viewmodel] Enabled` | 1 applies the three offsets below, 0 leaves the gun where the game puts it |
| `[Viewmodel] XOffset` | -1.5..3, pulls the gun in (negative) for the oversized side pose, pushes it out (positive) |
| `[Viewmodel] ZOffset` | -3..3, slides the gun left (negative) or right (positive) |
| `[Viewmodel] YOffset` | -3..3, slides the gun down (negative) or up (positive) |
| `[Crosshair] Enabled` | 1 applies the settings below, 0 restores your own dvars |
| `[Crosshair] Size` | 0.5..2.0, how large the crosshair is drawn. 1 = stock |
| `[Crosshair] Opacity` | 0..1, how solid the crosshair is. 1 = stock |
| `[Crosshair] Dynamic` | 1 lets the crosshair open up with your spread, 0 keeps it fixed |
| `[Crosshair] Show` | 0 hides the crosshair entirely |
| `[Crosshair] AlwaysShow` | 1 keeps the Sharp or Halo crosshair visible while aiming down sights, 0 lets it hide while aiming |
| `[Crosshair] Style` | 0 draws the game's own crosshair, 1 the same bars drawn by the mod, 2 a Halo-style ring |
| `[Coop] EndOnDeath` | 1 closes your game once a co-op match you joined is over for you, 0 leaves it open |
| `[Coop] SyncFix` | 1 keeps co-op in sync above 60 FPS, 0 turns that off |
| `[Startup] SkipIntro` | 1 launches straight to the main menu, 0 plays the opening movie. The manager writes this into `players2\config.cfg` |
| `[Game] Folder` | the game folder you picked in the manager |
| `[Update] CheckOnLaunch` | 1 checks GitHub Releases when the manager starts, 0 leaves it to the Check now button |
| `[Debug] LogEffectiveFov` | log each weapon's aim FOV when it changes |
| `[Debug] DvarScan` | log every step of the dvar lookup |
| `[Debug] BlurCalls` | log hit-blur hook calls |
| `[Debug] Recoil` | log recoil values |
| `[Debug] Sway` | log sway values |
| `[Debug] Spread` | log spread values |
| `[Debug] Viewmodel` | log viewmodel offsets |
| `[Debug] Crosshair` | log crosshair values |
| `[Debug] FrameTime` | log frame times |
| `[Debug] Network` | log co-op network traffic |

When the manager finds `Enabled=0`, it sets that group to stock values and puts the key back to 1. `[Aim]` and `[Flash]` keep theirs.

Logs: `%LOCALAPPDATA%\MW3Mod\Log`

- `runtime.log` (UTF-16): the game-side trail. It records the runtime version, game exe, settings path, hook setup, and FOV changes.
- `manager.log` (UTF-8): the manager-side trail. It records the Windows and .NET versions, game folder, installed runtime and renderers, settings saves, install and remove actions, and full exception details.
- `update.log` (UTF-8): the Inno Setup log from a silent update launch. Download and checksum failures are recorded in `manager.log`.

`settings.ini` stays in `%LOCALAPPDATA%\MW3Mod`, next to the `Log` folder. Logs from earlier builds are kept in `Log\legacy`. Share the current logs when reporting a problem. Logs include your Windows username and local paths, so review them before posting.

## Default file

```ini
[FOV]
Enabled=1
Affected=1
Value=90

[Aim]
Enabled=1
Flat=0
Zoom=1.1

[Flinch]
Enabled=1
Strength=1

[Blur]
Enabled=1
Strength=1

[Recoil]
Enabled=1
Strength=1

[Sway]
Enabled=1
Strength=1

[Flash]
Enabled=1

[Spread]
Enabled=1
Accuracy=0
AimAccuracy=0
Bloom=0

[Viewmodel]
Enabled=1
XOffset=0
ZOffset=0
YOffset=0

[Crosshair]
Enabled=1
Size=1
Opacity=1
Dynamic=0
Show=1
Style=0

[Coop]
EndOnDeath=0
SyncFix=1

[Startup]
SkipIntro=0

[Update]
CheckOnLaunch=1
```
