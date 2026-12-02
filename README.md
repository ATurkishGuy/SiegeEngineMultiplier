# Siege Engine Multiplier

A singleplayer Mount & Blade II: Bannerlord mod (built for v1.5.7) that multiplies siege engines built on the campaign map or chosen in Custom Battle when the siege battle starts.

## What it does

- **Multiplies deployed siege engines** (fixed: ballista x6, mangonel x4, trebuchet x4):
  - Multipliers: **Ballista / Fire Ballista x6**, **Mangonel / Onager / Catapult (+fire) x4**, **Trebuchet x4**.
  - Works for both attackers and defenders, player and AI.
  - Defender ballistas are placed in valid crenels between merlons; defender mangonels are placed on wall decks or behind walls with line of sight; attacker engines are lined up next to and behind originals.
- **Health and damage settings (10%–2000%)**:
  - Separate health for walls, gates, ballistas, mangonels, trebuchets, battering rams and siege towers; separate damage for ballista, mangonel and trebuchet shots; presets like graphics settings.
- **Ammo setting (v1.2.0)**: mangonels and trebuchets separately, fixed steps 25%–1000%, with presets; every engine (copies too) has its own ammo.
- **Spare ladders**: re-enables unused scene ladders between merlons on every map.
- **In-game settings**:
  - Open **Siege Settings** from the main menu or press **Ctrl+F9** on the campaign map.
  - Saved to `Documents\Mount and Blade II Bannerlord\Configs\SiegeEngineMultiplier.txt`.
  - Optional **MCM v5** Mod Options integration (no hard dependency; works standalone).

## How to build

### Prerequisites
- [.NET SDK](https://dotnet.microsoft.com/download) (e.g., .NET 6 SDK or newer; the project targets `netstandard2.0`)
- Mount & Blade II: Bannerlord installed locally
- Optional reference: `MCMv5.dll` from Mod Configuration Menu (only referenced at compile time by `src/McmMenu.cs`; not shipped with the mod and optional at runtime)

### Build steps
1. Edit `src/SiegeEngineMultiplier.csproj` and set `<GameDir>` to your Bannerlord installation folder (for example, `C:\Program Files (x86)\Steam\steamapps\common\Mount & Blade II Bannerlord`).
2. Update the `<Reference Include="...\MCMv5.dll" Private="false" />` path in `src/SiegeEngineMultiplier.csproj` to point to your local `MCMv5.dll` (from the Steam Workshop `2859238197` folder or your `Modules\Bannerlord.MBOptionScreen\bin\Win64_Shipping_Client\MCMv5.dll`).
3. Build in Release mode from the repository root:
   ```powershell
   dotnet build src -c Release
   ```
4. To install the built mod into the game:
   - Copy everything inside `Module\` (`SubModule.xml` and `GUI\`) to `<GameDir>\Modules\SiegeEngineMultiplier\`.
   - Copy `src\bin\Release\SiegeEngineMultiplier.dll` to `<GameDir>\Modules\SiegeEngineMultiplier\bin\Win64_Shipping_Client\SiegeEngineMultiplier.dll`.

## License

All rights reserved — see [LICENSE](LICENSE).
