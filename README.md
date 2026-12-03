# Quern VR

Quern VR adds tracked, same-frame stereo rendering to the Windows x64 GOG and Steam builds of *Quern – Undying Thoughts* on Unity 5.6.4p4. It submits both game-rendered eyes through OpenXR and uses Quern's keyboard, mouse, and gamepad controls. The release was tested with Oculus OpenXR.

## Install and play

1. Download `QuernVR-0.1.0-win64.zip` from the [release page](https://github.com/farmerarmor/QuernVR/releases/tag/v0.1.0).
2. Extract it to a writable folder outside your Quern installation.
3. Start your OpenXR runtime and close any running copy of Quern.
4. Open **Launch Quern VR.cmd**. The launcher finds a Steam install automatically; otherwise enter the folder containing `Quern.exe`. It verifies the supported GOG or Steam build and prepares a local copy under `run`.

The staged copy uses your existing Quern saves and settings. For the Steam build, keep Steam running; the launcher copies `steam_appid.txt` so the game starts from the staged copy instead of relaunching through Steam. The default eye resolution is 100% of the OpenXR runtime's recommended size. Pass `-GamePath "D:\Games\Quern - Undying Thoughts"` to the launcher from a terminal or shortcut to supply the game path ahead of time. To remove the mod, close Quern and delete the extracted mod folder.

The native bridge uses the Microsoft Visual C++ x64 runtime. [Microsoft Visual C++ Redistributable](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist)

## Controls

- **F3** switches between tracked stereo and the virtual screen. The title menu, loading screens, and fullscreen game menus open on an anchored screen.
- **F6** recenters the tracked view or places the open screen in front of you again.
- **Right mouse button** toggles the free-mouse hand cursor. **Mouse wheel** cycles through items and shows the item selector.
- **Ctrl+[** and **Ctrl+]** adjust world scale in five-percentage-point steps. **Ctrl+\\** restores the player rig's scale. The mod saves this setting.
- **Ctrl+F7** toggles the desktop gameplay render. **Ctrl+F8** compares the current world scale with one game unit per metre.
- **Ctrl+F9** switches the HUD from up to 30 Hz to every stereo frame. **Ctrl+F10** toggles the game's baked visibility for the VR eyes.

The launcher disables dynamic batching in the staged copy and uses Quern's baked visibility for the VR eyes. Pass `-StockDynamicBatching` to use Quern's original batching setting. Logs are written to `logs\Player.log` and `logs\QuernVR.log`.

## Build from source

Install CMake 3.25 or newer, Visual Studio 2022 or 2026 with the x64 C++ toolchain, and a .NET SDK. The first build fetches the pinned OpenXR SDK. The managed build uses the assemblies in your installed copy of Quern.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File ".\scripts\Build.ps1" -GamePath "D:\Games\Quern - Undying Thoughts"
```

For Steam, point `-GamePath` at `<SteamLibrary>\steamapps\common\Quern - Undying Thoughts`.

The build writes the launcher payload to `bin`. Run the same launcher from the source checkout. See [Third-party components](THIRD_PARTY.md) for bundled source and licenses.
