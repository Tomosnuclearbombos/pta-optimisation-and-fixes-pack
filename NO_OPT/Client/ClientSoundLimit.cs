using BepInEx.Bootstrap;
using BepInEx.Configuration;
using NO_OPT.Modules;
using UnityEngine;

namespace NO_OPT.Client;

// SoundLimit (github.com/Tomosnuclearbombos/nuclear-option-soundlimit) built in.
// The game ships with 64 sounds playing at once and 512 tracked (still so in 0.35), so in a busy fight every engine,
// gun, missile, flare and explosion competes for the 64 and the quieter ones are dropped.
[Part(Side.Client, "--- Client - Sound ---", "0. Enable Sound Limit", true,
    "Lets far more sounds play at once, so busy fights don't lose sounds. Needs a game restart to change.",
    Live = false, FollowsAll = false)]
internal sealed class ClientSoundLimit : Part
{
    private const string StandaloneGuid = "tomo.soundlimit";
    private static ConfigEntry<int> _atOnce = null!;
    private static ConfigEntry<int> _tracked = null!;
    
    protected override void Configure()
    {
        _atOnce = Bind("--- Client - Sound ---", "1. Sounds At Once", 255,
            "Sounds that can play at the same time. The game's own value is 64, Unity's maximum is 255. " +
            "Needs a game restart to change.");
        _tracked = Bind("--- Client - Sound ---", "2. Sounds Tracked", 1024,
            "Sounds the game keeps track of at once, playing or not. The game's own value is 512. " +
            "Needs a game restart to change.");
    }
    
    protected override void OnEnable()
    {
        if (Chainloader.PluginInfos.ContainsKey(StandaloneGuid))
        {
            Plugin.LogInfo("SoundLimit is installed on its own as well, leaving the sound limit to it.");
            return;
        }
        
        Apply();
        AudioSettings.OnAudioConfigurationChanged += AudioConfigurationChanged;
    }
    
    protected override void OnDisable()
    {
        AudioSettings.OnAudioConfigurationChanged -= AudioConfigurationChanged;
    }
    
    // Changing the sound device (plugging in a headset) restarts Unity's audio, which can bring back the old limit
    private static void AudioConfigurationChanged(bool deviceWasChanged)
    {
        if (deviceWasChanged)
            Apply();
    }
    
    // Reset stops whatever is playing, so it is skipped when the limit is already right
    private static void Apply()
    {
        var before = AudioSettings.GetConfiguration();
        var wanted = before;
        wanted.numRealVoices = Mathf.Clamp(_atOnce.Value, 1, 255);
        wanted.numVirtualVoices = Mathf.Clamp(_tracked.Value, wanted.numRealVoices, 4095);
        if (before.numRealVoices == wanted.numRealVoices && before.numVirtualVoices == wanted.numVirtualVoices)
            return;
        
        var ok = AudioSettings.Reset(wanted);
        var after = AudioSettings.GetConfiguration();
        Plugin.LogInfo($"sounds at once {before.numRealVoices} -> {after.numRealVoices}, " +
                       $"tracked {before.numVirtualVoices} -> {after.numVirtualVoices}" +
                       (ok ? "" : ", some settings not applied"));
    }
}
