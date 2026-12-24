using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using NO_OPT.Modules;
using UnityEngine;

namespace NO_OPT.Client;

[Part(Side.Client, "--- Client - Effects ---", "Lighter Effects", true,
    "Less smoke, dust and effect light in the distance.")]
internal sealed class ClientEffects : Part
{
    private static ConfigEntry<float> _smokeDistance = null!;
    private static ConfigEntry<float> _smokeAmount = null!;
    private static ConfigEntry<float> _cloudAmount = null!;
    private static ConfigEntry<float> _dustDistance = null!;
    private static ConfigEntry<float> _lightDistance = null!;
    private static ConfigEntry<int> _marks = null!;
    private static readonly Dictionary<TrailEmitter, float> Segments = [];
    private static EffectManager? _manager;
    private static int _gameMarks = 20;

    protected override void Configure()
    {
        _smokeDistance = Ui.Add(Config, Ui.Effects, "Smoke distance", "No new smoke trails past (m, 0 = never)", 12000f,
            "Missile, damage and aircraft smoke further away than this is not made.",
            new AcceptableValueRange<float>(0f, 60000f));
        _smokeAmount = Ui.Add(Config, Ui.Effects, "Smoke amount", "Smoke amount (%)", 100f,
            "How much smoke is made up close.", new AcceptableValueRange<float>(10f, 100f));
        _cloudAmount = Ui.Add(Config, Ui.Effects, "Mushroom cloud amount", "Mushroom cloud particles (%)", 60f,
            "Particles in a nuclear cloud.", new AcceptableValueRange<float>(10f, 100f));
        _dustDistance = Ui.Add(Config, Ui.Effects, "Dust distance", "No impact dust past (m, 0 = never)", 4000f,
            "Dust kicked up by hits on the ground.", new AcceptableValueRange<float>(0f, 30000f));
        _lightDistance = Ui.Add(Config, Ui.Effects, "Light distance", "No blast or flare light past (m, 0 = never)", 6000f,
            "Lights cast by explosions and flares further away than this.",
            new AcceptableValueRange<float>(0f, 40000f));
        _marks = Ui.Add(Config, Ui.Effects, "Scorch marks", "Scorch marks and effects kept", 20,
            "The game keeps 20.", new AcceptableValueRange<int>(0, 60));
    }

    protected override void OnDisable()
    {
        foreach (var pair in Segments)
            if (pair.Key != null)
                pair.Key.segmentLength = pair.Value;
        Segments.Clear();
        if (_manager != null)
            _manager.maxEffects = _gameMarks;
        _manager = null;
    }

    private static float Density(ConfigEntry<float> entry) => Mathf.Clamp01(entry.Value * 0.01f * Adaptive.EffectScale);

    [HarmonyPatch]
    private static class Patches
    {
        [HarmonyPatch(typeof(TrailEmitter), "FixedUpdate")]
        [HarmonyPrefix]
        private static void Trail(TrailEmitter __instance, ref float ___emitCounter, ref float ___segmentLength,
            Transform ___emitTransform)
        {
            if (___emitTransform == null)
                return;
            if (Adaptive.Beyond(___emitTransform.position, _smokeDistance.Value))
            {
                ___emitCounter = -1000000f;
                return;
            }

            if (___emitCounter < 0f)
                ___emitCounter = 0f;
            if (!Segments.TryGetValue(__instance, out var original))
            {
                if (Segments.Count > 2000)
                    Segments.Clear();
                Segments[__instance] = original = ___segmentLength;
            }

            ___segmentLength = original / Mathf.Max(Density(_smokeAmount), 0.1f);
        }

        [HarmonyPatch(typeof(SmokeEmitter), nameof(SmokeEmitter.Emit))]
        [HarmonyPrefix]
        private static void Smoke(SmokeEmitter __instance, ref bool active)
        {
            if (!active)
                return;
            var points = __instance.emitTransforms;
            if (points != null && points.Length > 0 && points[0] != null &&
                Adaptive.Beyond(points[0].position, _smokeDistance.Value))
                active = false;
            else if (Random.value > Density(_smokeAmount))
                active = false;
        }

        [HarmonyPatch(typeof(MushroomCloud), "Start")]
        [HarmonyPostfix]
        private static void Cloud(MushroomCloud __instance)
        {
            var amount = Density(_cloudAmount);
            if (amount >= 1f)
                return;
            foreach (var system in __instance.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = system.main;
                main.maxParticles = Mathf.Max(1, (int)(main.maxParticles * amount));
            }
        }

        [HarmonyPatch(typeof(EffectManager), nameof(EffectManager.ImpactDust))]
        [HarmonyPrefix]
        private static bool Dust(GlobalPosition globalPosition) =>
            !Adaptive.Beyond(globalPosition.ToLocalPosition(), _dustDistance.Value);

        [HarmonyPatch(typeof(EffectManager), nameof(EffectManager.AddEffect))]
        [HarmonyPrefix]
        private static void Marks(EffectManager __instance)
        {
            if (_manager != __instance)
            {
                _manager = __instance;
                _gameMarks = __instance.maxEffects;
            }

            __instance.maxEffects = _marks.Value;
        }

        [HarmonyPatch(typeof(LightAnimation), "OnEnable")]
        [HarmonyPostfix]
        private static void FlashLight(LightAnimation __instance, Light ___animatedLight)
        {
            if (___animatedLight != null && Adaptive.Beyond(__instance.transform.position, _lightDistance.Value))
                ___animatedLight.enabled = false;
        }

        [HarmonyPatch(typeof(Shockwave), "Start")]
        [HarmonyPostfix]
        private static void BlastLight(Shockwave __instance)
        {
            if (!Adaptive.Beyond(__instance.transform.position, _lightDistance.Value))
                return;
            foreach (var light in __instance.GetComponentsInChildren<Light>(true))
                light.enabled = false;
        }

        [HarmonyPatch(typeof(IRFlare), "Update")]
        [HarmonyPostfix]
        private static void FlareLight(IRFlare __instance, Light ___flareLight)
        {
            if (___flareLight != null && ___flareLight.enabled &&
                Adaptive.Beyond(__instance.transform.position, _lightDistance.Value))
                ___flareLight.enabled = false;
        }
    }
}
