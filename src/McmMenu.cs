using System;
using System.Reflection;
using MCM.Abstractions.Base.Global;
using MCM.Abstractions.FluentBuilder;
using MCM.Common;

namespace SiegeEngineMultiplier
{
    // Builds the Mod Options page through MCM's fluent API. No type here derives from an MCM type,
    // so the game can load this assembly without MCM; these methods only run when MCM is loaded.
    internal static class McmMenu
    {
        private static object _registered; // FluentGlobalSettings, kept alive while the game runs

        internal static void Register()
        {
            var builder = BaseSettingsBuilder.Create("SiegeEngineMultiplier_v1", "Siege Engine Multiplier")
                .SetFormat("json2")
                .SetFolderName("SiegeEngineMultiplier");
            int groupOrder = 0, order = 0;
            foreach (var items in System.Linq.Enumerable.GroupBy(SettingsCatalog.Items, i => i.Group))
            {
                int thisGroup = groupOrder++;
                builder = builder.CreateGroup(items.Key, group =>
                {
                    group.SetGroupOrder(thisGroup);
                    foreach (var item in items)
                    {
                        var field = typeof(SemSettings).GetField(item.Field, BindingFlags.Instance | BindingFlags.NonPublic);
                        int itemOrder = order++;
                        if (item.Min < 0)
                            group.AddDropdown(item.Field, item.Label, 0,
                                new ProxyRef<Dropdown<string>>(
                                    () => new Dropdown<string>(SemSettings.Choices(item.Min), SemSettings.ToIndex(item.Min, (int)field.GetValue(SemSettings.Editable))),
                                    v => { field.SetValue(SemSettings.Editable, SemSettings.FromIndex(item.Min, v.SelectedIndex)); SemSettings.McmChanged(); }),
                                b => b.SetOrder(itemOrder).SetHintText(item.Hint).SetRequireRestart(false));
                        else if (field.FieldType == typeof(bool))
                            group.AddBool(item.Field, item.Label,
                                new ProxyRef<bool>(() => (bool)field.GetValue(SemSettings.Editable), v => { field.SetValue(SemSettings.Editable, v); SemSettings.McmChanged(); }),
                                b => b.SetOrder(itemOrder).SetHintText(item.Hint).SetRequireRestart(false));
                        else
                            group.AddInteger(item.Field, item.Label, item.Min, item.Max,
                                new ProxyRef<int>(() => (int)field.GetValue(SemSettings.Editable), v => { field.SetValue(SemSettings.Editable, v); SemSettings.McmChanged(); }),
                                b => b.SetOrder(itemOrder).SetHintText(item.Hint).SetRequireRestart(false)
                                    .AddValueFormat(item.Field.EndsWith("Percent") ? "0'%'" : item.Field.EndsWith("Multiplier") ? "0'x'" : "0"));
                    }
                });
            }
            var settings = builder.BuildAsGlobal();
            settings.Register();
            _registered = settings;
        }
    }
}
