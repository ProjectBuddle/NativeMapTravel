using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine.AddressableAssets;

namespace NativeMapTravel.Discovery;

internal static class SceneValidator
{
    private static readonly FieldInfo? MappedParentField = AccessTools.Field(typeof(GameMapScene), "mappedParent");
    private static readonly FieldInfo? MappedIfAllMappedField = AccessTools.Field(typeof(GameMapScene), "mappedIfAllMapped");

    private static readonly Dictionary<string, bool> AddressableSceneCache = new(StringComparer.OrdinalIgnoreCase);

    public static bool HasAddressableScene(string sceneName)
    {
        if (string.IsNullOrEmpty(sceneName))
        {
            return false;
        }

        if (AddressableSceneCache.TryGetValue(sceneName, out bool cached))
        {
            return cached;
        }

        string key = "Scenes/" + sceneName;
        bool hasAnyLocator = false;
        bool found = false;

        try
        {
            foreach (var locator in Addressables.ResourceLocators)
            {
                if (locator == null)
                {
                    continue;
                }

                hasAnyLocator = true;
                if (locator.Locate(key, null, out var locations) && locations != null && locations.Count > 0)
                {
                    found = true;
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            NativeMapTravelPlugin.Log.LogWarning($"Addressables lookup failed for '{key}': {ex.Message}");
        }

        if (!hasAnyLocator)
        {
            // Fall back to SceneTeleportMap only if Addressables has not finished initializing yet.
            var teleportMap = SceneTeleportMap.GetTeleportMap();
            return teleportMap != null && teleportMap.ContainsKey(sceneName);
        }

        AddressableSceneCache[sceneName] = found;
        return found;
    }

    public static string? ResolveLoadableSceneName(
        GameMapScene parentScene,
        Dictionary<string, SceneTeleportMap.SceneInfo>? teleportMap,
        bool preferRespawnPoints)
    {
        if (parentScene == null)
        {
            return null;
        }

        string rawName = parentScene.Name;
        if (IsLoadableCandidate(rawName, teleportMap))
        {
            return rawName;
        }

        // 1. Walk GameMapScene.mappedParent chain (used by split map pieces like Bone_East_15_left -> Bone_East_15).
        var cursor = MappedParentField?.GetValue(parentScene) as GameMapScene;
        int guard = 0;
        while (cursor != null && guard++ < 8)
        {
            if (IsLoadableCandidate(cursor.Name, teleportMap))
            {
                return cursor.Name;
            }

            cursor = MappedParentField?.GetValue(cursor) as GameMapScene;
        }

        // 2. Try Silksong's native base-scene suffix stripper (WorldInfo.SubSceneNameSuffixes).
        if (!string.IsNullOrEmpty(rawName))
        {
            string baseName = GameManager.GetBaseSceneName(rawName);
            if (!string.Equals(baseName, rawName, StringComparison.OrdinalIgnoreCase) &&
                IsLoadableCandidate(baseName, teleportMap))
            {
                return baseName;
            }

            // 3. Iteratively trim trailing visual piece suffixes (_left, _right, _top, _sub, etc.).
            string trimmed = rawName;
            while (true)
            {
                int idx = trimmed.LastIndexOf('_');
                if (idx <= 0)
                {
                    break;
                }

                trimmed = trimmed.Substring(0, idx);
                if (IsLoadableCandidate(trimmed, teleportMap))
                {
                    return trimmed;
                }
            }
        }

        // 4. Check GameMapScene.mappedIfAllMapped sibling scenes.
        if (MappedIfAllMappedField?.GetValue(parentScene) is GameMapScene[] siblings && siblings.Length > 0)
        {
            string? fallback = null;
            for (int i = 0; i < siblings.Length; i++)
            {
                var s = siblings[i];
                if (s == null || !IsLoadableCandidate(s.Name, teleportMap))
                {
                    continue;
                }

                if (preferRespawnPoints && teleportMap != null &&
                    teleportMap.TryGetValue(s.Name, out var info) &&
                    info.RespawnPoints is { Count: > 0 })
                {
                    return s.Name;
                }

                fallback ??= s.Name;
            }

            if (fallback != null)
            {
                return fallback;
            }
        }

        return null;
    }

    public static void ClearCache()
    {
        AddressableSceneCache.Clear();
    }

    private static bool IsLoadableCandidate(string? sceneName, Dictionary<string, SceneTeleportMap.SceneInfo>? teleportMap)
    {
        if (string.IsNullOrEmpty(sceneName))
        {
            return false;
        }

        if (!HasAddressableScene(sceneName!))
        {
            return false;
        }

        return teleportMap == null || teleportMap.ContainsKey(sceneName!);
    }
}
