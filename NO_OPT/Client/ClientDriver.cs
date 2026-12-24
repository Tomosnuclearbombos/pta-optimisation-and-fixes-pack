using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using NO_OPT.Modules;
using UnityEngine;

namespace NO_OPT.Client;

// Everything that needs a frame of its own: frame times, the on-screen readout, Auto FPS, the FPS test, the presets
// and putting the target camera back after each frame.
[DefaultExecutionOrder(32000)]
internal sealed class ClientDriver : MonoBehaviour
{
    private const int Kept = 600;
    private const float PhaseSeconds = 15f, SettleSeconds = 3f;
    private const int Phases = 4;

    private Plugin _host = null!;
    private ConfigFile _config = null!;
    private ConfigEntry<bool> _overlay = null!, _auto = null!, _presetsTouchGame = null!;
    private ConfigEntry<int> _target = null!;
    private ConfigEntry<string> _backup = null!;

    private readonly float[] _frames = new float[Kept];
    private int _frame, _filled;
    private float _nextStats, _fps, _low, _worst, _nextAuto;
    private int _slow, _fast;

    private int _phase = -1;
    private float _phaseStarted;
    private readonly List<float> _with = [], _without = [];
    private string _result = "";
    private float _resultUntil;
    private GUIStyle? _style;
    private Readout _readout = null!;

    internal static void Create(Plugin host, ConfigFile config)
    {
        var holder = new GameObject("PTA_Optimisation") { hideFlags = HideFlags.HideAndDontSave };
        DontDestroyOnLoad(holder);
        holder.AddComponent<ClientDriver>().Setup(host, config);
    }

    private void Setup(Plugin host, ConfigFile config)
    {
        _host = host;
        _config = config;
        Ui.Buttons(config, Ui.Start, "Presets", "Presets", "One click for every setting.", DrawPresets);
        _presetsTouchGame = Ui.Add(config, Ui.Start, "Presets change game graphics", "Presets also set the game's graphics",
            true, "Balanced and Potato also change the game's shadows, clouds, grass, trees and lights. Looks first puts yours back.");
        _backup = config.Bind(Ui.Advanced, "Graphics before presets", "",
            new ConfigDescription("Your game graphics from before the first preset.", null,
                new ConfigurationManagerAttributes { IsAdvanced = true }));
        _overlay = Ui.Add(config, Ui.Speed, "Readout", "Show FPS on screen", false,
            "FPS, the slowest 1% of frames, the worst stutter and the unit count.");
        _auto = Ui.Add(config, Ui.Speed, "Auto FPS", "Auto FPS: tighten settings when it drops", false,
            "While frames are below the target, distances and effects are pulled in step by step, then let out again.");
        _target = Ui.Add(config, Ui.Speed, "Target FPS", "Auto FPS target", 60,
            "The frame rate Auto FPS tries to hold.", new AcceptableValueRange<int>(30, 240));
        Ui.Buttons(config, Ui.Speed, "FPS test", "FPS test", "60 seconds, switching the mod on and off, then the two results.",
            DrawTest);
        _readout = gameObject.AddComponent<Readout>();
        _readout.Driver = this;
        _readout.enabled = false;
        StartCoroutine(AfterEachFrame());
    }

    private IEnumerator AfterEachFrame()
    {
        var wait = new WaitForEndOfFrame();
        while (true)
        {
            yield return wait;
            ClientTargetCamera.Restore();
        }
    }

    private void Update()
    {
        ClientTargetCamera.Restore();   // in case a frame was never drawn (window minimised)
        var delta = Time.unscaledDeltaTime;
        _frames[_frame] = delta;
        _frame = (_frame + 1) % Kept;
        _filled = Mathf.Min(_filled + 1, Kept);
        Adaptive.UpdateZoom();
        var show = _overlay.Value || _phase >= 0 || ShowResult;
        if (_readout.enabled != show)
            _readout.enabled = show;
        if (_phase >= 0)
            StepTest(delta);
        var now = Time.unscaledTime;
        if (now < _nextStats)
            return;
        _nextStats = now + 1f;
        Stats();
        AutoStep(now);
    }

    private void LateUpdate() => ClientTargetCamera.BeforeRender();

    private void Stats()
    {
        if (_filled == 0)
            return;
        var sorted = new float[_filled];
        Array.Copy(_frames, sorted, _filled);
        Array.Sort(sorted);
        float recent = 0f, sum = 0f, worst = 0f;
        var count = 0;
        for (var i = 1; i <= _filled && sum < 1f; i++)
        {
            var value = _frames[(_frame - i + Kept) % Kept];
            sum += value;
            count++;
        }

        for (var i = 1; i <= _filled && recent < 5f; i++)
        {
            var value = _frames[(_frame - i + Kept) % Kept];
            recent += value;
            worst = Mathf.Max(worst, value);
        }

        _fps = sum > 0f ? count / sum : 0f;
        var slowest = Mathf.Max(1, _filled / 100);
        float total = 0f;
        for (var i = _filled - slowest; i < _filled; i++)
            total += sorted[i];
        _low = total > 0f ? slowest / total : 0f;
        _worst = worst * 1000f;
    }

    private void AutoStep(float now)
    {
        if (!_auto.Value || SceneSingleton<CameraStateManager>.i == null)
        {
            Adaptive.SetLevel(0);
            return;
        }

        if (_phase >= 0 || now < _nextAuto || !Application.isFocused)
            return;
        _slow = _fps < _target.Value - 5 ? _slow + 1 : 0;
        _fast = _fps > _target.Value - 2 ? _fast + 1 : 0;
        if (_slow >= 3)
        {
            Adaptive.SetLevel(Adaptive.Level + 1);
            _slow = 0;
            _nextAuto = now + 3f;
        }
        else if (_fast >= 15 && Adaptive.Level > 0)
        {
            Adaptive.SetLevel(Adaptive.Level - 1);
            _fast = 0;
            _nextAuto = now + 5f;
        }
    }

    private void StartTest()
    {
        _with.Clear();
        _without.Clear();
        _result = "";
        _phase = 0;
        _phaseStarted = Time.unscaledTime;
        _host.SetModForTest(true);
    }

    private void StepTest(float delta)
    {
        var into = Time.unscaledTime - _phaseStarted;
        if (into > SettleSeconds)
            (_phase % 2 == 0 ? _with : _without).Add(delta);
        if (into < PhaseSeconds)
            return;
        _phase++;
        _phaseStarted = Time.unscaledTime;
        if (_phase < Phases)
        {
            _host.SetModForTest(_phase % 2 == 0);
            return;
        }

        _phase = -1;
        _host.SetModForTest(true);
        Report();
    }

    private static (float Average, float Low) Measure(List<float> frames)
    {
        if (frames.Count == 0)
            return (0f, 0f);
        var sorted = frames.OrderByDescending(f => f).ToList();
        var slowest = Math.Max(1, sorted.Count / 100);
        return (frames.Count / frames.Sum(), slowest / sorted.Take(slowest).Sum());
    }

    private void Report()
    {
        var on = Measure(_with);
        var off = Measure(_without);
        var text = new StringBuilder();
        text.Append($"Mod on:  {on.Average:0} FPS, slowest 1% {on.Low:0}\n");
        text.Append($"Mod off: {off.Average:0} FPS, slowest 1% {off.Low:0}");
        var graphics = PlayerSettings.graphics;
        if (graphics != null && (graphics.Vsync || graphics.FpsLimit > 0 && on.Average > graphics.FpsLimit - 3))
            text.Append("\nVsync or the FPS limit may be holding these down.");
        _result = text.ToString();
        _resultUntil = Time.unscaledTime + 90f;
        Plugin.LogInfo("FPS test\n" + _result);
        try
        {
            File.AppendAllText(Path.Combine(Paths.BepInExRootPath, "PTA_Optimisation_fps.txt"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm}\n{_result}\n\n");
        }
        catch (Exception ex)
        {
            Plugin.LogWarning("The FPS result could not be saved: " + ex.Message);
        }
    }

    private bool ShowResult => _result.Length > 0 && Time.unscaledTime < _resultUntil;

    // Unity runs its whole GUI pass for any component with an OnGUI, drawing or not, so the readout is its own component
    // and only on while there is something to show.
    private sealed class Readout : MonoBehaviour
    {
        internal ClientDriver Driver = null!;
        private void Awake() => useGUILayout = false;
        private void OnGUI() { if (Event.current.type == EventType.Repaint) Driver.DrawReadout(); }
    }

    private void DrawReadout()
    {
        var showResult = ShowResult;
        _style ??= new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 14 };
        var text = new StringBuilder();
        if (_overlay.Value)
        {
            var units = UnitRegistry.allUnits;
            text.Append($"{_fps:0} FPS   slowest 1% {_low:0}   worst {_worst:0} ms   units {units?.Count ?? 0}");
            if (_auto.Value)
                text.Append($"\nAuto FPS step {Adaptive.Level} of {Adaptive.MaxLevel}, target {_target.Value}");
        }

        if (_phase >= 0)
            text.Append($"\nFPS test {_phase + 1} of {Phases}: mod {(_phase % 2 == 0 ? "on" : "off")}");
        else if (showResult)
            text.Append('\n').Append(_result);
        var content = new GUIContent(text.ToString().Trim('\n'));
        var size = _style.CalcSize(content);
        GUI.Box(new Rect(10f, 10f, size.x + 12f, _style.CalcHeight(content, size.x + 12f) + 6f), content, _style);
    }

    private void DrawTest()
    {
        if (_phase >= 0)
        {
            GUILayout.Label($"Running, part {_phase + 1} of {Phases}. Keep flying.");
            return;
        }

        GUILayout.BeginVertical();
        if (GUILayout.Button("Run the 60 second FPS test", GUILayout.ExpandWidth(true)))
            StartTest();
        if (_result.Length > 0)
            GUILayout.Label(_result);
        GUILayout.EndVertical();
    }

    private void DrawPresets()
    {
        if (GUILayout.Button("Looks first", GUILayout.ExpandWidth(true)))
            Apply(0);
        if (GUILayout.Button("Balanced", GUILayout.ExpandWidth(true)))
            Apply(1);
        if (GUILayout.Button("Potato", GUILayout.ExpandWidth(true)))
            Apply(2);
    }

    private void Set(string key, object value)
    {
        foreach (var definition in _config.Keys)
            if (definition.Key == key)
            {
                _config[definition].BoxedValue = value;
                return;
            }

        Plugin.LogWarning($"Preset: no setting called {key}");
    }

    // 0 looks first, 1 balanced, 2 potato
    private void Apply(int preset)
    {
        Set("Draw distance", new[] { 25000f, 15000f, 8000f }[preset]);
        Set("Ship distance", new[] { 45000f, 30000f, 15000f }[preset]);
        Set("Updates a second", new[] { 0, 30, 15 }[preset]);
        Set("Range km", new[] { 60f, 40f, 20f }[preset]);
        Set("Smoke distance", new[] { 30000f, 12000f, 4000f }[preset]);
        Set("Smoke amount", new[] { 100f, 100f, 40f }[preset]);
        Set("Mushroom cloud amount", new[] { 100f, 60f, 25f }[preset]);
        Set("Dust distance", new[] { 10000f, 4000f, 1000f }[preset]);
        Set("Light distance", new[] { 20000f, 6000f, 1000f }[preset]);
        Set("Scorch marks", new[] { 30, 20, 5 }[preset]);
        Set("Wreck distance", new[] { 8000f, 1500f, 500f }[preset]);
        if (!_presetsTouchGame.Value)
            return;
        try
        {
            if (preset == 0)
                RestoreGraphics();
            else
                SetGraphics(preset);
        }
        catch (Exception ex)
        {
            Plugin.LogWarning("Preset: game graphics not changed: " + ex.Message);
        }
    }

    private void SetGraphics(int preset)
    {
        var graphics = PlayerSettings.graphics;
        if (graphics == null)
            return;
        if (_backup.Value.Length == 0)
            _backup.Value = string.Join(";", new[]
            {
                graphics.ShadowQuality.ToString(), graphics.ShadowDistance.ToString(), graphics.SoftShadows.ToString(),
                graphics.VolumetricClouds.ToString(), graphics.MaxLights.ToString(), graphics.AntiAliasing.ToString(),
                graphics.LodBias.ToString(System.Globalization.CultureInfo.InvariantCulture),
                PlayerSettings.DetailSettings.GrassEnabled.ToString(),
                PlayerSettings.DetailSettings.TreeRangeMultiplier.ToString(System.Globalization.CultureInfo.InvariantCulture)
            });
        var potato = preset == 2;
        graphics.ShadowQuality = potato ? 0 : 2;
        graphics.ShadowDistance = potato ? 500 : 2000;
        graphics.SoftShadows = false;
        if (potato)
        {
            graphics.VolumetricClouds = false;
            graphics.AntiAliasing = 0;
            graphics.LodBias = 1f;
            PlayerSettings.DetailSettings.GrassEnabled = false;
            PlayerSettings.DetailSettings.TreeRangeMultiplier = 0.5f;
        }

        graphics.MaxLights = potato ? 0 : 1;
    }

    private void RestoreGraphics()
    {
        var graphics = PlayerSettings.graphics;
        var parts = _backup.Value.Split(';');
        if (graphics == null || parts.Length != 9)
            return;
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        graphics.ShadowQuality = int.Parse(parts[0]);
        graphics.ShadowDistance = int.Parse(parts[1]);
        graphics.SoftShadows = bool.Parse(parts[2]);
        graphics.VolumetricClouds = bool.Parse(parts[3]);
        graphics.MaxLights = int.Parse(parts[4]);
        graphics.AntiAliasing = int.Parse(parts[5]);
        graphics.LodBias = float.Parse(parts[6], invariant);
        PlayerSettings.DetailSettings.GrassEnabled = bool.Parse(parts[7]);
        PlayerSettings.DetailSettings.TreeRangeMultiplier = float.Parse(parts[8], invariant);
        _backup.Value = "";
    }
}
