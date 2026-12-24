using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NO_OPT.Modules;
using UnityEngine;

namespace NO_OPT.Client;

// Planes, ground vehicles and ships far from the camera are not drawn: their meshes, lights, trails and particle effects
// are switched off until they come back within range. Your own aircraft, the unit the camera follows and your selected
// targets are always drawn. Zooming in pushes every distance out (Adaptive.cs), and Auto FPS pulls them in.
[Part(Side.Client, "--- Client - Units ---", "Draw distant units less", true,
    "Stops drawing planes, vehicles and ships past the distances below. Your aircraft, the unit you follow and your targets always show.")]
internal sealed class DistantUnits : Part
{
    private const float SweepSeconds = 0.5f, Margin = 0.9f;   // a hidden unit shows again inside 90% of its distance
    internal static ConfigEntry<float> Distance = null!;
    private static ConfigEntry<float> _plane = null!, _ship = null!, _ground = null!;
    private static ConfigEntry<bool> _zoom = null!;
    private static readonly ConditionalWeakTable<Unit, Hidden> HiddenUnits = new();
    private static readonly List<Unit> Shown = [];
    private static int _next;

    protected override void Configure()
    {
        Distance = Bind("--- Client - Units ---", "Draw distance", 15000f, "Units further than this are not drawn.");
        _plane = Bind("--- Client - Units ---", "Plane distance", 0f, "Its own distance for planes and helicopters (0 = the draw distance).");
        _ship = Bind("--- Client - Units ---", "Ship distance", 30000f, "Its own distance for ships, which are seen from further away (0 = the draw distance).");
        _ground = Bind("--- Client - Units ---", "Ground distance", 0f, "Its own distance for ground vehicles (0 = the draw distance).");
        _zoom = Bind("--- Client - Units ---", "Zoom aware", true, "Zooming in pushes every distance in this mod further out, so what you look at stays drawn.");
        Adaptive.ZoomAware = _zoom.Value;
        Watch(_zoom, () => Adaptive.ZoomAware = _zoom.Value);
    }

    protected override void OnDisable()
    {
        foreach (var unit in UnitRegistry.allUnits)
            if (unit != null && HiddenUnits.TryGetValue(unit, out var h)) { h.Show(); HiddenUnits.Remove(unit); }
        _next = 0;
    }

    // the distance band (0 near .. 3 far) of a point, for the parts that thin things out with distance
    internal static int Band(Vector3 world, Vector3 camera)
    {
        float d = (world - camera).magnitude / (Mathf.Max(1000f, Distance?.Value ?? 15000f) * Adaptive.DistanceScale);
        return d >= 1f ? 3 : d >= 0.5f ? 2 : d >= 0.17f ? 1 : 0;
    }

    private static float LimitFor(Unit unit)
    {
        float own = unit is Aircraft ? _plane.Value : unit is Ship ? _ship.Value : _ground.Value;
        return (own > 0f ? own : Distance.Value) * Adaptive.DistanceScale;
    }

    private static bool AlwaysShown(Unit unit, CameraStateManager camera)
    {
        if (GameManager.IsLocalAircraft(unit) || camera.followingUnit == unit) return true;
        var targets = SceneSingleton<CombatHUD>.i?.GetTargetList();
        if (targets != null) foreach (var t in targets) if (t == unit) return true;
        return false;
    }

    private static void Sweep()
    {
        var camera = SceneSingleton<CameraStateManager>.i;
        var units = UnitRegistry.allUnits;
        if (camera == null || units == null || units.Count == 0) return;
        var eye = camera.transform.position;
        int per = Mathf.Clamp(Mathf.CeilToInt(units.Count * Time.unscaledDeltaTime / SweepSeconds), 1, 256);
        for (int i = 0; i < per && units.Count > 0; i++)
        {
            if (_next >= units.Count) _next = 0;
            var unit = units[_next++];
            if (unit == null || !(unit is Aircraft || unit is GroundVehicle || unit is Ship)) continue;
            bool hidden = HiddenUnits.TryGetValue(unit, out var h);
            float limit = LimitFor(unit) * (hidden ? Margin : 1f);
            bool far = limit > 0f && (unit.transform.position - eye).sqrMagnitude > limit * limit && !AlwaysShown(unit, camera);
            if (far && !hidden) { h = new Hidden(unit); HiddenUnits.Add(unit, h); }
            else if (!far && hidden) { h!.Show(); HiddenUnits.Remove(unit); }
        }
    }

    // what a unit had switched on before it was hidden, so exactly that comes back
    private sealed class Hidden
    {
        private readonly List<Renderer> _renderers = [];
        private readonly List<TrailRenderer> _trails = [];
        private readonly List<ParticleSystem> _effects = [];
        private readonly List<Light> _lights = [];

        internal Hidden(Unit unit)
        {
            foreach (var r in unit.GetComponentsInChildren<Renderer>(true))
                if (r != null && !r.forceRenderingOff) { r.forceRenderingOff = true; _renderers.Add(r); }
            foreach (var t in unit.GetComponentsInChildren<TrailRenderer>(true))
                if (t != null && t.emitting) { t.emitting = false; _trails.Add(t); }
            foreach (var p in unit.GetComponentsInChildren<ParticleSystem>(true))
                if (p != null && p.isPlaying) { p.Pause(false); _effects.Add(p); }
            foreach (var l in unit.GetComponentsInChildren<Light>(true))
                if (l != null && l.enabled) { l.enabled = false; _lights.Add(l); }
        }

        internal void Show()
        {
            foreach (var r in _renderers) if (r != null) r.forceRenderingOff = false;
            foreach (var t in _trails) if (t != null) t.emitting = true;
            foreach (var p in _effects) if (p != null) p.Play(false);
            foreach (var l in _lights) if (l != null) l.enabled = true;
        }
    }

    [HarmonyPatch]
    private static class Hooks
    {
        [HarmonyPatch(typeof(CameraStateManager), nameof(CameraStateManager.LateUpdate))]
        [HarmonyPostfix]
        private static void AfterCamera() => Sweep();

        // the camera starts following a unit: show it straight away
        [HarmonyPatch(typeof(CameraStateManager), nameof(CameraStateManager.SetFollowingUnit))]
        [HarmonyPrefix]
        private static void Follow(Unit unit)
        {
            if (unit != null && HiddenUnits.TryGetValue(unit, out var h)) { h.Show(); HiddenUnits.Remove(unit); }
        }
    }
}
