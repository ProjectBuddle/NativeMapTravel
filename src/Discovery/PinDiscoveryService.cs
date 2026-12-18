using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using GlobalEnums;
using HarmonyLib;
using NativeMapTravel.Config;
using TeamCherry.Localization;
using UnityEngine;

namespace NativeMapTravel.Discovery;

internal sealed class PinDiscoveryService
{
    private static readonly FieldInfo? ActivePinsField = AccessTools.Field(typeof(MapPin), "_activePins");

    private static readonly Dictionary<FastTravelLocations, string> BellwayUnlockBools = new()
    {
        { FastTravelLocations.Bonetown, nameof(PlayerData.UnlockedFastTravel) },
        { FastTravelLocations.Docks, nameof(PlayerData.UnlockedDocksStation) },
        { FastTravelLocations.BoneforestEast, nameof(PlayerData.UnlockedBoneforestEastStation) },
        { FastTravelLocations.Greymoor, nameof(PlayerData.UnlockedGreymoorStation) },
        { FastTravelLocations.Belltown, nameof(PlayerData.UnlockedBelltownStation) },
        { FastTravelLocations.CoralTower, nameof(PlayerData.UnlockedCoralTowerStation) },
        { FastTravelLocations.City, nameof(PlayerData.UnlockedCityStation) },
        { FastTravelLocations.Peak, nameof(PlayerData.UnlockedPeakStation) },
        { FastTravelLocations.Shellwood, nameof(PlayerData.UnlockedShellwoodStation) },
        { FastTravelLocations.Bone, nameof(PlayerData.UnlockedFastTravel) },
        { FastTravelLocations.Shadow, nameof(PlayerData.UnlockedShadowStation) },
        { FastTravelLocations.Aqueduct, nameof(PlayerData.UnlockedAqueductStation) }
    };

    private static readonly Dictionary<TubeTravelLocations, string> VentricaUnlockBools = new()
    {
        { TubeTravelLocations.Hub, string.Empty },
        { TubeTravelLocations.Song, nameof(PlayerData.UnlockedSongTube) },
        { TubeTravelLocations.Under, nameof(PlayerData.UnlockedUnderTube) },
        { TubeTravelLocations.CityBellway, nameof(PlayerData.UnlockedCityBellwayTube) },
        { TubeTravelLocations.Hang, nameof(PlayerData.UnlockedHangTube) },
        { TubeTravelLocations.Enclave, nameof(PlayerData.UnlockedEnclaveTube) },
        { TubeTravelLocations.Arborium, nameof(PlayerData.UnlockedArboriumTube) }
    };

    private static readonly string[] IgnoredPinTokens =
    {
        "shop", "merchant", "vendor", "spa", "spring", "cocoon", "blue_health",
        "flea", "quest", "corpse", "shade", "compass", "boss", "shrine",
        "marker", "dream", "pin_npc", "forge", "craft"
    };

    private readonly ModConfig _config;
    private readonly TargetOverrideTable _overrides;
    private readonly VisitedBenchStore _visitedBenches;

    private readonly Dictionary<string, FastTravelLocations> _bellwaySceneLookup = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TubeTravelLocations> _ventricaSceneLookup = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<WarpTarget> _cachedTargets = new();
    private bool _lookupsBuilt;
    private float _lastRefreshTime = -10f;
    private bool _loggedPinSummary;

    public PinDiscoveryService(ModConfig config, TargetOverrideTable overrides, VisitedBenchStore visitedBenches)
    {
        _config = config;
        _overrides = overrides;
        _visitedBenches = visitedBenches;
    }

    public IReadOnlyList<WarpTarget> GetActiveTargets(GameMap gameMap, bool forceRefresh = false)
    {
        EnsureLookups();

        float now = Time.unscaledTime;
        if (!forceRefresh && now - _lastRefreshTime < 0.25f && _cachedTargets.Count > 0)
        {
            return _cachedTargets;
        }

        _lastRefreshTime = now;
        _cachedTargets.Clear();

        var pd = PlayerData.instance;
        if (gameMap == null || pd == null)
        {
            return _cachedTargets;
        }

        _visitedBenches.EnsureLoadedForCurrentProfile();

        var pins = EnumerateActiveMapPins(gameMap);
        var teleportMap = SceneTeleportMap.GetTeleportMap();
        var benchCountsPerScene = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var pin in pins)
        {
            if (pin == null || !pin.gameObject.activeInHierarchy)
            {
                continue;
            }

            var parentScene = pin.GetComponentInParent<GameMapScene>(includeInactive: true);
            if (parentScene == null)
            {
                continue;
            }

            string rawSceneName = parentScene.Name;
            if (string.IsNullOrEmpty(rawSceneName))
            {
                continue;
            }

            if (!TryClassifyPin(pin, rawSceneName, out WarpTargetKind kind))
            {
                continue;
            }

            var overrideEntry = _overrides.FindMatch(rawSceneName, kind, pin.name);
            if (overrideEntry is { exclude: true })
            {
                continue;
            }

            string? resolvedScene = !string.IsNullOrEmpty(overrideEntry?.targetSceneName)
                ? overrideEntry!.targetSceneName
                : SceneValidator.ResolveLoadableSceneName(parentScene, teleportMap, preferRespawnPoints: kind == WarpTargetKind.Bench);

            if (string.IsNullOrEmpty(resolvedScene))
            {
                if (_config.VerboseLogging.Value && !_loggedPinSummary)
                {
                    NativeMapTravelPlugin.Log.LogWarning($"Skipping pin '{pin.name}' on map piece '{rawSceneName}': no loadable scene found.");
                }

                continue;
            }

            string sceneName = resolvedScene!;
            if (overrideEntry == null && !string.Equals(sceneName, rawSceneName, StringComparison.OrdinalIgnoreCase))
            {
                overrideEntry = _overrides.FindMatch(sceneName, kind, pin.name);
                if (overrideEntry is { exclude: true })
                {
                    continue;
                }
            }

            if (!IsTargetEnabledAndUnlocked(kind, sceneName, rawSceneName, parentScene, pd, overrideEntry))
            {
                continue;
            }

            MapZone mapZone = gameMap.GetMapZoneForScene(parentScene.transform);
            if (mapZone == MapZone.NONE && teleportMap != null && teleportMap.TryGetValue(sceneName, out var mapSceneInfo))
            {
                mapZone = mapSceneInfo.MapZone;
            }

            int pinIndex = 0;
            if (kind == WarpTargetKind.Bench)
            {
                benchCountsPerScene.TryGetValue(sceneName, out pinIndex);
                benchCountsPerScene[sceneName] = pinIndex + 1;
            }

            var target = BuildTarget(pin, kind, sceneName, mapZone, pinIndex, overrideEntry, teleportMap);
            if (target != null)
            {
                _cachedTargets.Add(target);
            }
        }

        if (_config.VerboseLogging.Value && !_loggedPinSummary)
        {
            _loggedPinSummary = true;
            NativeMapTravelPlugin.Log.LogInfo($"Discovered {_cachedTargets.Count} eligible warp target(s) from {pins.Count} map pin(s).");
        }

        return _cachedTargets;
    }

    public void InvalidateCache()
    {
        _lastRefreshTime = -10f;
        _cachedTargets.Clear();
        _loggedPinSummary = false;
    }

    private WarpTarget? BuildTarget(
        MapPin pin,
        WarpTargetKind kind,
        string sceneName,
        MapZone mapZone,
        int benchIndex,
        TargetOverrideEntry? overrideEntry,
        Dictionary<string, SceneTeleportMap.SceneInfo>? teleportMap)
    {
        string areaName = ResolveAreaName(mapZone, sceneName);
        string displayName = !string.IsNullOrEmpty(overrideEntry?.displayName)
            ? overrideEntry!.displayName
            : FormatDefaultDisplayName(kind, areaName, sceneName, benchIndex);

        if (kind == WarpTargetKind.Bench)
        {
            var (markerName, respawnType, facingRight) = ResolveBenchRespawn(sceneName, benchIndex, overrideEntry, teleportMap);
            if (string.IsNullOrEmpty(markerName))
            {
                if (_config.VerboseLogging.Value)
                {
                    NativeMapTravelPlugin.Log.LogWarning($"Skipping bench pin '{pin.name}' in '{sceneName}': no respawn marker found.");
                }

                return null;
            }

            return new WarpTarget
            {
                Id = $"bench:{sceneName}:{markerName}:{benchIndex}",
                Kind = WarpTargetKind.Bench,
                SceneName = sceneName,
                DisplayName = displayName,
                AreaName = areaName,
                MapZone = mapZone,
                RespawnMarkerName = markerName,
                RespawnType = respawnType,
                FacingRight = facingRight,
                Pin = pin,
                PinTransform = pin.transform
            };
        }

        string defaultGate = kind == WarpTargetKind.Bellway ? "door_fastTravelExit" : "door_tubeEnter";
        string entryGate = ResolveStationGate(sceneName, overrideEntry?.entryGateName, defaultGate, teleportMap);
        string fallbackMarker = ResolveFallbackMarker(sceneName, teleportMap);

        return new WarpTarget
        {
            Id = $"{kind.ToString().ToLowerInvariant()}:{sceneName}",
            Kind = kind,
            SceneName = sceneName,
            DisplayName = displayName,
            AreaName = areaName,
            MapZone = mapZone,
            EntryGateName = entryGate,
            RespawnMarkerName = fallbackMarker,
            RespawnType = 0,
            Pin = pin,
            PinTransform = pin.transform
        };
    }

    private (string markerName, int respawnType, bool facingRight) ResolveBenchRespawn(
        string sceneName,
        int benchIndex,
        TargetOverrideEntry? overrideEntry,
        Dictionary<string, SceneTeleportMap.SceneInfo>? teleportMap)
    {
        int respawnType = overrideEntry is { respawnType: >= 0 } ? overrideEntry.respawnType : 1;
        bool facingRight = true;

        if (!string.IsNullOrEmpty(overrideEntry?.respawnMarkerName))
        {
            return (overrideEntry!.respawnMarkerName, respawnType, facingRight);
        }

        var recorded = _visitedBenches.GetBestRecord(sceneName, benchIndex);
        if (recorded != null && !string.IsNullOrEmpty(recorded.respawnMarkerName))
        {
            return (recorded.respawnMarkerName, recorded.respawnType, recorded.facingRight);
        }

        var pd = PlayerData.instance;
        if (pd != null &&
            string.Equals(pd.respawnScene, sceneName, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrEmpty(pd.respawnMarkerName))
        {
            return (pd.respawnMarkerName, pd.respawnType, true);
        }

        if (teleportMap != null && TryFindSceneInfo(teleportMap, sceneName, out var sceneInfo) && sceneInfo.RespawnPoints != null)
        {
            var benchCandidates = new List<string>();
            var fallbackCandidates = new List<string>();

            foreach (string point in sceneInfo.RespawnPoints)
            {
                if (string.IsNullOrEmpty(point))
                {
                    continue;
                }

                if (point.IndexOf("hazard", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }

                if (point.IndexOf("bench", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    point.IndexOf("rest", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    benchCandidates.Add(point);
                }
                else
                {
                    fallbackCandidates.Add(point);
                }
            }

            if (benchCandidates.Count > 0)
            {
                string picked = benchCandidates[Mathf.Clamp(benchIndex, 0, benchCandidates.Count - 1)];
                return (picked, 1, true);
            }

            if (fallbackCandidates.Count > 0)
            {
                string picked = fallbackCandidates[Mathf.Clamp(benchIndex, 0, fallbackCandidates.Count - 1)];
                return (picked, 1, true);
            }
        }

        return ("Death Respawn Marker", 1, true);
    }

    private static string ResolveStationGate(
        string sceneName,
        string? overrideGate,
        string defaultGate,
        Dictionary<string, SceneTeleportMap.SceneInfo>? teleportMap)
    {
        string preferred = !string.IsNullOrEmpty(overrideGate) ? overrideGate! : defaultGate;

        if (teleportMap == null || !TryFindSceneInfo(teleportMap, sceneName, out var info) || info.TransitionGates == null || info.TransitionGates.Count == 0)
        {
            return preferred;
        }

        foreach (string gate in info.TransitionGates)
        {
            if (string.Equals(gate, preferred, StringComparison.OrdinalIgnoreCase))
            {
                return gate;
            }
        }

        foreach (string gate in info.TransitionGates)
        {
            if (gate.IndexOf("fastTravel", StringComparison.OrdinalIgnoreCase) >= 0 ||
                gate.IndexOf("tube", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return gate;
            }
        }

        return info.TransitionGates[0];
    }

    private static string ResolveFallbackMarker(
        string sceneName,
        Dictionary<string, SceneTeleportMap.SceneInfo>? teleportMap)
    {
        if (teleportMap != null && TryFindSceneInfo(teleportMap, sceneName, out var info) && info.RespawnPoints is { Count: > 0 })
        {
            return info.RespawnPoints[0];
        }

        return string.Empty;
    }

    private static bool TryFindSceneInfo(
        Dictionary<string, SceneTeleportMap.SceneInfo> teleportMap,
        string sceneName,
        out SceneTeleportMap.SceneInfo info)
    {
        if (teleportMap.TryGetValue(sceneName, out info))
        {
            return true;
        }

        foreach (var kvp in teleportMap)
        {
            if (kvp.Key.StartsWith(sceneName, StringComparison.OrdinalIgnoreCase))
            {
                info = kvp.Value;
                return true;
            }
        }

        info = null!;
        return false;
    }

    private bool IsTargetEnabledAndUnlocked(
        WarpTargetKind kind,
        string sceneName,
        string rawSceneName,
        GameMapScene parentScene,
        PlayerData pd,
        TargetOverrideEntry? overrideEntry)
    {
        switch (kind)
        {
            case WarpTargetKind.Bench:
                if (!string.IsNullOrEmpty(overrideEntry?.unlockPlayerDataBool) &&
                    !TryGetPlayerDataBool(pd, overrideEntry!.unlockPlayerDataBool))
                {
                    return false;
                }

                // Vanilla Silksong does not consistently populate scenesEncounteredBench for all benches;
                // active bench MapPins are already gated by MapPin.CanBeActive() and MapPinConditional,
                // so verifying the room has been visited (or recorded as a respawn/bench) covers existing saves.
                if (_visitedBenches.HasVisitedScene(sceneName) || _visitedBenches.HasVisitedScene(rawSceneName))
                {
                    return true;
                }

                if (parentScene.IsVisited)
                {
                    return true;
                }

                if (pd.scenesVisited != null &&
                    (pd.scenesVisited.Contains(sceneName) || pd.scenesVisited.Contains(rawSceneName)))
                {
                    return true;
                }

                if (pd.scenesMapped != null &&
                    (pd.scenesMapped.Contains(sceneName) || pd.scenesMapped.Contains(rawSceneName)))
                {
                    return true;
                }

                return false;

            case WarpTargetKind.Bellway:
                if (!_config.AllowBellways.Value)
                {
                    return false;
                }

                if (!string.IsNullOrEmpty(overrideEntry?.unlockPlayerDataBool))
                {
                    return TryGetPlayerDataBool(pd, overrideEntry!.unlockPlayerDataBool) &&
                           (pd.scenesVisited == null || pd.scenesVisited.Contains(sceneName) || !string.Equals(sceneName, "Bone_05", StringComparison.OrdinalIgnoreCase));
                }

                if (_bellwaySceneLookup.TryGetValue(sceneName, out var bellwayLoc) &&
                    BellwayUnlockBools.TryGetValue(bellwayLoc, out string bellwayBool) &&
                    !string.IsNullOrEmpty(bellwayBool))
                {
                    bool unlocked = TryGetPlayerDataBool(pd, bellwayBool);
                    if (bellwayLoc == FastTravelLocations.Bone)
                    {
                        return unlocked && pd.scenesVisited != null && pd.scenesVisited.Contains(sceneName);
                    }

                    return unlocked;
                }

                return pd.UnlockedFastTravel && pd.scenesVisited != null && pd.scenesVisited.Contains(sceneName);

            case WarpTargetKind.Ventrica:
                if (!_config.AllowVentrica.Value)
                {
                    return false;
                }

                if (!string.IsNullOrEmpty(overrideEntry?.unlockPlayerDataBool))
                {
                    return TryGetPlayerDataBool(pd, overrideEntry!.unlockPlayerDataBool);
                }

                if (_ventricaSceneLookup.TryGetValue(sceneName, out var tubeLoc) &&
                    VentricaUnlockBools.TryGetValue(tubeLoc, out string tubeBool))
                {
                    if (string.IsNullOrEmpty(tubeBool))
                    {
                        return pd.UnlockedAnyTube || (pd.scenesVisited != null && pd.scenesVisited.Contains(sceneName));
                    }

                    return TryGetPlayerDataBool(pd, tubeBool);
                }

                return pd.UnlockedAnyTube && pd.scenesVisited != null && pd.scenesVisited.Contains(sceneName);

            default:
                return false;
        }
    }

    private bool TryClassifyPin(MapPin pin, string sceneName, out WarpTargetKind kind)
    {
        string objName = pin.name ?? string.Empty;
        string parentName = pin.transform.parent != null ? pin.transform.parent.name : string.Empty;
        var sr = pin.GetComponent<SpriteRenderer>();
        string spriteName = sr != null && sr.sprite != null ? sr.sprite.name : string.Empty;
        string combined = $"{objName} {spriteName} {parentName}";

        if (ContainsToken(combined, "tube") || ContainsToken(combined, "ventrica") || ContainsToken(combined, "subway"))
        {
            kind = WarpTargetKind.Ventrica;
            return true;
        }

        if (ContainsToken(combined, "stag") || ContainsToken(combined, "bellway") || ContainsToken(combined, "fast_travel") || ContainsToken(combined, "fasttravel"))
        {
            kind = WarpTargetKind.Bellway;
            return true;
        }

        if (ContainsToken(combined, "bench") || ContainsToken(combined, "rest"))
        {
            kind = WarpTargetKind.Bench;
            return true;
        }

        for (int i = 0; i < IgnoredPinTokens.Length; i++)
        {
            if (ContainsToken(combined, IgnoredPinTokens[i]))
            {
                kind = WarpTargetKind.Bench;
                return false;
            }
        }

        if (_overrides.TryGetKindOverride(sceneName, objName, out kind))
        {
            var entry = _overrides.FindMatch(sceneName, kind, objName);
            if (entry != null && !string.IsNullOrEmpty(entry.pinNameContains))
            {
                return true;
            }
        }

        if (_config.VerboseLogging.Value && !_loggedPinSummary)
        {
            NativeMapTravelPlugin.Log.LogInfo($"Unclassified active pin '{objName}' (sprite='{spriteName}', scene='{sceneName}').");
        }

        kind = WarpTargetKind.Bench;
        return false;
    }

    private static List<MapPin> EnumerateActiveMapPins(GameMap gameMap)
    {
        if (ActivePinsField?.GetValue(null) is List<MapPin> staticPins && staticPins.Count > 0)
        {
            return staticPins;
        }

        var found = gameMap.GetComponentsInChildren<MapPin>(includeInactive: false);
        return new List<MapPin>(found);
    }

    private void EnsureLookups()
    {
        if (_lookupsBuilt)
        {
            return;
        }

        _lookupsBuilt = true;

        foreach (FastTravelLocations loc in Enum.GetValues(typeof(FastTravelLocations)))
        {
            string? scene = FastTravelScenes.GetSceneName(loc);
            if (!string.IsNullOrEmpty(scene) && !_bellwaySceneLookup.ContainsKey(scene))
            {
                _bellwaySceneLookup[scene] = loc;
            }
        }

        foreach (TubeTravelLocations loc in Enum.GetValues(typeof(TubeTravelLocations)))
        {
            string? scene = FastTravelScenes.GetSceneName(loc);
            if (!string.IsNullOrEmpty(scene) && !_ventricaSceneLookup.ContainsKey(scene))
            {
                _ventricaSceneLookup[scene] = loc;
            }
        }
    }

    private static string ResolveAreaName(MapZone mapZone, string sceneName)
    {
        if (mapZone != MapZone.NONE)
        {
            try
            {
                string localized = GameManager.GetFormattedMapZoneStringV2(mapZone);
                if (!string.IsNullOrWhiteSpace(localized))
                {
                    return CleanLocalizationString(localized);
                }
            }
            catch
            {
                // Fall back to direct Language lookup.
            }

            try
            {
                string raw = Language.Get(mapZone.ToString(), "Map Zones");
                if (!string.IsNullOrWhiteSpace(raw) && !raw.StartsWith("!!", StringComparison.Ordinal))
                {
                    return CleanLocalizationString(raw);
                }
            }
            catch
            {
                // Fall back to formatted enum name.
            }

            return HumanizeIdentifier(mapZone.ToString());
        }

        return HumanizeIdentifier(sceneName);
    }

    private static string FormatDefaultDisplayName(WarpTargetKind kind, string areaName, string sceneName, int benchIndex)
    {
        string suffix = kind switch
        {
            WarpTargetKind.Bellway => "Bellway",
            WarpTargetKind.Ventrica => "Ventrica",
            _ => "Bench"
        };

        if (!string.IsNullOrWhiteSpace(areaName))
        {
            return $"{areaName} {suffix}";
        }

        return $"{HumanizeIdentifier(sceneName)} {suffix}";
    }

    private static string CleanLocalizationString(string value)
    {
        string cleaned = value.Replace("<br>", " ").Replace("\r", " ").Replace("\n", " ");
        return Regex.Replace(cleaned, @"\s+", " ").Trim();
    }

    private static string HumanizeIdentifier(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string[] parts = raw.Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            string p = parts[i].ToLowerInvariant();
            parts[i] = char.ToUpperInvariant(p[0]) + p.Substring(1);
        }

        return string.Join(" ", parts);
    }

    private static bool TryGetPlayerDataBool(PlayerData pd, string fieldName)
    {
        try
        {
            return pd.GetBool(fieldName);
        }
        catch
        {
            return false;
        }
    }

    private static bool ContainsToken(string haystack, string token)
    {
        return haystack.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
