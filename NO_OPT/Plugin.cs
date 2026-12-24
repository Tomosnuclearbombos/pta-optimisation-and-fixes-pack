using System;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using NO_OPT.Modules;

namespace NO_OPT;

// PTA Optimisation and Fixes Pack. The parts live in Client/ and Server/; Modules/Part.cs switches them on and off.
[BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
public class Plugin : BaseUnityPlugin
{
    // Appulcake's mod. Two mods hiding and showing the same units can leave one invisible, so its jobs are left to it.
    internal const string NoOptimisation = "Apul.NO_Optimisation";

    private static ManualLogSource _log = null!;
    private static ConfigEntry<bool> _debug = null!;
    private ConfigEntry<bool>? _all;
    private Parts? _parts;

    private void Awake()
    {
        _log = Logger;
        _debug = Ui.Bind(Config, "--- Debug ---", "Debug Logs", false, "Writes detail about each part to the log.");
        Logger.LogInfo($"{MyPluginInfo.PLUGIN_NAME} {MyPluginInfo.PLUGIN_VERSION} is loaded!");
    }

    private void Start()
    {
        bool server = GameManager.IsHeadless;
        if (!server)
            _all = Ui.Bind(Config, "--- Client---", "0. Enable Client Patches", true,
                "Turns every part of the mod on your own game on or off at once.");
        _parts = new Parts(this, server ? Side.Server : Side.Client);
        if (_all != null)
        {
            _parts.SetAll(_all.Value);
            _all.SettingChanged += AllChanged;
        }
        _parts.Start();
        if (!server)
            Client.ClientDriver.Create(this, Config);
        try { Ui.Arrange(Config, Chainloader.PluginInfos.ContainsKey(NoOptimisation)); }
        catch (Exception e) { LogWarning("The settings menu could not be put in order: " + e.Message); }
    }

    private void OnDestroy()
    {
        if (_all != null) _all.SettingChanged -= AllChanged;
        _parts?.Stop();
        _parts = null;
    }

    private void AllChanged(object sender, EventArgs e) => _parts?.SetAll(_all!.Value);

    // The FPS test switches the mod off and on without touching the saved setting
    internal void SetModForTest(bool on) => _parts?.SetAll(on && (_all?.Value ?? true));

    internal static void Log(string message) { if (_debug.Value) _log.LogInfo(message); }
    internal static void LogInfo(string message) => _log.LogInfo(message);
    internal static void LogWarning(string message) => _log.LogWarning(message);
    internal static void LogError(string message) => _log.LogError(message);
}
