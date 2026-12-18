using System.Reflection;
using GlobalEnums;
using HarmonyLib;
using NativeMapTravel.Warp;
using UnityEngine;

namespace NativeMapTravel.Patches;

[HarmonyPatch]
internal static class MapAndRespawnPatches
{
    private static readonly FieldInfo? ZoomedBoundsField = AccessTools.Field(typeof(GameMap), "ZoomedBounds");
    private static readonly FieldInfo? MapMarkerBoundsField = AccessTools.Field(typeof(GameMap), "MapMarkerBounds");
    private static readonly FieldInfo? PanMinXField = AccessTools.Field(typeof(GameMap), "panMinX");
    private static readonly FieldInfo? PanMaxXField = AccessTools.Field(typeof(GameMap), "panMaxX");
    private static readonly FieldInfo? PanMinYField = AccessTools.Field(typeof(GameMap), "panMinY");
    private static readonly FieldInfo? PanMaxYField = AccessTools.Field(typeof(GameMap), "panMaxY");

    [HarmonyPostfix]
    [HarmonyPatch(typeof(GameMap), "CalculateMapScrollBounds")]
    private static void GameMap_CalculateMapScrollBounds_Postfix(GameMap __instance)
    {
        if (__instance == null || ZoomedBoundsField == null || MapMarkerBoundsField == null)
        {
            return;
        }

        if (MapMarkerBoundsField.GetValue(__instance) is not Bounds fullBounds)
        {
            return;
        }

        // Expand zoomed pan limits to the full map bounds (plus a small margin) so pins along
        // the outer edges of the map can always be brought under the center reticle.
        const float edgePadding = 2.5f;
        var expanded = new Bounds(
            fullBounds.center,
            new Vector3(
                fullBounds.size.x + edgePadding * 2f,
                fullBounds.size.y + edgePadding * 2f,
                fullBounds.size.z));

        ZoomedBoundsField.SetValue(__instance, expanded);
        PanMinXField?.SetValue(__instance, expanded.min.x);
        PanMaxXField?.SetValue(__instance, expanded.max.x);
        PanMinYField?.SetValue(__instance, expanded.min.y);
        PanMaxYField?.SetValue(__instance, expanded.max.y);
    }
    [HarmonyPostfix]
    [HarmonyPatch(typeof(GameMap), "Update")]
    private static void GameMap_Update_Postfix(GameMap __instance)
    {
        NativeMapTravelPlugin.MapController?.OnGameMapUpdate(__instance);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(GameMap), "OnDisable")]
    [HarmonyPatch(typeof(GameMap), nameof(GameMap.StopPan))]
    private static void GameMap_Inactive_Postfix()
    {
        NativeMapTravelPlugin.MapController?.ResetAndHideOverlay();
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(InventoryMapManager), nameof(InventoryMapManager.ZoomIn))]
    private static void InventoryMapManager_ZoomIn_Postfix()
    {
        NativeMapTravelPlugin.MapController?.OnZoomIn();
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(InventoryMapManager), nameof(InventoryMapManager.ZoomOut))]
    [HarmonyPatch(typeof(InventoryMapManager), "OnDisable")]
    private static void InventoryMapManager_ZoomOut_Postfix()
    {
        NativeMapTravelPlugin.MapController?.ResetAndHideOverlay();
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(InventoryPaneInput), "PressSubmit")]
    private static bool InventoryPaneInput_PressSubmit_Prefix()
    {
        if (NativeMapTravelPlugin.MapController != null &&
            NativeMapTravelPlugin.MapController.ShouldSuppressVanillaSubmit())
        {
            return false;
        }

        return true;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.SetIsInventoryOpen))]
    private static void GameManager_SetIsInventoryOpen_Prefix(bool value)
    {
        if (value)
        {
            NativeMapTravelPlugin.EligibilityGuard?.CapturePreInventoryHeroState();
        }
        else
        {
            NativeMapTravelPlugin.EligibilityGuard?.ClearPreInventoryHeroState();
            NativeMapTravelPlugin.MapController?.ResetAndHideOverlay();
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.OnNextLevelReady))]
    private static void GameManager_OnNextLevelReady_Postfix(GameManager __instance)
    {
        if (__instance != null && __instance.IsMenuScene())
        {
            NativeMapTravelPlugin.MapController?.ResetAndHideOverlay();
            NativeMapTravelPlugin.VisitedBenches?.ResetLoadedProfile();
            return;
        }

        if (PlayerData.instance == null || !PlayerData.instance.isInventoryOpen)
        {
            NativeMapTravelPlugin.MapController?.ResetAndHideOverlay();
        }

        NativeMapTravelPlugin.VisitedBenches?.EnsureLoadedForCurrentProfile();
        NativeMapTravelPlugin.VisitedBenches?.SyncFromPlayerData();
        NativeMapTravelPlugin.WarpExecutor?.OnSceneReadyAfterWarp();
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.AddToBenchList))]
    private static void GameManager_AddToBenchList_Postfix(GameManager __instance)
    {
        if (__instance == null)
        {
            return;
        }

        string scene = __instance.GetSceneNameString();
        var pd = PlayerData.instance;
        if (!string.IsNullOrEmpty(scene) && pd != null)
        {
            string marker = string.Equals(pd.respawnScene, scene, System.StringComparison.OrdinalIgnoreCase)
                ? pd.respawnMarkerName
                : string.Empty;
            NativeMapTravelPlugin.VisitedBenches?.RecordBench(
                scene,
                marker,
                pd.respawnType > 0 ? pd.respawnType : 1,
                true,
                __instance.GetCurrentMapZoneEnum());
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.SetBenchRespawn), typeof(RespawnMarker), typeof(string), typeof(int))]
    private static void PlayerData_SetBenchRespawn_Marker_Postfix(RespawnMarker spawnMarker, string sceneName, int spawnType)
    {
        if (spawnMarker == null || string.IsNullOrEmpty(sceneName))
        {
            return;
        }

        MapZone zone = spawnMarker.overrideMapZone.IsEnabled && spawnMarker.overrideMapZone.Value != MapZone.NONE
            ? spawnMarker.overrideMapZone.Value
            : (GameManager.instance != null ? GameManager.instance.GetCurrentMapZoneEnum() : MapZone.NONE);

        NativeMapTravelPlugin.VisitedBenches?.RecordBench(
            sceneName,
            spawnMarker.name,
            spawnType,
            spawnMarker.respawnFacingRight,
            zone);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.SetBenchRespawn), typeof(string), typeof(string), typeof(bool))]
    private static void PlayerData_SetBenchRespawn_String_Postfix(string spawnMarker, string sceneName, bool facingRight)
    {
        if (string.IsNullOrEmpty(sceneName))
        {
            return;
        }

        MapZone zone = GameManager.instance != null ? GameManager.instance.GetCurrentMapZoneEnum() : MapZone.NONE;
        NativeMapTravelPlugin.VisitedBenches?.RecordBench(sceneName, spawnMarker, 1, facingRight, zone);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.SetBenchRespawn), typeof(string), typeof(string), typeof(int), typeof(bool))]
    private static void PlayerData_SetBenchRespawn_Full_Postfix(string spawnMarker, string sceneName, int spawnType, bool facingRight)
    {
        if (string.IsNullOrEmpty(sceneName))
        {
            return;
        }

        MapZone zone = GameManager.instance != null ? GameManager.instance.GetCurrentMapZoneEnum() : MapZone.NONE;
        NativeMapTravelPlugin.VisitedBenches?.RecordBench(sceneName, spawnMarker, spawnType, facingRight, zone);
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(HeroController), nameof(HeroController.LocateSpawnPoint))]
    private static void HeroController_LocateSpawnPoint_Postfix(ref Transform? __result)
    {
        if (__result != null || WarpExecutor.ActiveBenchWarpTarget == null)
        {
            return;
        }

        // Fallback if a bench's RespawnMarker name changed across patches: prefer an active Bench Control marker.
        Transform? fallback = null;
        if (RespawnMarker.Markers != null)
        {
            foreach (var marker in RespawnMarker.Markers)
            {
                if (marker == null)
                {
                    continue;
                }

                if (marker.gameObject.activeInHierarchy && FSMUtility.LocateFSM(marker.gameObject, "Bench Control") != null)
                {
                    __result = marker.transform;
                    return;
                }

                if (fallback == null && marker.gameObject.activeInHierarchy)
                {
                    fallback = marker.transform;
                }
            }
        }

        if (fallback != null)
        {
            __result = fallback;
            return;
        }

        var allMarkers = Object.FindObjectsByType<RespawnMarker>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < allMarkers.Length; i++)
        {
            if (allMarkers[i] != null)
            {
                __result = allMarkers[i].transform;
                return;
            }
        }
    }
}
