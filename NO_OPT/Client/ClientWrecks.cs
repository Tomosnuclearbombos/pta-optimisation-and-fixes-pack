using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using NO_OPT.Modules;
using UnityEngine;

namespace NO_OPT.Client;

// Old wrecks that are far off are no longer drawn. Only their looks: they stay solid, and close up they show again.
[Part(Side.Client, "--- Client - Wrecks ---", "Hide Old Distant Wrecks", true,
    "Stops drawing old wrecks far from you.")]
internal sealed class ClientWrecks : Part
{
    private sealed class Wreck
    {
        internal Wreckage Body = null!;
        internal float Born;
        internal bool Hidden;
        internal Renderer[] Renderers = [];
        internal ParticleSystem[] Smoke = [];
    }

    private static ConfigEntry<float> _after = null!;
    private static ConfigEntry<float> _distance = null!;
    private static readonly List<Wreck> Wrecks = [];
    private static float _next;

    protected override void Configure()
    {
        _after = Ui.Add(Config, Ui.Effects, "Wreck age", "Hide wrecks older than (seconds)", 30f,
            "A fresh wreck is always shown.", new AcceptableValueRange<float>(5f, 600f));
        _distance = Ui.Add(Config, Ui.Effects, "Wreck distance", "Hide wrecks past (m)", 1500f,
            "A wreck closer than this is always shown.", new AcceptableValueRange<float>(300f, 20000f));
    }

    protected override void OnDisable()
    {
        foreach (var wreck in Wrecks)
            Show(wreck, true);
        Wrecks.Clear();
    }

    private static void Show(Wreck wreck, bool show)
    {
        if (wreck.Hidden == !show)
            return;
        if (!show)
        {
            wreck.Renderers = wreck.Body.GetComponentsInChildren<Renderer>(true);
            // only the smoke that was going comes back
            wreck.Smoke = System.Array.FindAll(wreck.Body.GetComponentsInChildren<ParticleSystem>(true), s => s.isPlaying);
        }

        foreach (var renderer in wreck.Renderers)
            if (renderer != null)
                renderer.forceRenderingOff = !show;
        foreach (var smoke in wreck.Smoke)
        {
            if (smoke == null)
                continue;
            if (show)
                smoke.Play(false);
            else
                smoke.Pause(false);
        }

        wreck.Hidden = !show;
    }

    [HarmonyPatch]
    private static class Patches
    {
        [HarmonyPatch(typeof(Wreckage), "Start")]
        [HarmonyPostfix]
        private static void Born(Wreckage __instance) =>
            Wrecks.Add(new Wreck { Body = __instance, Born = Time.time });

        [HarmonyPatch(typeof(CameraStateManager), nameof(CameraStateManager.LateUpdate))]
        [HarmonyPostfix]
        private static void Sweep()
        {
            var now = Time.unscaledTime;
            if (now < _next)
                return;
            _next = now + 1f;
            for (var i = Wrecks.Count - 1; i >= 0; i--)
            {
                var wreck = Wrecks[i];
                if (wreck.Body == null)
                {
                    Wrecks.RemoveAt(i);
                    continue;
                }

                var hide = Time.time - wreck.Born > _after.Value &&
                           Adaptive.Beyond(wreck.Body.transform.position, _distance.Value);
                Show(wreck, !hide);
            }
        }
    }
}
