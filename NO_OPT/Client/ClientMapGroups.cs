using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using NO_OPT.Modules;
using TMPro;
using UnityEngine;

namespace NO_OPT.Client;

// On the big map, vehicles, buildings and ships of one side that sit on top of each other become one icon with a count.
// Planes, missiles, your selected targets and your own aircraft are never grouped.
[Part(Side.Client, "--- Client - Map ---", "Group Crowded Map Icons", false,
    "Groups crowded ground and ship icons on the big map into one with a count.")]
internal sealed class ClientMapGroups : Part
{
    private static ConfigEntry<float> _cell = null!;
    private static readonly List<UnitMapIcon> Hidden = [];
    private static readonly Dictionary<(int, int, FactionHQ?, int), (UnitMapIcon Icon, int Count)> Cells = [];
    private static readonly Dictionary<UnitMapIcon, TextMeshProUGUI> Labels = [];
    private static float _next;

    protected override void Configure()
    {
        _cell = Ui.Add(Config, Ui.Map, "Group size", "Group icons closer than (pixels)", 28f,
            "Icons of one side and kind within this distance on screen are grouped.",
            new AcceptableValueRange<float>(10f, 80f));
    }

    protected override void OnDisable()
    {
        Restore();
        foreach (var label in Labels.Values)
            if (label != null)
                Object.Destroy(label.gameObject);
        Labels.Clear();
    }

    private static void Restore()
    {
        foreach (var icon in Hidden)
            if (icon != null && !icon.gameObject.activeSelf)
                icon.gameObject.SetActive(true);
        Hidden.Clear();
        var gone = new List<UnitMapIcon>();
        foreach (var pair in Labels)
        {
            if (pair.Key == null || pair.Value == null)
            {
                if (pair.Value != null)
                    Object.Destroy(pair.Value.gameObject);
                gone.Add(pair.Key!);
                continue;
            }
            pair.Value.enabled = false;
        }
        foreach (var key in gone)
            Labels.Remove(key);
    }

    private static void Group(DynamicMap map)
    {
        Restore();
        Cells.Clear();
        var size = Mathf.Max(10f, _cell.Value) * Screen.height / 1080f;
        var local = SceneSingleton<CombatHUD>.i != null ? SceneSingleton<CombatHUD>.i.aircraft : null;
        foreach (var entry in map.mapIcons)
        {
            if (entry is not UnitMapIcon icon || !icon.gameObject.activeSelf || icon.unit == null ||
                icon.unit == local || map.selectedIcons.Contains(icon))
                continue;
            var kind = icon.unit is GroundVehicle ? 0 : icon.unit is Building ? 1 : icon.unit is Ship ? 2 : -1;
            if (kind < 0)
                continue;
            var position = icon.transform.position;
            var key = (Mathf.FloorToInt(position.x / size), Mathf.FloorToInt(position.y / size),
                (FactionHQ?)icon.unit.NetworkHQ, kind);
            if (!Cells.TryGetValue(key, out var cell))
            {
                Cells[key] = (icon, 1);
                continue;
            }

            Cells[key] = (cell.Icon, cell.Count + 1);
            icon.gameObject.SetActive(false);
            Hidden.Add(icon);
        }

        foreach (var cell in Cells.Values)
        {
            if (cell.Count < 2)
                continue;
            var label = Label(map, cell.Icon);
            label.text = cell.Count.ToString();
            label.enabled = true;
            label.transform.position = cell.Icon.transform.position + new Vector3(size * 0.45f, -size * 0.35f, 0f);
        }
    }

    private static TextMeshProUGUI Label(DynamicMap map, UnitMapIcon icon)
    {
        if (Labels.TryGetValue(icon, out var label) && label != null)
            return label;
        var holder = new GameObject("pta-count", typeof(RectTransform));
        // the map's own panel: the icon and the layer under it are scaled with the map's zoom, which made the count huge
        holder.transform.SetParent(map.transform, false);
        holder.transform.localScale = Vector3.one;
        label = holder.AddComponent<TextMeshProUGUI>();
        label.fontSize = 14f;
        label.alignment = TextAlignmentOptions.Center;
        label.raycastTarget = false;
        label.rectTransform.sizeDelta = new Vector2(40f, 20f);
        Labels[icon] = label;
        return label;
    }

    [HarmonyPatch]
    private static class Patches
    {
        [HarmonyPatch(typeof(DynamicMap), nameof(DynamicMap.UpdateIcons))]
        [HarmonyPostfix]
        private static void Update(DynamicMap __instance)
        {
            if (!DynamicMap.mapMaximized || Time.unscaledTime < _next)
                return;
            _next = Time.unscaledTime + 0.3f;
            Group(__instance);
        }

        [HarmonyPatch(typeof(DynamicMap), nameof(DynamicMap.Minimize))]
        [HarmonyPrefix]
        private static void Closed() => Restore();
    }
}
