using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;

namespace NO_OPT.Modules;

// The in-game menu is BepInEx ConfigurationManager (F1). It reads this class by its name and fields from each
// setting's tags, so no reference to it is needed: without the menu mod the settings work as plain config entries.
#pragma warning disable CS0649
internal sealed class ConfigurationManagerAttributes
{
    public string? Category;
    public string? DispName;
    public int? Order;
    public Action<ConfigEntryBase>? CustomDrawer;
    public bool? HideDefaultButton;
    public bool? HideSettingName;
    public bool? IsAdvanced;
    public bool? Browsable;
}
#pragma warning restore CS0649

// What each setting is called in the menu, where it sits and how far its slider goes.
internal static class Ui
{
    internal const string Start = "1. Start here";
    internal const string Speed = "2. Frame rate tools";
    internal const string Units = "3. Units and distance";
    internal const string Effects = "4. Effects and lights";
    internal const string Camera = "5. Target camera";
    internal const string Map = "6. Map and HUD";
    internal const string Sound = "7. Sound";
    internal const string Advanced = "9. Advanced";

    private sealed class Meta
    {
        internal string Category = Advanced;
        internal string Name = "";
        internal float Min, Max;
    }

    private static readonly Dictionary<string, Meta> Table = new(StringComparer.Ordinal);
    private static int _order = 10000;

    private static void Add(string key, string category, string name, float min = 0f, float max = 0f) =>
        Table[key] = new Meta { Category = category, Name = name, Min = min, Max = max };

    static Ui()
    {
        Add("0. Enable Client Patches", Start, "Turn the whole mod on");
        Add("Draw distant units less", Units, "Stop drawing distant units");
        Add("Draw distance", Units, "Stop drawing past (m)", 3000, 60000);
        Add("Plane distance", Units, "Planes: stop drawing past (m, 0 = as above)", 0, 60000);
        Add("Ship distance", Units, "Ships: stop drawing past (m, 0 = as above)", 0, 60000);
        Add("Ground distance", Units, "Ground vehicles: stop drawing past (m, 0 = as above)", 0, 60000);
        Add("Zoom aware", Units, "Keep units when zoomed in");
        Add("Lighter Effects", Effects, "Lighter distant effects");
        Add("Hide Old Distant Wrecks", Effects, "Hide old distant wrecks");
        Add("Lighter Target Camera", Camera, "Lighter target screen");
        Add("Group Crowded Map Icons", Map, "Group crowded map icons");
        Add("0. Enable Sound Limit", Sound, "More sounds at once");
        Add("Nearest Sounds First", Sound, "Nearest sounds first");
        Add("Voice Skips Rank And Number", Sound, "Chat voice: skip rank and player number");
        Add("1. Sounds At Once", Sound, "Sounds playing at once", 64, 255);
        Add("2. Sounds Tracked", Advanced, "Sounds tracked", 512, 4095);
        Add("Skip screen-only work", Advanced, "Server: skip work nobody sees");
        Add("Target FPS", Advanced, "Server: frame target (0 = the game's 60)", 0, 240);
        Add("Job workers", Advanced, "Server: physics worker threads (0 = the game's own)", 0, 32);
        Add("Debug Logs", Advanced, "Write detail to the log");
    }

    internal static ConfigEntry<T> Bind<T>(ConfigFile config, string section, string key, T defaultValue,
        string description)
    {
        _order--;
        Table.TryGetValue(key, out var meta);
        var attributes = new ConfigurationManagerAttributes
        {
            Category = meta?.Category ?? Advanced,
            DispName = string.IsNullOrEmpty(meta?.Name) ? key : meta!.Name,
            Order = _order
        };
        AcceptableValueBase? range = null;
        if (meta != null && meta.Max > meta.Min)
        {
            if (typeof(T) == typeof(float))
                range = new AcceptableValueRange<float>(meta.Min, meta.Max);
            else if (typeof(T) == typeof(int))
                range = new AcceptableValueRange<int>((int)meta.Min, (int)meta.Max);
        }

        return config.Bind(section, key, defaultValue, new ConfigDescription(description, range, attributes));
    }

    // For settings of the new parts: everything about them is given in one place
    internal static ConfigEntry<T> Add<T>(ConfigFile config, string category, string key, string name, T defaultValue,
        string description, AcceptableValueBase? range = null)
    {
        _order--;
        var attributes = new ConfigurationManagerAttributes { Category = category, DispName = name, Order = _order };
        return config.Bind(category, key, defaultValue, new ConfigDescription(description, range, attributes));
    }

    // A row of buttons in the menu
    internal static void Buttons(ConfigFile config, string category, string key, string name, string description,
        Action draw)
    {
        _order--;
        var attributes = new ConfigurationManagerAttributes
        {
            Category = category, DispName = name, Order = _order, HideDefaultButton = true, HideSettingName = true,
            CustomDrawer = _ => draw()
        };
        config.Bind(category, key, "", new ConfigDescription(description, null, attributes));
    }

    // Once every setting exists. The menu shows sections in the order their first setting was added, so the entries are put
    // in menu order, and the sections that are left are numbered 1, 2, 3... The config file is not changed by any of this.
    // unitsLeftOut: another mod draws the distant units, so those settings would do nothing here and are not shown.
    internal static void Arrange(ConfigFile config, bool unitsLeftOut)
    {
        var entries = (Dictionary<ConfigDefinition, ConfigEntryBase>)AccessTools.Property(typeof(ConfigFile), "Entries").GetValue(config, null);
        static ConfigurationManagerAttributes? Tag(ConfigEntryBase e) =>
            e.Description?.Tags?.OfType<ConfigurationManagerAttributes>().FirstOrDefault();

        if (unitsLeftOut)
            foreach (var e in entries.Values)
            {
                var tag = Tag(e);
                if (tag == null || tag.Category != Units) continue;
                if (e.Definition.Key == "Zoom aware")   // still used by the effect and wreck distances
                {
                    tag.Category = Effects;
                    tag.DispName = "See effects and wrecks further when zoomed in";
                    tag.Order = -1;
                }
                else tag.Browsable = false;
            }

        var sorted = entries.OrderBy(p => Tag(p.Value)?.Category ?? "~", StringComparer.Ordinal)
            .ThenByDescending(p => Tag(p.Value)?.Order ?? 0).ToList();
        entries.Clear();
        foreach (var p in sorted) entries.Add(p.Key, p.Value);

        var number = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var p in sorted)
        {
            var tag = Tag(p.Value);
            if (tag?.Category == null || tag.Browsable == false) continue;
            if (!number.TryGetValue(tag.Category, out int n)) number[tag.Category] = n = number.Count + 1;
            tag.Category = n + tag.Category.Substring(tag.Category.IndexOf('.'));
        }
    }
}
