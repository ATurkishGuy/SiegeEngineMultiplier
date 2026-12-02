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
    // Health and damage settings, read at the start of every siege battle.
    internal sealed class SemSettings
    {
        // Total engines in battle for every engine built (fixed, not a setting).
        internal const int BallistaMultiplier = 6, MangonelMultiplier = 4, TrebuchetMultiplier = 4;

        // Presets work like graphics presets: anything but Custom (0) overrides the sliders of its group.
        internal static readonly string[] PresetNames =
            { "Custom", "Half (50%)", "Normal (100%)", "Stronger (150%)", "Double (200%)", "Triple (300%)", "Five times (500%)" };
        private static readonly int[] PresetValues = { 0, 50, 100, 150, 200, 300, 500 };

        // Ammo only comes in these steps (percent of the normal count). The ammo preset is Custom (0) or one of them.
        internal static readonly int[] AmmoSteps = { 25, 50, 75, 100, 150, 200, 300, 400, 500, 600, 700, 800, 900, 1000 };
        private static readonly string[] AmmoStepNames = AmmoSteps.Select(s => s + "%").ToArray();
        private static readonly string[] AmmoPresetNames = new[] { "Custom" }.Concat(AmmoStepNames).ToArray();

        // Stepper rows in the settings window: Min -1 = health/damage preset, -2 = ammo preset, -3 = one ammo amount.
        internal static string[] Choices(int kind) => kind == -1 ? PresetNames : kind == -2 ? AmmoPresetNames : AmmoStepNames;
        internal static int ToIndex(int kind, int raw) => kind == -3 ? Math.Max(0, Array.IndexOf(AmmoSteps, raw)) : raw;
        internal static int FromIndex(int kind, int index) => kind == -3 ? AmmoSteps[index] : index;

        // Hit points in percent (100 = normal game).
        internal int HealthPreset = 0;
        internal int WallHealthPercent = 100;
        internal int GateHealthPercent = 100;
        internal int BallistaHealthPercent = 100;
        internal int MangonelHealthPercent = 100;
        internal int TrebuchetHealthPercent = 100;
        internal int RamHealthPercent = 100;
        internal int SiegeTowerHealthPercent = 100;

        // Damage of each engine's shots in percent (100 = normal game): walls, gates, engines and soldiers.
        internal int DamagePreset = 0;
        internal int BallistaDamagePercent = 100;
        internal int MangonelDamagePercent = 100;
        internal int TrebuchetDamagePercent = 100;

        // Ammo in percent (100 = normal game), each engine and each copy counted on its own.
        // Ballistas and fire ballistas already shoot without limit in sieges, so they have no ammo setting.
        internal int AmmoPreset = 0;
        internal int MangonelAmmoPercent = 100;
        internal int TrebuchetAmmoPercent = 100;

        internal static SemSettings Current { get; private set; } = new SemSettings();

        private static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "Mount and Blade II Bannerlord", "Configs", "SiegeEngineMultiplier.txt");

        internal int Multiplier(RangedSiegeWeapon weapon) =>
            weapon is Ballista ? BallistaMultiplier : weapon is Trebuchet ? TrebuchetMultiplier : MangonelMultiplier;

        internal float HealthFactor(SiegeWeapon weapon) => Percent(
            weapon is Ballista ? BallistaHealthPercent : weapon is Trebuchet ? TrebuchetHealthPercent :
            weapon is RangedSiegeWeapon ? MangonelHealthPercent : weapon is BatteringRam ? RamHealthPercent : SiegeTowerHealthPercent);

        internal float WallHealthFactor => Percent(WallHealthPercent);
        internal float GateHealthFactor => Percent(GateHealthPercent);

        internal float DamageFactor(RangedSiegeWeapon weapon) => Percent(
            weapon is Ballista ? BallistaDamagePercent : weapon is Trebuchet ? TrebuchetDamagePercent : MangonelDamagePercent);

        internal bool ChangesDamage => BallistaDamagePercent != 100 || MangonelDamagePercent != 100 || TrebuchetDamagePercent != 100;

        private static float Percent(int value) => Clamp(value, 10, 2000) / 100f;

        internal float AmmoFactor(RangedSiegeWeapon weapon) =>
            weapon is Ballista ? 1f : SnapAmmo(weapon is Trebuchet ? TrebuchetAmmoPercent : MangonelAmmoPercent) / 100f;

        private static int SnapAmmo(int percent) => AmmoSteps.OrderBy(s => Math.Abs(s - percent)).First();

        // A preset (anything but Custom) sets every slider of its group.
        internal void ApplyPreset(string presetField)
        {
            if (presetField == nameof(AmmoPreset))
            {
                if (AmmoPreset > 0)
                    foreach (var ammo in Fields().Where(f => f.Name.EndsWith("AmmoPercent")))
                        ammo.SetValue(this, AmmoSteps[Clamp(AmmoPreset, 1, AmmoSteps.Length) - 1]);
                return;
            }
            bool health = presetField == nameof(HealthPreset);
            int value = PresetValue(health ? HealthPreset : DamagePreset);
            if (value <= 0)
                return;
            foreach (var field in Fields().Where(f => f.Name.EndsWith(health ? "HealthPercent" : "DamagePercent")))
                field.SetValue(this, value);
        }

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
            settings.ApplyPreset(nameof(HealthPreset));
            settings.ApplyPreset(nameof(DamagePreset));
            settings.ApplyPreset(nameof(AmmoPreset));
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
                    field.SetValue(settings, field.Name.EndsWith("AmmoPercent") ? SnapAmmo(i) : i);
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
                    "# ...HealthPercent / ...DamagePercent: 100 = normal game, 10 to 2000. Changes apply to the next siege battle.",
                    "# HealthPreset / DamagePreset: 0 = Custom (use the percent values), 1 = 50%, 2 = 100%, 3 = 150%, 4 = 200%, 5 = 300%, 6 = 500%.",
                    "# ...AmmoPercent: only 25, 50, 75, 100, 150, 200, 300 ... 1000. AmmoPreset: 0 = Custom, 1 = 25%, 2 = 50% ... 14 = 1000%."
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
