using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using GlobalEnums;
using UnityEngine;

namespace NativeMapTravel.Discovery;

[Serializable]
public sealed class VisitedBenchRecord
{
    public string sceneName = string.Empty;
    public string respawnMarkerName = string.Empty;
    public int respawnType = 1;
    public bool facingRight = true;
    public int mapZone;
}

[Serializable]
public sealed class VisitedBenchSaveFile
{
    public int profileId;
    public VisitedBenchRecord[] benches = Array.Empty<VisitedBenchRecord>();
}

internal sealed class VisitedBenchStore
{
    private readonly Dictionary<string, List<VisitedBenchRecord>> _byScene = new(StringComparer.OrdinalIgnoreCase);
    private int _loadedProfileId = -1;

    private static string StoreDir => Path.Combine(Paths.ConfigPath, "NativeMapTravel_saves");

    public void EnsureLoadedForCurrentProfile()
    {
        int profileId = GetActiveProfileId();
        if (profileId <= 0 || profileId == _loadedProfileId)
        {
            return;
        }

        _loadedProfileId = profileId;
        _byScene.Clear();

        string path = GetSlotPath(profileId);
        if (File.Exists(path))
        {
            try
            {
                var data = JsonUtility.FromJson<VisitedBenchSaveFile>(File.ReadAllText(path));
                if (data?.benches != null)
                {
                    foreach (var record in data.benches)
                    {
                        if (record != null && !string.IsNullOrEmpty(record.sceneName))
                        {
                            AddInMemory(record);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                NativeMapTravelPlugin.Log.LogWarning($"Could not read visited bench cache for slot {profileId}: {ex.Message}");
            }
        }

        SyncFromPlayerData();
    }

    public void RecordBench(string sceneName, string markerName, int respawnType, bool facingRight, MapZone mapZone)
    {
        if (string.IsNullOrEmpty(sceneName))
        {
            return;
        }

        EnsureLoadedForCurrentProfile();

        var record = new VisitedBenchRecord
        {
            sceneName = sceneName,
            respawnMarkerName = markerName ?? string.Empty,
            respawnType = respawnType,
            facingRight = facingRight,
            mapZone = (int)mapZone
        };

        if (AddInMemory(record))
        {
            Save();
        }
    }

    public void SyncFromPlayerData()
    {
        var pd = PlayerData.instance;
        if (pd == null)
        {
            return;
        }

        bool dirty = false;

        if (!string.IsNullOrEmpty(pd.respawnScene) && !string.IsNullOrEmpty(pd.respawnMarkerName))
        {
            dirty |= AddInMemory(new VisitedBenchRecord
            {
                sceneName = pd.respawnScene,
                respawnMarkerName = pd.respawnMarkerName,
                respawnType = pd.respawnType > 0 ? pd.respawnType : 1,
                facingRight = true,
                mapZone = (int)pd.mapZone
            });
        }

        if (pd.scenesEncounteredBench != null)
        {
            foreach (string scene in pd.scenesEncounteredBench)
            {
                if (!string.IsNullOrEmpty(scene) && !_byScene.ContainsKey(scene))
                {
                    dirty |= AddInMemory(new VisitedBenchRecord
                    {
                        sceneName = scene,
                        respawnMarkerName = string.Empty,
                        respawnType = 1,
                        facingRight = true,
                        mapZone = (int)MapZone.NONE
                    });
                }
            }
        }

        if (dirty)
        {
            Save();
        }
    }

    public bool HasVisitedScene(string sceneName)
    {
        EnsureLoadedForCurrentProfile();
        if (_byScene.ContainsKey(sceneName))
        {
            return true;
        }

        var pd = PlayerData.instance;
        if (pd == null)
        {
            return false;
        }

        if (pd.scenesEncounteredBench != null && pd.scenesEncounteredBench.Contains(sceneName))
        {
            return true;
        }

        return string.Equals(pd.respawnScene, sceneName, StringComparison.OrdinalIgnoreCase);
    }

    public VisitedBenchRecord? GetBestRecord(string sceneName, int pinIndexInScene = 0)
    {
        EnsureLoadedForCurrentProfile();
        if (!_byScene.TryGetValue(sceneName, out var list) || list.Count == 0)
        {
            return null;
        }

        if (pinIndexInScene >= 0 && pinIndexInScene < list.Count && !string.IsNullOrEmpty(list[pinIndexInScene].respawnMarkerName))
        {
            return list[pinIndexInScene];
        }

        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (!string.IsNullOrEmpty(list[i].respawnMarkerName))
            {
                return list[i];
            }
        }

        return list[0];
    }

    public void ResetLoadedProfile()
    {
        _loadedProfileId = -1;
        _byScene.Clear();
    }

    private bool AddInMemory(VisitedBenchRecord incoming)
    {
        if (!_byScene.TryGetValue(incoming.sceneName, out var list))
        {
            list = new List<VisitedBenchRecord>();
            _byScene[incoming.sceneName] = list;
        }

        for (int i = 0; i < list.Count; i++)
        {
            var existing = list[i];
            if (string.Equals(existing.respawnMarkerName, incoming.respawnMarkerName, StringComparison.OrdinalIgnoreCase))
            {
                bool changed = existing.respawnType != incoming.respawnType ||
                               existing.facingRight != incoming.facingRight ||
                               (incoming.mapZone != 0 && existing.mapZone != incoming.mapZone);
                existing.respawnType = incoming.respawnType;
                existing.facingRight = incoming.facingRight;
                if (incoming.mapZone != 0)
                {
                    existing.mapZone = incoming.mapZone;
                }

                return changed;
            }

            if (string.IsNullOrEmpty(existing.respawnMarkerName) && !string.IsNullOrEmpty(incoming.respawnMarkerName))
            {
                list[i] = incoming;
                return true;
            }
        }

        list.Add(incoming);
        return true;
    }

    private void Save()
    {
        int profileId = _loadedProfileId > 0 ? _loadedProfileId : GetActiveProfileId();
        if (profileId <= 0)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(StoreDir);
            var flat = new List<VisitedBenchRecord>();
            foreach (var list in _byScene.Values)
            {
                flat.AddRange(list);
            }

            var file = new VisitedBenchSaveFile
            {
                profileId = profileId,
                benches = flat.ToArray()
            };

            File.WriteAllText(GetSlotPath(profileId), JsonUtility.ToJson(file, prettyPrint: true));
        }
        catch (Exception ex)
        {
            NativeMapTravelPlugin.Log.LogWarning($"Failed saving visited bench cache for slot {profileId}: {ex.Message}");
        }
    }

    private static int GetActiveProfileId()
    {
        var gm = GameManager.instance;
        return gm != null ? gm.profileID : 0;
    }

    private static string GetSlotPath(int profileId) => Path.Combine(StoreDir, $"slot_{profileId}.json");
}
