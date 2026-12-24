using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NO_OPT.Modules;
using UnityEngine;
using UnityEngine.Animations;

namespace NO_OPT.Client;

// Planes, ground vehicles and ships far from the camera are not drawn: their meshes, lights, trails and particle effects
// are switched off until they come back within range. Your own aircraft, the unit the camera follows and your selected
// targets are always drawn. Zooming in pushes every distance out (Adaptive.cs), and Auto FPS pulls them in.
[Part(Side.Client, "--- Client - Units ---", "Draw distant units less", true,
    "Stops drawing planes, vehicles and ships past the distances below. Your aircraft, the unit you follow and your targets always show. " +
    "With Appulcake's NO Optimisation installed this part stays off and its own distance settings are used.", LeftTo = Plugin.NoOptimisation)]
internal sealed class DistantUnits : Part
{
    private const float SweepSeconds = 0.5f, Margin = 0.9f;   // a hidden unit shows again inside 90% of its distance
    internal static ConfigEntry<float> Distance = null!;
    private static ConfigEntry<float> _plane = null!, _ship = null!, _ground = null!;
    private static ConfigEntry<bool> _zoom = null!;
    private static readonly ConditionalWeakTable<Unit, Hidden> HiddenUnits = new();
    private static readonly HashSet<Turret> StillTurrets = [];   // turrets of hidden units: not aimed until they show again
    private const int SearchesPerFrame = 3;   // a mission start hides hundreds of units: spread it out
    private static int _next;
    private static float _tidy;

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
            if (unit != null && HiddenUnits.TryGetValue(unit, out var h)) h.Show();
        StillTurrets.Clear();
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
        int searches = 0;
        if (Time.unscaledTime > _tidy) { _tidy = Time.unscaledTime + 15f; StillTurrets.RemoveWhere(t => t == null); }   // destroyed units
        for (int i = 0; i < per && units.Count > 0; i++)
        {
            if (_next >= units.Count) _next = 0;
            var unit = units[_next++];
            if (unit == null || !(unit is Aircraft || unit is GroundVehicle || unit is Ship)) continue;
            bool known = HiddenUnits.TryGetValue(unit, out var h), hidden = known && h!.On;
            float limit = LimitFor(unit) * (hidden ? Margin : 1f);
            bool far = limit > 0f && (unit.transform.position - eye).sqrMagnitude > limit * limit && !AlwaysShown(unit, camera);
            if (far && !hidden)
            {
                if (!known) { h = new Hidden(); HiddenUnits.Add(unit, h); }
                if (h!.NeedsSearch && ++searches > SearchesPerFrame) continue;   // next time round
                h.Hide(unit);
            }
            else if (!far && hidden) h!.Show();
        }
    }

    // What a hidden unit has switched off, so exactly that comes back. The search through the unit's parts is the dear bit
    // (hundreds of objects), so its result is kept: zooming in and out hides and shows the same units over and over.
    private sealed class Hidden
    {
        private const float SearchAgainAfter = 30f;   // a unit gains and loses parts (weapons, damage)
        internal bool On;
        private float _searched = float.NegativeInfinity;
        private Renderer[] _renderers = [];
        private TrailRenderer[] _trails = [];
        private Light[] _lights = [];
        private Behaviour[] _movers = [];
        private Animator[] _pilots = [];
        private Turret[] _turrets = [];
        private ParticleSystem[] _effects = [];
        private readonly List<Renderer> _offRenderers = [];
        private readonly List<TrailRenderer> _offTrails = [];
        private readonly List<Behaviour> _off = [];
        private readonly List<KeyValuePair<Animator, AnimatorCullingMode>> _offPilots = [];
        private readonly List<KeyValuePair<ParticleSystem, bool>> _offEffects = [];

        internal bool NeedsSearch => Time.unscaledTime - _searched > SearchAgainAfter;

        private void Search(Unit unit)
        {
            _searched = Time.unscaledTime;
            _renderers = unit.GetComponentsInChildren<Renderer>(true);
            _trails = unit.GetComponentsInChildren<TrailRenderer>(true);
            _lights = unit.GetComponentsInChildren<Light>(true);
            _effects = Array.FindAll(unit.GetComponentsInChildren<ParticleSystem>(true), OnlyAnEffect);
            _movers = unit is Aircraft ? unit.GetComponentsInChildren<VaporEffect>(true)
                : Array.FindAll(unit.GetComponentsInChildren<Behaviour>(true), MovesForShow);
            _pilots = unit is Aircraft ? Array.FindAll(unit.GetComponentsInChildren<Animator>(true),
                x => x.runtimeAnimatorController != null && x.runtimeAnimatorController.name == "PilotController") : [];
            // a turret on a unit this game simulates also fires, so only other people's units are left alone
            _turrets = unit.IsServer || unit.LocalSim ? [] : unit.GetComponentsInChildren<Turret>(true);
        }

        internal void Hide(Unit unit)
        {
            if (On) return;
            if (NeedsSearch) Search(unit);
            On = true;
            foreach (var r in _renderers) if (r != null && !r.forceRenderingOff) { r.forceRenderingOff = true; _offRenderers.Add(r); }
            foreach (var t in _trails) if (t != null && t.emitting) { t.emitting = false; _offTrails.Add(t); }
            foreach (var l in _lights) if (l != null && l.enabled) { l.enabled = false; _off.Add(l); }
            foreach (var m in _movers) if (m != null && m.enabled) { m.enabled = false; _off.Add(m); }
            foreach (var p in _pilots)
                if (p != null && p.cullingMode != AnimatorCullingMode.CullCompletely)
                { _offPilots.Add(new KeyValuePair<Animator, AnimatorCullingMode>(p, p.cullingMode)); p.cullingMode = AnimatorCullingMode.CullCompletely; }
            foreach (var e in _effects)
                if (e != null && e.gameObject.activeSelf) { _offEffects.Add(new KeyValuePair<ParticleSystem, bool>(e, e.isPlaying)); e.gameObject.SetActive(false); }
            foreach (var t in _turrets) if (t != null) StillTurrets.Add(t);
        }

        internal void Show()
        {
            if (!On) return;
            On = false;
            foreach (var r in _offRenderers) if (r != null) r.forceRenderingOff = false;
            foreach (var t in _offTrails) if (t != null) t.emitting = true;
            foreach (var b in _off) if (b != null) b.enabled = true;
            foreach (var p in _offPilots) if (p.Key != null) p.Key.cullingMode = p.Value;
            foreach (var e in _offEffects)
            {
                if (e.Key == null) continue;
                e.Key.gameObject.SetActive(true);
                if (e.Value) e.Key.Play(false); else e.Key.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }
            foreach (var t in _turrets) if (!ReferenceEquals(t, null)) StillTurrets.Remove(t);
            _offRenderers.Clear(); _offTrails.Clear(); _off.Clear(); _offPilots.Clear(); _offEffects.Clear();
        }

        // ships' wake foam and the rams on missile trucks and the howitzer (as in the server part)
        private static bool MovesForShow(Behaviour b)
        {
            if (b is not (PositionConstraint or RotationConstraint or AimConstraint)) return false;
            string n = b.gameObject.name;
            return n.StartsWith("wake", StringComparison.OrdinalIgnoreCase) || n.StartsWith("cylinder", StringComparison.OrdinalIgnoreCase)
                || n.StartsWith("piston", StringComparison.OrdinalIgnoreCase);
        }

        // Unity charges for every particle system on an active object each frame, playing or not, so a hidden unit's are
        // switched off whole. Only an object that is plainly a piece of effect: nothing on it or under it but particle
        // systems, none that ends its own object, and not part of a fire, flare, chaff or pooled effect (same rules as the
        // NukeStats server plugin's SkipServerParticles).
        private static bool OnlyAnEffect(ParticleSystem ps)
        {
            var t = ps.transform;
            if (t.parent == null) return false;
            foreach (var c in ps.GetComponentsInChildren<Component>(true))
                if (c is not (Transform or ParticleSystem or ParticleSystemRenderer)) return false;
            foreach (var x in ps.GetComponentsInChildren<ParticleSystem>(true))
                if (x.main.stopAction != ParticleSystemStopAction.None) return false;
            for (var up = t.parent; up != null; up = up.parent)
                if (up.GetComponent<ParticleEffectManager.PooledEffectReturner>() != null || up.GetComponent<DamageParticles>() != null
                    || up.GetComponent<IRFlare>() != null || up.GetComponent<RadarChaff>() != null || up.GetComponent<SpecialFlare>() != null
                    || up.GetComponent<Missile>() != null
                    || (up.TryGetComponent<ParticleSystem>(out var above) && above.main.stopAction != ParticleSystemStopAction.None)) return false;
            return true;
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
            if (unit != null && HiddenUnits.TryGetValue(unit, out var h)) h.Show();
        }

        [HarmonyPatch(typeof(Turret), "FixedUpdate")]
        [HarmonyPrefix]
        private static bool Aim(Turret __instance) => StillTurrets.Count == 0 || !StillTurrets.Contains(__instance);
    }
}
