using System;
using System.Collections.Generic;
using System.Reflection;
using GlobalEnums;
using HarmonyLib;
using NativeMapTravel.Config;
using UnityEngine;

namespace NativeMapTravel.Guards;

internal readonly struct EligibilityResult
{
    public bool Allowed { get; }
    public string Reason { get; }

    public static EligibilityResult Ok => new(true, string.Empty);

    private EligibilityResult(bool allowed, string reason)
    {
        Allowed = allowed;
        Reason = reason;
    }

    public static EligibilityResult Blocked(string reason) => new(false, reason);
}

internal sealed class WarpEligibilityGuard
{
    private static readonly FieldInfo? BattleStartedField = AccessTools.Field(typeof(BattleScene), "started");
    private static readonly FieldInfo? BattleCompletedField = AccessTools.Field(typeof(BattleScene), "completed");
    private static readonly FieldInfo? ActiveNoTeleportRegionsField = AccessTools.Field(typeof(NoTeleportRegion), "_activeRegions");
    private static readonly FieldInfo? NoTeleportAllowStateField = AccessTools.Field(typeof(NoTeleportRegion), "allowState");
    private static readonly FieldInfo? NoTeleportColliderField = AccessTools.Field(typeof(NoTeleportRegion), "collider");
    private static readonly FieldInfo? HealthManagerBattleSceneField = AccessTools.Field(typeof(HealthManager), "battleScene");
    private static readonly PropertyInfo? BossSequenceActiveProp = AccessTools.Property(typeof(BossSequenceController), "IsInSequence");

    private readonly ModConfig _config;
    private bool _wasControlLockedBeforeInventory;

    public WarpEligibilityGuard(ModConfig config)
    {
        _config = config;
    }

    public void CapturePreInventoryHeroState()
    {
        var hc = HeroController.instance;
        var pd = PlayerData.instance;
        if (hc == null || pd == null)
        {
            _wasControlLockedBeforeInventory = false;
            return;
        }

        // Seated on a bench naturally relinquishes control; do not treat that as a cutscene lock.
        if (pd.atBench)
        {
            _wasControlLockedBeforeInventory = false;
            return;
        }

        _wasControlLockedBeforeInventory =
            hc.controlReqlinquished ||
            !hc.acceptingInput ||
            hc.IsBlocked(HeroLockStates.ControlLocked);
    }

    public void ClearPreInventoryHeroState()
    {
        _wasControlLockedBeforeInventory = false;
    }

    public EligibilityResult Evaluate(GameMap? gameMap)
    {
        var gm = GameManager.instance;
        var hc = HeroController.instance;
        var pd = PlayerData.instance;

        if (gm == null || hc == null || pd == null)
        {
            return EligibilityResult.Blocked("Game not ready");
        }

        if (Warp.WarpExecutor.IsWarping ||
            gm.IsInSceneTransition ||
            GameManager.IsWaitingForSceneReady ||
            gm.RespawningHero ||
            !gm.IsGameplayScene())
        {
            return EligibilityResult.Blocked("Scene transition in progress");
        }

        if (hc.cState.dead || hc.cState.hazardDeath || hc.cState.hazardRespawning || hc.cState.transitioning)
        {
            return EligibilityResult.Blocked("Cannot warp right now");
        }

        if (gm.GameState == GameState.CUTSCENE || gm.GameState == GameState.EXITING_LEVEL || gm.GameState == GameState.LOADING)
        {
            return EligibilityResult.Blocked("Cannot warp during a cutscene");
        }

        var mode = _config.RestrictionMode.Value;
        if (mode == WarpRestrictionMode.Unrestricted)
        {
            return EligibilityResult.Ok;
        }

        if (mode == WarpRestrictionMode.BenchOnly && !pd.atBench)
        {
            return EligibilityResult.Blocked("Must be seated at a bench");
        }

        if (IsBossOrArenaActive(pd))
        {
            return EligibilityResult.Blocked("Cannot warp during combat");
        }

        if (IsInScriptedOrCaptureLock(gm, hc, pd, gameMap, out string lockReason))
        {
            return EligibilityResult.Blocked(lockReason);
        }

        return EligibilityResult.Ok;
    }

    private static bool IsBossOrArenaActive(PlayerData pd)
    {
        if (pd.bossRushMode)
        {
            return true;
        }

        if (BossSequenceActiveProp != null)
        {
            try
            {
                if (BossSequenceActiveProp.GetValue(null) is bool inSequence && inSequence)
                {
                    return true;
                }
            }
            catch
            {
                // Ignore if unavailable on a specific game build.
            }
        }

        var battles = UnityEngine.Object.FindObjectsByType<BattleScene>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        for (int i = 0; i < battles.Length; i++)
        {
            var battle = battles[i];
            if (battle == null || !battle.isActiveAndEnabled)
            {
                continue;
            }

            bool started = BattleStartedField?.GetValue(battle) is bool s && s;
            bool completed = BattleCompletedField?.GetValue(battle) is bool c && c;
            if (started && !completed)
            {
                return true;
            }
        }

        foreach (var hm in HealthManager.EnumerateActiveEnemies())
        {
            if (hm == null || hm.isDead || !hm.isActiveAndEnabled)
            {
                continue;
            }

            if (HealthManagerBattleSceneField?.GetValue(hm) is GameObject linkedBattle && linkedBattle != null)
            {
                var bs = linkedBattle.GetComponent<BattleScene>();
                if (bs != null && BattleStartedField?.GetValue(bs) is bool s && s &&
                    !(BattleCompletedField?.GetValue(bs) is bool c && c))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool IsInScriptedOrCaptureLock(
        GameManager gm,
        HeroController hc,
        PlayerData pd,
        GameMap? gameMap,
        out string reason)
    {
        if (CollectableItemManager.IsInHiddenMode())
        {
            reason = "Cannot warp while captured";
            return true;
        }

        if (ToolItemManager.ActiveState != ToolsActiveStates.Active)
        {
            reason = "Cannot warp here";
            return true;
        }

        if (pd.IsAct3IntroQueued || (pd.blackThreadWorld && !pd.act3_wokeUp))
        {
            reason = "Cannot warp during this sequence";
            return true;
        }

        if (gameMap != null && (gameMap.IsLostInAbyssPreMap() || gameMap.IsLostInAbyssPostMap()))
        {
            reason = "Cannot warp from the Abyss";
            return true;
        }

        var sm = gm.sm;
        if (sm != null)
        {
            if (GameManager.IsMemoryScene(sm.mapZone))
            {
                reason = "Cannot warp from a memory";
                return true;
            }

            if (sm.TeleportAllowState == NoTeleportRegion.TeleportAllowState.Blocked)
            {
                reason = "Cannot warp here";
                return true;
            }
        }

        Vector2 heroPos = ((Component)hc).transform.position;
        if (IsInsideBlockedNoTeleportRegion(heroPos))
        {
            reason = "Cannot warp here";
            return true;
        }

        if (pd.disablePause && !pd.isInventoryOpen)
        {
            reason = "Cannot warp during this sequence";
            return true;
        }

        if (_wasControlLockedBeforeInventory && !pd.atBench)
        {
            reason = "Cannot warp right now";
            return true;
        }

        reason = string.Empty;
        return false;
    }

    private static bool IsInsideBlockedNoTeleportRegion(Vector2 heroPos)
    {
        if (ActiveNoTeleportRegionsField?.GetValue(null) is not List<NoTeleportRegion> regions || regions.Count == 0)
        {
            return false;
        }

        for (int i = 0; i < regions.Count; i++)
        {
            var region = regions[i];
            if (region == null || !region.isActiveAndEnabled)
            {
                continue;
            }

            if (NoTeleportAllowStateField?.GetValue(region) is NoTeleportRegion.TeleportAllowState state &&
                state == NoTeleportRegion.TeleportAllowState.Blocked &&
                NoTeleportColliderField?.GetValue(region) is Collider2D col &&
                col != null &&
                col.OverlapPoint(heroPos))
            {
                return true;
            }
        }

        return false;
    }
}
