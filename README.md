![MW3 Mod Manager](docs/images/banner.jpg)

# MW3 Mod Manager

Change the FOV, weapon feel and crosshair in Call of Duty: Modern Warfare 3 (2011), in the campaign and Survival co-op. You can move the sliders while you play.

Everything I make is free. If this mod helped you, you can say thanks with a donation on [Ko-fi](https://ko-fi.com/hybred) or [Patreon](https://www.patreon.com/c/Hybred). It goes toward the hardware, tools & games I test with.

<p>
  <a href="https://ko-fi.com/hybred"><img src="docs/images/donate-kofi.png" alt="Donate $5 on Ko-fi" height="44"></a>
  &nbsp;
  <a href="https://www.patreon.com/c/Hybred"><img src="docs/images/donate-patreon.png" alt="Support on Patreon" height="44"></a>
</p>

![The Weapon page](docs/images/weapon.png)

## Features

- FOV from 40 to 130, and aiming that widens with it
- Less recoil, sway, muzzle flash, and kick & blur when you're hit
- Tighter hipfire & aiming, down to no spread at all (campaign only)
- A sharp crosshair for high resolutions, or a Halo-style ring
- Survival co-op that stays in sync above 60 FPS
- Direct3D 11, Vulkan and ReShade (with presets) installed for you
- Skip the intro

## Install

1. Download `MW3ModSetup.exe` from the [latest release](https://github.com/xHybred/MW3-MM/releases/latest) and run it.
2. Open MW3 Mod Manager and press **Install mod**.

You need 64-bit Windows 10 or 11 and the Steam version of the game. The setup isn't signed, so Windows SmartScreen may warn you.

For co-op, both players need the mod.

## Known issues

- Multiplayer isn't supported. Don't use this with Plutonium, its anti-cheat treats injected DLLs as cheating.
- The Steam overlay doesn't show with Vulkan, and ReShade can't be used with it.
- Uninstalling the manager leaves the mod in your game. Press **Remove** in Settings first.

If something breaks, [open an issue](https://github.com/xHybred/MW3-MM/issues) with the files from **Settings > Logs** (they contain your Windows username).

## More

[Settings file](docs/settings.md), [how it works](docs/how-it-works.md), [building](docs/building.md), [changelog](CHANGELOG.md)

MIT licensed. ReShade, its shaders and other third-party parts are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
