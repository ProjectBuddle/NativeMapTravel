using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using Newtonsoft.Json;

namespace NativeMapTravel.Discovery;

public sealed class TargetOverrideEntry
{
    public string sceneName = string.Empty;
    public string targetSceneName = string.Empty;
    public string kind = string.Empty;
    public string pinNameContains = string.Empty;
    public string displayName = string.Empty;
    public string respawnMarkerName = string.Empty;
    public int respawnType = -1;
    public string entryGateName = string.Empty;
    public string unlockPlayerDataBool = string.Empty;
    public bool exclude = false;
}

public sealed class TargetOverrideFile
{
    public List<TargetOverrideEntry> overrides = new();
}

internal sealed class TargetOverrideTable
{
    private const string EmbeddedResourceName = "NativeMapTravel.data.target_overrides.json";

    private readonly List<TargetOverrideEntry> _entries = new();

    public void Load()
    {
        _entries.Clear();
        LoadFromEmbeddedResource();
        LoadFromExternalFile();
    }

    public TargetOverrideEntry? FindMatch(string sceneName, WarpTargetKind kind, string pinObjectName)
    {
        TargetOverrideEntry? fallback = null;
        string kindName = kind.ToString();

        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            var entry = _entries[i];
            if (!string.Equals(entry.sceneName, sceneName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(entry.kind) &&
                !string.Equals(entry.kind, kindName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(entry.pinNameContains))
            {
                if (pinObjectName.IndexOf(entry.pinNameContains, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return entry;
                }

                continue;
            }

            fallback ??= entry;
        }

        return fallback;
    }

    public bool TryGetKindOverride(string sceneName, string pinObjectName, out WarpTargetKind kind)
    {
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            var entry = _entries[i];
            if (!string.Equals(entry.sceneName, sceneName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.IsNullOrEmpty(entry.kind))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(entry.pinNameContains) &&
                pinObjectName.IndexOf(entry.pinNameContains, StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }

            if (Enum.TryParse(entry.kind, ignoreCase: true, out kind))
            {
                return true;
            }
        }

        kind = WarpTargetKind.Bench;
        return false;
    }

    private void LoadFromEmbeddedResource()
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            using var stream = asm.GetManifestResourceStream(EmbeddedResourceName);
            if (stream == null)
            {
                return;
            }

            using var reader = new StreamReader(stream);
            AppendJson(reader.ReadToEnd(), "embedded overrides");
        }
        catch (Exception ex)
        {
            NativeMapTravelPlugin.Log.LogWarning($"Failed reading embedded target overrides: {ex.Message}");
        }
    }

    private void LoadFromExternalFile()
    {
        string userFile = Path.Combine(Paths.ConfigPath, "NativeMapTravel.overrides.json");
        if (!File.Exists(userFile))
        {
            return;
        }

        try
        {
            AppendJson(File.ReadAllText(userFile), userFile);
        }
        catch (Exception ex)
        {
            NativeMapTravelPlugin.Log.LogWarning($"Failed reading user overrides at {userFile}: {ex.Message}");
        }
    }

    private void AppendJson(string json, string sourceLabel)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return;
        }

        var parsed = JsonConvert.DeserializeObject<TargetOverrideFile>(json);
        if (parsed?.overrides == null)
        {
            return;
        }

        foreach (var entry in parsed.overrides)
        {
            if (entry != null && !string.IsNullOrEmpty(entry.sceneName))
            {
                _entries.Add(entry);
            }
        }

        if (NativeMapTravelPlugin.ConfigValues?.VerboseLogging.Value == true)
        {
            NativeMapTravelPlugin.Log.LogInfo($"Loaded {parsed.overrides.Count} target override(s) from {sourceLabel}.");
        }
    }
}
