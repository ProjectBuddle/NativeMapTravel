using System.Collections;
using System.Reflection;
using GlobalEnums;
using GlobalSettings;
using HarmonyLib;
using NativeMapTravel.Discovery;
using UnityEngine;

namespace NativeMapTravel.Warp;

internal sealed class WarpExecutor
{
    private static readonly MethodInfo? SetRespawningHeroSetter = AccessTools.PropertySetter(typeof(GameManager), nameof(GameManager.RespawningHero));

    public static bool IsWarping { get; private set; }
    public static WarpTarget? ActiveBenchWarpTarget { get; private set; }

    public bool TryStartWarp(WarpTarget target)
    {
        if (IsWarping || target == null || string.IsNullOrEmpty(target.SceneName))
        {
            return false;
        }

        var host = NativeMapTravelPlugin.Instance;
        if (host == null)
        {
            return false;
        }

        host.StartCoroutine(ExecuteWarpRoutine(target));
        return true;
    }

    public void OnSceneReadyAfterWarp()
    {
        if (!IsWarping)
        {
            return;
        }

        var host = NativeMapTravelPlugin.Instance;
        if (host != null)
        {
            host.StartCoroutine(PostWarpRecoveryWatchdog());
        }
    }

    private IEnumerator ExecuteWarpRoutine(WarpTarget target)
    {
        IsWarping = true;
        ActiveBenchWarpTarget = target.Kind == WarpTargetKind.Bench ? target : null;

        var gm = GameManager.instance;
        var hc = HeroController.instance;
        var pd = PlayerData.instance;

        if (gm == null || hc == null || pd == null)
        {
            ResetWarpFlags();
            yield break;
        }

        if (!SceneValidator.HasAddressableScene(target.SceneName))
        {
            NativeMapTravelPlugin.Log.LogError(
                $"Aborting warp to '{target.DisplayName}': Addressables has no scene key 'Scenes/{target.SceneName}'.");
            ResetWarpFlags();
            yield break;
        }

        NativeMapTravelPlugin.Log.LogInfo(
            $"Warping to {target.Kind} '{target.DisplayName}' (scene={target.SceneName}, marker={target.RespawnMarkerName}, gate={target.EntryGateName}).");

        PlayWarpConfirmSound(((Component)hc).transform.position);
        TearDownMapAndInventory(gm, pd);

        // Wait two unscaled frames so inventory FSM teardown completes and timeScale unpauses
        // before BeginSceneTransitionRoutine ticks its fade timer with Time.deltaTime.
        yield return null;
        yield return null;

        if (pd.isInventoryOpen || gm.isPaused || Time.timeScale <= 0.01f)
        {
            gm.SetIsInventoryOpen(false);
            gm.SetTimeScale(1f);
        }

        CleanupBenchStateBeforeWarp(hc, pd);

        if (target.Kind == WarpTargetKind.Bench)
        {
            ExecuteBenchRespawnTransition(gm, pd, target);
        }
        else
        {
            ExecuteStationGateTransition(gm, target);
        }

        // Wait for the transition to complete, then run safety recovery if needed.
        float safetyTimeout = 12f;
        while (safetyTimeout > 0f && (gm.IsInSceneTransition || GameManager.IsWaitingForSceneReady))
        {
            safetyTimeout -= Time.unscaledDeltaTime;
            yield return null;
        }

        yield return PostWarpRecoveryWatchdog();
        ResetWarpFlags();
    }

    private static void TearDownMapAndInventory(GameManager gm, PlayerData pd)
    {
        NativeMapTravelPlugin.MapController?.ResetAndHideOverlay();

        if (gm.inventoryFSM != null)
        {
            gm.inventoryFSM.SendEvent("INVENTORY CANCEL");
        }

        if (pd.isInventoryOpen)
        {
            gm.SetIsInventoryOpen(false);
        }

        if (gm.gameMap != null)
        {
            gm.gameMap.SetIsZoomed(false);
            gm.gameMap.StopPan();
        }
    }

    private static void CleanupBenchStateBeforeWarp(HeroController hc, PlayerData pd)
    {
        if (!pd.atBench)
        {
            return;
        }

        pd.atBench = false;
        hc.AffectedByGravity(true);

        var helpers = Object.FindObjectsByType<RestBenchHelper>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < helpers.Length; i++)
        {
            if (helpers[i] != null)
            {
                helpers[i].SetOnBench(false);
            }
        }
    }

    private static void ExecuteBenchRespawnTransition(GameManager gm, PlayerData pd, WarpTarget target)
    {
        pd.ResetTempRespawn();
        pd.respawnScene = target.SceneName;
        pd.respawnMarkerName = target.RespawnMarkerName;
        pd.respawnType = target.RespawnType > 0 ? target.RespawnType : 1;
        if (target.MapZone != MapZone.NONE)
        {
            pd.mapZone = target.MapZone;
        }

        SetRespawningHeroSetter?.Invoke(gm, new object[] { true });

        gm.BeginSceneTransition(new GameManager.SceneLoadInfo
        {
            SceneName = target.SceneName,
            EntryGateName = target.RespawnMarkerName,
            PreventCameraFadeOut = false,
            WaitForSceneTransitionCameraFade = true,
            Visualization = GameManager.SceneLoadVisualizations.Default,
            AlwaysUnloadUnusedAssets = true,
            IsFirstLevelForPlayer = false
        });
    }

    private static void ExecuteStationGateTransition(GameManager gm, WarpTarget target)
    {
        SetRespawningHeroSetter?.Invoke(gm, new object[] { false });

        gm.BeginSceneTransition(new GameManager.SceneLoadInfo
        {
            SceneName = target.SceneName,
            EntryGateName = target.EntryGateName,
            PreventCameraFadeOut = false,
            WaitForSceneTransitionCameraFade = true,
            Visualization = GameManager.SceneLoadVisualizations.Default,
            AlwaysUnloadUnusedAssets = true,
            IsFirstLevelForPlayer = false
        });
    }

    private static IEnumerator PostWarpRecoveryWatchdog()
    {
        // Let vanilla Respawn() / Bench Control FSM / EnterScene() finish settling.
        yield return new WaitForSecondsRealtime(1.6f);

        var gm = GameManager.instance;
        var hc = HeroController.instance;
        var pd = PlayerData.instance;
        if (gm == null || hc == null || pd == null)
        {
            yield break;
        }

        if (gm.IsInSceneTransition || GameManager.IsWaitingForSceneReady)
        {
            yield break;
        }

        bool needsRecovery = false;

        if (Time.timeScale <= 0.01f && !gm.isPaused && !pd.isInventoryOpen)
        {
            gm.SetTimeScale(1f);
            needsRecovery = true;
        }

        if (!pd.atBench && (hc.controlReqlinquished || !hc.acceptingInput || gm.GameState != GameState.PLAYING))
        {
            needsRecovery = true;
            pd.disablePause = false;
            gm.inputHandler?.AllowPause();
            gm.inputHandler?.StartAcceptingInput();
            gm.SetState(GameState.PLAYING);
            hc.AffectedByGravity(true);
            hc.RegainControl(allowInput: true);
            hc.StartAnimationControlToIdle();
        }

        if (needsRecovery)
        {
            gm.FadeSceneIn();
            if (GameCameras.instance != null)
            {
                GameCameras.instance.HUDIn();
            }

            if (NativeMapTravelPlugin.ConfigValues?.VerboseLogging.Value == true)
            {
                NativeMapTravelPlugin.Log.LogWarning("Post-warp safety guard restored Hornet control/HUD state.");
            }
        }
    }

    private static void PlayWarpConfirmSound(Vector3 position)
    {
        try
        {
            var restClip = FindLoadedBenchRestClip();
            if (restClip != null && Audio.DefaultUIAudioSourcePrefab != null)
            {
                var evt = new AudioEvent
                {
                    Clip = restClip,
                    PitchMin = 1f,
                    PitchMax = 1f,
                    Volume = 0.85f
                };
                evt.SpawnAndPlayOneShot(Audio.DefaultUIAudioSourcePrefab, position);
                return;
            }

            if (Audio.DefaultUIAudioSourcePrefab != null)
            {
                Audio.StopConfirmSound.SpawnAndPlayOneShot(Audio.DefaultUIAudioSourcePrefab, position);
            }
        }
        catch
        {
            // Non-critical if audio settings aren't warmed yet.
        }
    }

    private static AudioClip? FindLoadedBenchRestClip()
    {
        var clips = Resources.FindObjectsOfTypeAll<AudioClip>();
        for (int i = 0; i < clips.Length; i++)
        {
            var clip = clips[i];
            if (clip == null)
            {
                continue;
            }

            string name = clip.name;
            if (name.IndexOf("bench_rest", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("rest_bench", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return clip;
            }
        }

        return null;
    }

    private static void ResetWarpFlags()
    {
        IsWarping = false;
        ActiveBenchWarpTarget = null;
    }
}
