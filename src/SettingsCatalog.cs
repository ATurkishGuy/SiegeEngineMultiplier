namespace SiegeEngineMultiplier
{
    // Labels and limits shared by the in-game Siege Settings window and the optional MCM page.
    internal static class SettingsCatalog
    {
        private const string Health = "1. Health (100% = normal)";
        private const string Damage = "2. Damage (100% = normal)";
        private const string Ammo = "3. Ammo (100% = normal)";
        private const string Step = "Used when Preset is Custom. Steps: 25% to 1000%. ";
        private const string Slider = "Used when Preset is Custom. ";

        // Order here is the order on screen. Min -1 = health/damage preset, -2 = ammo preset, -3 = ammo amount (fixed steps). Percent values: 100 = normal game.
        internal static readonly (string Field, string Group, string Label, int Min, int Max, string Hint)[] Items =
        {
            ("HealthPreset", Health, "Preset", -1, 0, "Sets every health value below at once, like a graphics preset. Custom uses the sliders."),
            ("WallHealthPercent", Health, "Walls", 10, 2000, Slider + "Breakable wall sections and merlons. 200% = they take twice as many hits to break."),
            ("GateHealthPercent", Health, "Gates", 10, 2000, Slider + "Castle and town gates."),
            ("BallistaHealthPercent", Health, "Ballistas", 10, 2000, Slider + "Ballistas and fire ballistas, both sides."),
            ("MangonelHealthPercent", Health, "Mangonels", 10, 2000, Slider + "Mangonels, onagers and catapults, both sides."),
            ("TrebuchetHealthPercent", Health, "Trebuchets", 10, 2000, Slider + "Trebuchets."),
            ("RamHealthPercent", Health, "Battering rams", 10, 2000, Slider + "Battering rams."),
            ("SiegeTowerHealthPercent", Health, "Siege towers", 10, 2000, Slider + "Siege towers."),
            ("DamagePreset", Damage, "Preset", -1, 0, "Sets every damage value below at once, like a graphics preset. Custom uses the sliders."),
            ("BallistaDamagePercent", Damage, "Ballista damage", 10, 2000, Slider + "How hard ballista bolts hit walls, gates, engines and soldiers."),
            ("MangonelDamagePercent", Damage, "Mangonel damage", 10, 2000, Slider + "How hard mangonel and catapult shots hit walls, gates, engines and soldiers."),
            ("TrebuchetDamagePercent", Damage, "Trebuchet damage", 10, 2000, Slider + "How hard trebuchet shots hit walls, gates, engines and soldiers."),
            ("AmmoPreset", Ammo, "Preset", -2, 0, "Sets every ammo value below at once. Custom uses the values below. Ballistas already shoot without limit in sieges."),
            ("MangonelAmmoPercent", Ammo, "Mangonels", -3, 0, Step + "Shots of each mangonel, onager and fire mangonel, both sides. Every engine, the added copies too, has its own ammo."),
            ("TrebuchetAmmoPercent", Ammo, "Trebuchets", -3, 0, Step + "Shots of each trebuchet, each with its own ammo."),
        };
    }
}
