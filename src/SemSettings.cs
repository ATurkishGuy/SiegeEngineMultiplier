using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using TaleWorlds.MountAndBlade;

namespace SiegeEngineMultiplier
{
    // Values the mod reads at the start of every siege battle. Defaults reproduce v1.0.0 behaviour.
    // Source: MCM (Mod Options menu) when it is installed, otherwise a plain text file in the game's Configs folder.
    internal sealed class SemSettings
    {
        internal bool Enabled = true;
        internal bool AffectAttackers = true;
        internal bool AffectDefenders = true;

        // Total engines in battle for every engine built (1 = vanilla).
        internal int BallistaMultiplier = 6;
        internal int MangonelMultiplier = 4;
        internal int TrebuchetMultiplier = 4;

        // Hard cap per side and engine kind, originals included (0 = no cap).
        internal int MaxBallistasPerSide = 0;
        internal int MaxMangonelsPerSide = 0;
        internal int MaxTrebuchetsPerSide = 0;

        internal bool CrenelBallistasForMissingCatapults = true;

        // Presets work like graphics presets: anything but Custom (0) overrides the sliders of its group.
        internal static readonly string[] PresetNames =
            { "Custom", "Half (50%)", "Normal (100%)", "Stronger (150%)", "Double (200%)", "Triple (300%)", "Five times (500%)" };
        private static readonly int[] PresetValues = { 0, 50, 100, 150, 200, 300, 500 };
        internal int HealthPreset = 0;
        internal int DamagePreset = 0;

        // Hit point scaling in percent (100 = vanilla).
        internal int RangedEngineHealthPercent = 100;
        internal int RamAndTowerHealthPercent = 100;

        // Damage of siege engine projectiles in percent (100 = vanilla).
        internal int DamageToStructuresPercent = 100;
        internal int DamageToTroopsPercent = 100;

        // Re-enable the scene's own unused ladders between merlons (every map, with or without towers).
        internal bool ExtraLadders = true;

        internal bool DebugLog = false;

        internal static SemSettings Current { get; private set; } = new SemSettings();

        private static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "Mount and Blade II Bannerlord", "Configs", "SiegeEngineMultiplier.txt");

        internal int Multiplier(RangedSiegeWeapon weapon) => Clamp(
            weapon is Ballista ? BallistaMultiplier : weapon is Trebuchet ? TrebuchetMultiplier : MangonelMultiplier, 1, 20);

        internal int Cap(RangedSiegeWeapon weapon) => Math.Max(0,
            weapon is Ballista ? MaxBallistasPerSide : weapon is Trebuchet ? MaxTrebuchetsPerSide : MaxMangonelsPerSide);

        internal bool Affects(TaleWorlds.Core.BattleSideEnum side) =>
            side == TaleWorlds.Core.BattleSideEnum.Attacker ? AffectAttackers : AffectDefenders;

        internal float HealthFactor(SiegeWeapon weapon) => Clamp(
            weapon is RangedSiegeWeapon ? RangedEngineHealthPercent : RamAndTowerHealthPercent, 10, 2000) / 100f;

        private static int Clamp(int value, int min, int max) => Math.Max(min, Math.Min(max, value));

        // The settings file is the one source of truth. The in-game Siege Settings window and the
        // MCM page both edit Editable and save it to the file; battles read the file when they start.
        internal static SemSettings Editable { get; private set; } = new SemSettings();
        private static bool _mcmRegistering;

        internal static void LoadEditable()
        {
            var settings = new SemSettings();
            try
            {
                if (!TryReadFile(settings))
                    WriteFile(settings);
            }
            catch (Exception e)
            {
                SubModule.Log("ERROR reading settings, using defaults: " + e.Message);
                settings = new SemSettings();
            }
            Editable = settings;
        }

        internal static void Save(SemSettings settings)
        {
            Editable = settings.Copy();
            WriteFile(Editable);
        }

        internal SemSettings Copy()
        {
            var copy = new SemSettings();
            foreach (var field in Fields())
                field.SetValue(copy, field.GetValue(this));
            return copy;
        }

        internal static int PresetValue(int preset) => PresetValues[Clamp(preset, 0, PresetValues.Length - 1)];

        // Called when a siege battle starts, so changes in the menu apply to the next battle.
        internal static void Reload()
        {
            LoadEditable();
            var settings = Editable.Copy();
            int health = PresetValue(settings.HealthPreset);
            if (health > 0)
                settings.RangedEngineHealthPercent = settings.RamAndTowerHealthPercent = health;
            int damage = PresetValue(settings.DamagePreset);
            if (damage > 0)
                settings.DamageToStructuresPercent = settings.DamageToTroopsPercent = damage;
            settings.DamageToStructuresPercent = Clamp(settings.DamageToStructuresPercent, 10, 2000);
            settings.DamageToTroopsPercent = Clamp(settings.DamageToTroopsPercent, 10, 2000);
            Current = settings;
            SubModule.Log($"settings: {settings}");
        }

        // MCM is optional. Its page edits Editable directly and every change is written to the file.
        internal static void RegisterMcm()
        {
            if (!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "MCMv5"))
                return;
            try
            {
                _mcmRegistering = true;
                RegisterWithMcm();
                SubModule.Log("settings: also shown in MCM Mod Options");
            }
            catch (Exception e)
            {
                SubModule.Log("MCM page not available: " + e.Message);
            }
            finally
            {
                _mcmRegistering = false;
                LoadEditable(); // the file wins over values MCM restored from its own storage
            }
        }

        // Called by the MCM page when a value changes.
        internal static void McmChanged()
        {
            if (!_mcmRegistering)
                WriteFile(Editable);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RegisterWithMcm() => McmMenu.Register();

        private static IEnumerable<FieldInfo> Fields() =>
            typeof(SemSettings).GetFields(BindingFlags.Instance | BindingFlags.NonPublic);

        private static bool TryReadFile(SemSettings settings)
        {
            if (!File.Exists(FilePath))
                return false;
            var fields = Fields().ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);
            foreach (string raw in File.ReadAllLines(FilePath))
            {
                string line = raw.Trim();
                int split = line.IndexOf('=');
                if (line.StartsWith("#") || split <= 0 || !fields.TryGetValue(line.Substring(0, split).Trim(), out var field))
                    continue;
                string value = line.Substring(split + 1).Trim();
                if (field.FieldType == typeof(bool) && bool.TryParse(value, out bool b))
                    field.SetValue(settings, b);
                else if (field.FieldType == typeof(int) && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i))
                    field.SetValue(settings, i);
            }
            // Rewrite so settings added in newer versions appear in the file.
            WriteFile(settings);
            return true;
        }

        private static void WriteFile(SemSettings settings)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var lines = new List<string>
                {
                    "# Siege Engine Multiplier settings. Easier: main menu > Siege Settings, or Ctrl+F9 on the campaign map.",
                    "# Multipliers: total engines in battle per engine built (1 = vanilla). Max...PerSide: 0 = no cap.",
                    "# HealthPercent / Damage...Percent: 100 = vanilla. Changes apply to the next siege battle.",
                    "# HealthPreset / DamagePreset: 0 = Custom (use the percent values), 1 = 50%, 2 = 100%, 3 = 150%, 4 = 200%, 5 = 300%, 6 = 500%."
                };
                lines.AddRange(Fields().Select(f => $"{f.Name} = {Convert.ToString(f.GetValue(settings), CultureInfo.InvariantCulture)}"));
                File.WriteAllLines(FilePath, lines);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public override string ToString() =>
            string.Join(", ", Fields().Select(f => $"{f.Name}={f.GetValue(this)}"));
    }
}
