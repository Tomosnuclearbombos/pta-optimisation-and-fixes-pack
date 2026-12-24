using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;

namespace NO_OPT.Modules;

internal enum Side : byte { Client = 1, Server = 2 }

// One switchable piece of the mod. Its Harmony hooks are the [HarmonyPatch] classes nested in it: they go in when the part
// switches on and come out again when it switches off.
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
internal sealed class PartAttribute : Attribute
{
    internal PartAttribute(Side side) { Side = side; }                 // always on
    internal PartAttribute(Side side, string section, string key, bool on = true, string description = "")
    {
        Side = side; Section = section; Key = key; On = on; Description = description; Switchable = true;
    }
    internal Side Side { get; }
    internal bool Switchable { get; }
    internal string Section { get; } = "";
    internal string Key { get; } = "";
    internal bool On { get; }
    internal string Description { get; } = "";
    public bool Live { get; set; } = true;            // can be switched while the game runs
    public bool FollowsAll { get; set; } = true;      // switched by "Turn the whole mod on"
    public string LeftTo { get; set; } = "";          // plugin id: with that mod installed, it does this job and this part stays off
}

internal abstract class Part
{
    private readonly List<Harmony> _hooks = [];
    private readonly List<Action> _undo = [];
    private ConfigEntry<bool>? _switch;
    private bool _allowed = true, _started;

    protected Plugin Host { get; private set; } = null!;
    protected ConfigFile Config => Host.Config;
    internal PartAttribute Info { get; private set; } = null!;
    internal bool Running { get; private set; }
    internal int Hooked { get; private set; }
    internal int Failed { get; private set; }

    protected virtual void Configure() { }
    protected virtual void OnEnable() { }      // before the hooks go in
    protected virtual void OnDisable() { }     // after the hooks come out

    protected ConfigEntry<T> Bind<T>(string section, string key, T value, string description = "") =>
        Ui.Bind(Config, section, key, value, description);

    protected void Watch<T>(ConfigEntry<T> entry, Action changed)
    {
        EventHandler h = (_, _) => changed();
        entry.SettingChanged += h;
        _undo.Add(() => entry.SettingChanged -= h);
    }

    internal void Setup(Plugin host, PartAttribute info)
    {
        Host = host; Info = info;
        if (info.Switchable)
        {
            _switch = Ui.Bind(Config, info.Section, info.Key, info.On, info.Description);
            if (info.Live) Watch(_switch, Refresh);
        }
        Configure();
    }

    internal void Begin() { _started = true; Refresh(); }

    internal void Allow(bool allowed) { if (_allowed == allowed) return; _allowed = allowed; Refresh(); }

    internal void End()
    {
        Set(false);
        _started = false;
        foreach (var u in _undo) u();
        _undo.Clear();
    }

    internal bool StandsAside => Info.LeftTo.Length > 0 && Chainloader.PluginInfos.ContainsKey(Info.LeftTo);

    private void Refresh() { if (_started) Set(_allowed && !StandsAside && (_switch?.Value ?? true)); }

    private void Set(bool on)
    {
        if (on == Running) return;
        if (on)
        {
            try
            {
                OnEnable();
                foreach (var type in HookClasses(GetType()))
                {
                    var h = new Harmony($"{MyPluginInfo.PLUGIN_GUID}.{GetType().Name}.{type.Name}");
                    try { Hooked += h.CreateClassProcessor(type).Patch()?.Count ?? 0; _hooks.Add(h); }
                    catch (Exception e) { h.UnpatchSelf(); Failed++; Plugin.LogError($"{GetType().Name}/{type.Name} hooks not applied, the rest of the part runs:\n{e}"); }
                }
                Running = true;
                Plugin.Log($"{GetType().Name} on");
            }
            catch (Exception e)
            {
                Unhook();
                try { OnDisable(); } catch (Exception e2) { Plugin.LogError($"{GetType().Name} undo failed:\n{e2}"); }
                Plugin.LogError($"{GetType().Name} could not start:\n{e}");
            }
            return;
        }
        Unhook();
        try { OnDisable(); } catch (Exception e) { Plugin.LogError($"{GetType().Name} stop failed:\n{e}"); }
        Running = false;
        Plugin.Log($"{GetType().Name} off");
    }

    private void Unhook()
    {
        foreach (var h in _hooks) h.UnpatchSelf();
        _hooks.Clear();
        Hooked = 0; Failed = 0;
    }

    private static IEnumerable<Type> HookClasses(Type t) =>
        t.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
         .SelectMany(n => (n.GetCustomAttributes(typeof(HarmonyPatch), false).Length > 0 ? new[] { n } : Array.Empty<Type>()).Concat(HookClasses(n)))
         .OrderBy(n => n.FullName, StringComparer.Ordinal);
}

// Finds every part for this side of the game, sets them up and switches them.
internal sealed class Parts
{
    private readonly List<Part> _parts = [];
    private readonly Plugin _host;
    private readonly Side _side;

    internal Parts(Plugin host, Side side) { _host = host; _side = side; }

    internal void Start()
    {
        foreach (var type in typeof(Part).Assembly.GetTypes().Where(t => !t.IsAbstract && typeof(Part).IsAssignableFrom(t))
                     .OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            var info = type.GetCustomAttribute<PartAttribute>();
            if (info == null || info.Side != _side) continue;
            try
            {
                var part = (Part)Activator.CreateInstance(type, true)!;
                part.Setup(_host, info);
                if (info.FollowsAll) part.Allow(_all);
                _parts.Add(part);
            }
            catch (Exception e) { Plugin.LogError($"Part {type.Name} could not be set up:\n{e}"); }
        }
        foreach (var p in _parts) p.Begin();
        foreach (var p in _parts.Where(p => p.StandsAside))
            Plugin.LogInfo($"{p.Info.LeftTo} is installed: \"{p.Info.Key}\" is left to it");
        int failed = _parts.Sum(p => p.Failed);
        Plugin.LogInfo($"{_parts.Count(p => p.Running)} of {_parts.Count} parts on, {_parts.Sum(p => p.Hooked)} game methods hooked" +
                       (failed > 0 ? $", {failed} hook group(s) FAILED (see the errors above)" : ""));
    }

    private bool _all = true;
    internal void SetAll(bool on)
    {
        _all = on;
        foreach (var p in _parts) if (p.Info.FollowsAll) p.Allow(on);
    }

    internal void Stop()
    {
        for (int i = _parts.Count - 1; i >= 0; i--) _parts[i].End();
        _parts.Clear();
    }
}
