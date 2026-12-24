using System;
using System.Collections.Generic;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using NO_OPT.Modules;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Animations;

namespace NO_OPT.Server;

// Dedicated servers: work only a screen would show is skipped, and the frame target and worker threads can be set.
// From the NukeStats server plugin's Perf switches (same author). With NukeStats installed this part leaves it to NukeStats.
//  - wing vapour off, the PropFan propeller spin (Update only animates) and smoke trail emitters skipped, except a trail
//    that ends its own object (a missile's sustainer smoke): empty, it would remove itself with its emitter at burnout
//  - pilot body animators culled; ships' wake foam and the rams on missile trucks and the howitzer stopped (nothing on
//    aircraft: one fighter steers its thrust with a constraint)
//  - frame target above 60 for a server that waits on its frame, and the job worker count (0 = the game's own)
[Part(Side.Server, "--- Server ---", "Skip screen-only work", true,
    "On a dedicated server: wing vapour, propeller spin, smoke trails, pilot animation and ship wakes are skipped. Nobody sees the server's.")]
internal sealed class ServerSkips : Part
{
    private static ConfigEntry<int> _fps = null!, _workers = null!;
    private static readonly List<Behaviour> Off = [];
    private static readonly List<KeyValuePair<Animator, AnimatorCullingMode>> Culled = [];
    private static readonly HashSet<int> Seen = [];
    private static readonly Dictionary<int, bool> TrailRuns = [];
    private static AccessTools.FieldRef<TrailEmitter, ParticleSystem>? _trailSystem;
    private static bool _skip, _nukeStats, _noOpt;
    private static float _next;
    private static int _fpsSet;

    protected override void Configure()
    {
        _fps = Bind("--- Server ---", "Target FPS", 0, "Frame target while a mission runs: 0 = the game's own 60, else 60 to 240.");
        _workers = Bind("--- Server ---", "Job workers", 0, "Worker threads for the game's physics jobs: 0 = the game's own (one fewer than the cores often works best).");
    }

    protected override void OnEnable()
    {
        _nukeStats = Chainloader.PluginInfos.ContainsKey("anz.nukestats");
        if (_nukeStats) { Plugin.LogInfo("NukeStats is installed: its own switches do the server skips, this part stays idle."); return; }
        _noOpt = Chainloader.PluginInfos.ContainsKey(Plugin.NoOptimisation);
        if (_noOpt) { Plugin.LogInfo("NO Optimisation is installed: the visual skips are left to it, the frame target and job workers still apply."); return; }
        try { _trailSystem = AccessTools.FieldRefAccess<TrailEmitter, ParticleSystem>("trailSystem"); }
        catch (Exception e) { Plugin.LogWarning("TrailEmitter.trailSystem not readable, every smoke trail keeps running: " + e.Message); }
        _skip = true;
    }

    protected override void OnDisable()
    {
        _skip = false;
        foreach (var b in Off) if (b != null) b.enabled = true;
        foreach (var p in Culled) if (p.Key != null) p.Key.cullingMode = p.Value;
        Off.Clear(); Culled.Clear(); Seen.Clear(); TrailRuns.Clear();
        if (_fpsSet != 0) { GameManager.LimitFrameRate(GameManager.gameState); _fpsSet = 0; }
    }

    private static void Tick()
    {
        if (_nukeStats || Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 1f;
        bool running = MissionManager.IsRunning;
        if (!running) { Seen.Clear(); return; }
        int fps = _fps.Value == 0 ? 0 : Mathf.Clamp(_fps.Value, 60, 240);
        if (fps != 0 && GameManager.gameState != GameState.ServerWaiting && Application.targetFrameRate != fps)
        { Application.targetFrameRate = fps; _fpsSet = fps; }
        if (_workers.Value > 0 && JobsUtility.JobWorkerCount != _workers.Value)
            JobsUtility.JobWorkerCount = Mathf.Clamp(_workers.Value, 1, JobsUtility.JobWorkerMaximumCount);
        if (_noOpt) return;
        foreach (var unit in UnitRegistry.allUnits)
        {
            if (unit == null || !Seen.Add(unit.GetInstanceID())) continue;
            if (unit is Aircraft)
                foreach (var v in unit.GetComponentsInChildren<VaporEffect>(true))
                    if (v != null && v.enabled) { v.enabled = false; Off.Add(v); }
            if (unit is Aircraft || unit is PilotDismounted)
                foreach (var an in unit.GetComponentsInChildren<Animator>(true))
                {
                    var ctl = an.runtimeAnimatorController;
                    if (ctl == null || ctl.name != "PilotController" || an.cullingMode == AnimatorCullingMode.CullCompletely) continue;
                    Culled.Add(new KeyValuePair<Animator, AnimatorCullingMode>(an, an.cullingMode));
                    an.cullingMode = AnimatorCullingMode.CullCompletely;
                }
            if (unit is Ship)
            {
                foreach (var c in unit.GetComponentsInChildren<PositionConstraint>(true)) Stop(c, "wake");
                foreach (var c in unit.GetComponentsInChildren<RotationConstraint>(true)) Stop(c, "wake");
            }
            else if (unit is GroundVehicle)
                foreach (var c in unit.GetComponentsInChildren<AimConstraint>(true)) { Stop(c, "cylinder"); Stop(c, "piston"); }
        }
        if (Off.Count > 2000) Off.RemoveAll(b => b == null);
        if (Culled.Count > 2000) Culled.RemoveAll(p => p.Key == null);
        if (TrailRuns.Count > 1024) TrailRuns.Clear();
    }

    private static void Stop(Behaviour c, string prefix)
    {
        if (c == null || !c.enabled || !c.gameObject.name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return;
        c.enabled = false; Off.Add(c);
    }

    private static bool TrailMustRun(TrailEmitter te)
    {
        if (_trailSystem == null) return true;
        var ps = _trailSystem(te);
        if (ps == null) return true;
        var a = ps.main.stopAction;
        return a == ParticleSystemStopAction.Destroy || a == ParticleSystemStopAction.Disable;
    }

    [HarmonyPatch]
    private static class Hooks
    {
        [HarmonyPatch(typeof(FactionHQ), "Update")]
        [HarmonyPostfix]
        private static void Each() => Tick();

        [HarmonyPatch(typeof(PropFan), "Update")]
        [HarmonyPrefix]
        private static bool Prop() => !_skip;

        [HarmonyPatch(typeof(TrailEmitter), "FixedUpdate")]
        [HarmonyPrefix]
        private static bool Trail(TrailEmitter __instance)
        {
            if (!_skip) return true;
            try
            {
                int id = __instance.GetInstanceID();
                if (!TrailRuns.TryGetValue(id, out bool run)) TrailRuns[id] = run = TrailMustRun(__instance);
                return run;
            }
            catch { return true; }
        }
    }
}
