namespace SiegeEngineMultiplier
{
    // Labels and limits shared by the in-game Siege Settings window and the optional MCM page.
    internal static class SettingsCatalog
    {
        // Order here is the order on screen. Min/Max 0 = on/off switch. Percent values: 100 = normal game.
        internal static readonly (string Field, string Group, string Label, int Min, int Max, string Hint)[] Items =
        {
            ("Enabled", "1. Main switches", "Mod enabled", 0, 0, "Turns everything in this mod on or off. Takes effect from the next siege battle."),
            ("AffectAttackers", "1. Main switches", "Extra engines for attackers", 0, 0, "The besieging army gets extra ballistas, mangonels and trebuchets."),
            ("AffectDefenders", "1. Main switches", "Extra engines for defenders", 0, 0, "The defending garrison gets extra engines on its walls and towers."),
            ("BallistaMultiplier", "2. How many engines per engine built", "Ballistas for each ballista built", 1, 20, "Example: 6 = every ballista you build becomes 6 in battle. 1 = normal game."),
            ("MangonelMultiplier", "2. How many engines per engine built", "Mangonels for each mangonel built", 1, 20, "Also onagers and catapults. 4 = every one built becomes 4 in battle. 1 = normal game."),
            ("TrebuchetMultiplier", "2. How many engines per engine built", "Trebuchets for each trebuchet built", 1, 20, "4 = every trebuchet built becomes 4 in battle. 1 = normal game."),
            ("HealthPreset", "3. Engine health (100% = normal)", "Preset", -1, 0, "Pick a level for all engine health values at once, like a graphics preset. Custom uses the sliders below."),
            ("RangedEngineHealthPercent", "3. Engine health (100% = normal)", "Ballista / mangonel / trebuchet health", 10, 2000, "Used when Preset is Custom. 200% = twice as hard to destroy (built engines and extra copies)."),
            ("RamAndTowerHealthPercent", "3. Engine health (100% = normal)", "Battering ram and siege tower health", 10, 2000, "Used when Preset is Custom. 200% = rams and towers survive twice as much fire."),
            ("DamagePreset", "4. Engine damage (100% = normal)", "Preset", -1, 0, "Pick a level for all engine damage values at once, like a graphics preset. Custom uses the sliders below."),
            ("DamageToStructuresPercent", "4. Engine damage (100% = normal)", "Damage to walls, gates and engines", 10, 2000, "Used when Preset is Custom. How hard engine shots hit walls, gates and other engines. 200% = walls fall twice as fast."),
            ("DamageToTroopsPercent", "4. Engine damage (100% = normal)", "Damage to soldiers", 10, 2000, "Used when Preset is Custom. How hard engine shots hit soldiers. A lower value cannot save a soldier the shot already killed."),
            ("CrenelBallistasForMissingCatapults", "5. Walls and ladders", "Ballistas in the merlons when catapults don't fit", 0, 0, "If a castle has no room for the defender's extra catapults, ballistas are put between the merlons instead."),
            ("ExtraLadders", "5. Walls and ladders", "Use the map's spare ladders", 0, 0, "Every castle has unused ladders between the merlons. This puts them in the battle too, with or without siege towers."),
            ("DebugLog", "6. Troubleshooting", "Detailed log file", 0, 0, "Writes extra details to Modules/SiegeEngineMultiplier/SiegeEngineMultiplier.log. Only needed for bug reports."),
        };

    }
}
