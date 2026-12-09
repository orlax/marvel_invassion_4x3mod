# Marvel Cosmic Invasion — 4:3 & Pocket DMG Aspect Ratio Mod

<table>
	<tr>
		<td><img src="screenshots/title.png" /></td>
		<td><img src="screenshots/selection.png" /></td>
		<td><img src="screenshots/ingame.png" /></td>
	</tr>
</table>

I wanted to play Marvel Cosmic Invasion on my  **AYANEO Pocket DMG** so I created this mod to add 4:3 / squarish aspect ratio support. It is not 100% perfect but it works well enough

It adds a new option at the bottom of the menu, to enable this aspect ratio (defaults to auto) 

UI/HUD layout adaptation
Camera adjusted to pan around so you can still see the full rooms.

> **No copyrighted game files are distributed in this repository.** The included `ApplyMod` patcher modifies your own local `ParisEngine.dll` and `Game.exe` cleanly using [Mono.Cecil](https://github.com/jbevain/cecil), automatically backing up the originals first.

---

## Features

- **Exact Integer Pixel-Art Scaling (270p vertical):**
  - **`AUTO`** *(default)* — Detects your display aspect ratio on launch (`1240×1080` → `Pocket DMG`, `4:3` → `4:3`, `16:9` → `16:9`).
  - **`16:9 (480P)`** — Native `480 × 270` (`4× = 1920 × 1080`).
  - **`4:3 (360)`** — `360 × 270` (`4× = 1440 × 1080`).
  - **`POCKET DMG`** — `310 × 270` (**exact 4× integer scale** for the AYANEO Pocket DMG's `1240 × 1080` OLED screen, zero black bars).
  - Optional `CustomWidth` (`240..640`) in `aspect_mode.cfg`.
- **Live Switching in Options:** Adds an **`ASPECT RATIO`** setting right inside the in-game **Options** menu — no restart needed.
- **Beat-'Em-Up Room Camera Panning:** Allows smooth horizontal camera panning inside locked combat arenas (`CameraBlockTrigger` & static boss/Castle Doom rooms) while staying strictly inside room boundaries.
- **Adapted UI, HUD & Cinematics:**
  - **Main Menu & Options:** Right-aligned menus, bottom description bars, and option value offsets dynamically fit `360px` and `310px`.
  - **Character Select:** Fits all 19 hero portraits in 2 centered rows (2px spacing on `310px`, 4px on `360px`) and evenly spaces P1–P4 panels.
  - **In-Game HUD:** Packs P1–P4 panels cleanly inside the screen, anchors the `GO!` arrow to the right edge, and centers boss bars, pause/options, and popups.
  - **Startup Logos & Pre-Level Cinematics:** Horizontally centers studio logos and pre-level illustration cutscenes.
- **Zero Loader Required:** Works out of the box on Windows, Steam Deck / Proton, and Android Windows containers (Winlator / GameHub) without BepInEx or Wine DLL overrides.

---

## Installation (Release Package)

1. Download the release archive for your OS from **Releases** (or GameBanana).
2. Extract `ApplyMod` (or `ApplyMod.exe`) and `MarvelAspectMod.dll` into your *Marvel Cosmic Invasion* game folder (next to `Game.exe`).
3. Run `ApplyMod`:
   - **Windows:** Double-click `ApplyMod.exe` (or run `ApplyMod.exe "C:\path\to\game"`).
   - **Linux / Steam Deck / macOS:**
     ```bash
     chmod +x ApplyMod
     ./ApplyMod "/path/to/MarvelCosmicInvasion"
     ```
4. *(For Pocket DMG / handheld containers)* You can patch your game folder on PC/Mac first, then copy the patched `Game.exe`, `ParisEngine.dll`, `MarvelAspectMod.dll`, and `aspect_mode.cfg` onto your handheld — or run `ApplyMod.exe` directly inside the container.

### Uninstalling
Run:
```bash
./ApplyMod --uninstall "/path/to/MarvelCosmicInvasion"
```
This restores your original `Game.exe` and `ParisEngine.dll` from `backup_original/` and removes `MarvelAspectMod.dll`.

---

## Configuration (`aspect_mode.cfg`)

Created automatically next to `Game.exe` on first run (and updated whenever you change **Options → ASPECT RATIO** in-game):

```ini
Mode = Auto
# Options: Auto | 16:9 | 4:3 | PocketDMG

CustomWidth = 0
# Optional: set 240..640 to override horizontal pixel width (0 = disabled)
```

---

## Building from Source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) (or .NET 8+ SDK) and a local copy of *Marvel Cosmic Invasion* for compile-time references.

```bash
# Build MarvelAspectMod.dll
dotnet build src/MarvelAspectMod/MarvelAspectMod.csproj -c Release -p:GameDir="/path/to/MarvelCosmicInvasion"

# Build all multiplatform release packages (win-x64, linux-x64, osx-arm64)
./scripts/build-release.sh "/path/to/MarvelCosmicInvasion"
```

Release bundles are generated in `release/`.

---

## License

MIT License — see [LICENSE](LICENSE).
