using UnityEngine;

namespace NO_OPT.Client;

// Two numbers the distance and effect parts read: how much Auto FPS is tightening, and how far the view is zoomed in.
internal static class Adaptive
{
    private static readonly float[] DistanceByLevel = [1f, 0.8f, 0.65f, 0.5f, 0.4f];
    private static readonly float[] EffectsByLevel = [1f, 0.75f, 0.5f, 0.35f, 0.25f];

    internal static int Level { get; private set; }
    internal static float Zoom { get; private set; } = 1f;
    internal static bool ZoomAware = true;

    internal static float DistanceScale => DistanceByLevel[Level] * Zoom;
    internal static float EffectScale => EffectsByLevel[Level];
    internal static int MaxLevel => DistanceByLevel.Length - 1;

    internal static void SetLevel(int level) => Level = Mathf.Clamp(level, 0, MaxLevel);

    internal static void UpdateZoom()
    {
        var zoom = 1f;
        var state = SceneSingleton<CameraStateManager>.i;
        var camera = state != null ? state.mainCamera : null;
        if (ZoomAware && camera != null)
        {
            // zoomed in means narrower than the view the player set, not narrower than some fixed view
            var normal = Mathf.Clamp(Mathf.Min(PlayerSettings.defaultFoV, PlayerSettings.defaultExternalFoV) * 0.5f, 5f, 80f);
            var half = Mathf.Clamp(camera.fieldOfView * 0.5f, 0.5f, 80f);
            zoom = Mathf.Clamp(Mathf.Tan(normal * Mathf.Deg2Rad) / Mathf.Tan(half * Mathf.Deg2Rad), 1f, 4f);
            if (zoom < 1.1f) zoom = 1f;
        }

        Zoom = zoom;
    }

    internal static bool TryCamera(out Vector3 position)
    {
        var state = SceneSingleton<CameraStateManager>.i;
        position = state != null ? state.transform.position : default;
        return state != null;
    }

    // Past this many metres from the camera (further when zoomed in)
    internal static bool Beyond(Vector3 world, float metres)
    {
        if (metres <= 0f || !TryCamera(out var camera))
            return false;
        var limit = metres * DistanceScale;
        return (world - camera).sqrMagnitude > limit * limit;
    }
}
