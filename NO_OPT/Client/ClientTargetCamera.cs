using BepInEx.Configuration;
using HarmonyLib;
using NO_OPT.Modules;
using UnityEngine;

namespace NO_OPT.Client;

// The target screen is a second camera that draws the world again every frame, out to 60 km. This draws it less often
// and less far. The game still sees its camera as on: it is only off for the moment the frame is drawn.
[Part(Side.Client, "--- Client - Target Camera ---", "Lighter Target Camera", true,
    "Draws the target screen less often and less far.")]
internal sealed class ClientTargetCamera : Part
{
    private static ConfigEntry<int> _rate = null!;
    private static ConfigEntry<float> _range = null!;
    private static TargetCam? _current;
    private static Camera? _hidden, _hiddenUi;
    private static float _next;
    private static bool _on;

    protected override void Configure()
    {
        _rate = Ui.Add(Config, Ui.Camera, "Updates a second", "Target screen updates a second (0 = every frame)", 30,
            "How often the target screen is redrawn.", new AcceptableValueRange<int>(0, 60));
        _range = Ui.Add(Config, Ui.Camera, "Range km", "Target screen sees up to (km)", 40f,
            "The game draws 60 km. A target further away than this is still drawn.",
            new AcceptableValueRange<float>(10f, 60f));
    }

    protected override void OnEnable() => _on = true;

    protected override void OnDisable()
    {
        _on = false;
        Restore();
        var cam = _current != null ? _current.cam : null;
        if (cam != null && _current != null && _current.currentMode != TargetCam.CamMode.landingMode)
            cam.farClipPlane = 60000f;
    }

    // Last thing before the frame is drawn
    internal static void BeforeRender()
    {
        if (!_on || _current == null)
            return;
        var cam = _current.cam;
        if (cam == null || !cam.enabled)
            return;

        if (_current.currentMode != TargetCam.CamMode.landingMode)
            cam.farClipPlane = Mathf.Min(60000f, Mathf.Max(_range.Value * 1000f, _current.targetDist + 3000f));

        var rate = _rate.Value;
        if (Adaptive.Level >= 2)
            rate = rate == 0 ? 30 : Mathf.Min(rate, 20);
        if (rate <= 0)
            return;

        var now = Time.unscaledTime;
        if (now >= _next)
        {
            _next = now + 1f / rate;
            return;
        }

        _hidden = cam;
        cam.enabled = false;
        var ui = _current.UICam;
        if (ui != null && ui.enabled)
        {
            _hiddenUi = ui;
            ui.enabled = false;
        }
    }

    // After the frame is drawn
    internal static void Restore()
    {
        if (_hidden != null)
            _hidden.enabled = true;
        if (_hiddenUi != null)
            _hiddenUi.enabled = true;
        _hidden = null;
        _hiddenUi = null;
    }

    [HarmonyPatch]
    private static class Patches
    {
        [HarmonyPatch(typeof(TargetCam), nameof(TargetCam.SetTargetCam))]
        [HarmonyPostfix]
        private static void Target(TargetCam __instance)
        {
            _current = __instance;
            _next = 0f;
        }

        [HarmonyPatch(typeof(TargetCam), nameof(TargetCam.SetLandingCam))]
        [HarmonyPostfix]
        private static void Landing(TargetCam __instance)
        {
            _current = __instance;
            _next = 0f;
        }
    }
}
