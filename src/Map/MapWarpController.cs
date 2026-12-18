using System.Reflection;
using HarmonyLib;
using NativeMapTravel.Config;
using NativeMapTravel.Discovery;
using NativeMapTravel.Guards;
using NativeMapTravel.Input;
using NativeMapTravel.UI;
using NativeMapTravel.Warp;
using UnityEngine;

namespace NativeMapTravel.Map;

internal sealed class MapWarpController
{
    private static readonly FieldInfo? GameMapIsZoomedField = AccessTools.Field(typeof(GameMap), "isZoomed");
    private static readonly FieldInfo? GameMapCanPanField = AccessTools.Field(typeof(GameMap), "canPan");
    private static readonly FieldInfo? GameMapIsMarkerZoomField = AccessTools.Field(typeof(GameMap), "isMarkerZoom");
    private static readonly FieldInfo? GameMapManagerField = AccessTools.Field(typeof(GameMap), "mapManager");
    private static readonly FieldInfo? GameMapInputHandlerField = AccessTools.Field(typeof(GameMap), "inputHandler");
    private static readonly FieldInfo? MapManagerCameraField = AccessTools.Field(typeof(InventoryMapManager), "mapCamera");
    private static readonly FieldInfo? MapManagerMarkerMenuField = AccessTools.Field(typeof(InventoryMapManager), "mapMarkerMenu");
    private static readonly FieldInfo? MarkerMenuInPlacementField = AccessTools.Field(typeof(MapMarkerMenu), "inPlacementMode");

    private readonly ModConfig _config;
    private readonly PinDiscoveryService _discovery;
    private readonly WarpEligibilityGuard _guard;
    private readonly WarpInputTracker _input;
    private readonly MapWarpOverlay _overlay;
    private readonly WarpExecutor _executor;

    private bool _wasZoomedActive;
    private WarpTarget? _hoveredTarget;
    private EligibilityResult _lastEligibility = EligibilityResult.Ok;
    private float _lastEligibilityTime = -10f;
    private float _holdTimer;
    private InputHandler? _lastInputHandler;

    public MapWarpController(
        ModConfig config,
        PinDiscoveryService discovery,
        WarpEligibilityGuard guard,
        WarpInputTracker input,
        MapWarpOverlay overlay,
        WarpExecutor executor)
    {
        _config = config;
        _discovery = discovery;
        _guard = guard;
        _input = input;
        _overlay = overlay;
        _executor = executor;
    }

    public void OnZoomIn()
    {
        _discovery.InvalidateCache();
        _input.OnMapEntered();
        _holdTimer = 0f;
        _hoveredTarget = null;
        _lastEligibilityTime = -10f;
    }

    public void OnGameMapUpdate(GameMap gameMap)
    {
        if (gameMap == null || WarpExecutor.IsWarping)
        {
            ResetAndHideOverlay();
            return;
        }

        var pd = PlayerData.instance;
        bool inventoryOpen = pd != null && pd.isInventoryOpen;
        bool isZoomed = GetBoolField(GameMapIsZoomedField, gameMap);
        bool canPan = GetBoolField(GameMapCanPanField, gameMap);
        bool isMarkerZoom = GetBoolField(GameMapIsMarkerZoomField, gameMap);
        var mapManager = GameMapManagerField?.GetValue(gameMap) as InventoryMapManager;
        bool inMarkerPlacement = IsMarkerPlacementActive(mapManager);

        bool activeOnMap = inventoryOpen && isZoomed && !isMarkerZoom && !inMarkerPlacement && gameMap.gameObject.activeInHierarchy;
        if (!activeOnMap)
        {
            if (_wasZoomedActive)
            {
                ResetAndHideOverlay();
            }

            return;
        }

        if (!_wasZoomedActive)
        {
            _wasZoomedActive = true;
            _input.OnMapEntered();
            _discovery.InvalidateCache();
            _overlay.BindNativeAssets(mapManager);
        }

        var inputHandler = GameMapInputHandlerField?.GetValue(gameMap) as InputHandler
                           ?? (GameManager.instance != null ? GameManager.instance.inputHandler : null);
        _lastInputHandler = inputHandler;

        float dt = Time.unscaledDeltaTime;
        _input.UpdateInputMode(inputHandler, dt);

        var mapCam = ResolveMapCamera(mapManager);
        if (mapCam == null)
        {
            _overlay.Hide();
            return;
        }

        Rect hudRect = GetHudViewportRect();
        float mapPlaneDepth = Mathf.Abs(gameMap.transform.position.z - mapCam.transform.position.z);
        Vector2 reticleScreenPos = ViewportToScreenPoint(new Vector2(0.5f, 0.5f), hudRect);

        Vector3 cursorWorldPos = _input.IsUsingMouseCursor
            ? ScreenToMapWorldPoint(UnityEngine.Input.mousePosition, mapCam, hudRect, mapPlaneDepth)
            : mapCam.ViewportToWorldPoint(new Vector3(0.5f, 0.5f, mapPlaneDepth));

        var targets = _discovery.GetActiveTargets(gameMap);
        WarpTarget? nearest = FindNearestTarget(targets, cursorWorldPos, _config.SnapRadius.Value);

        string? nearestId = nearest?.Id;
        string? previousId = _hoveredTarget?.Id;
        if (!string.Equals(nearestId, previousId, System.StringComparison.Ordinal))
        {
            _hoveredTarget = nearest;
            _holdTimer = 0f;
            _lastEligibilityTime = -10f;
        }
        else
        {
            _hoveredTarget = nearest;
        }

        if (_hoveredTarget != null && canPan && !_input.IsUsingMouseCursor)
        {
            ApplyMagneticSnap(gameMap, mapCam, mapPlaneDepth, _hoveredTarget, inputHandler, dt);
        }

        if (_hoveredTarget != null)
        {
            float now = Time.unscaledTime;
            if (now - _lastEligibilityTime >= 0.12f)
            {
                _lastEligibilityTime = now;
                _lastEligibility = _guard.Evaluate(gameMap);
            }

            if (_lastEligibility.Allowed && _input.IsWarpButtonHeld(inputHandler))
            {
                _holdTimer += dt;
                float required = Mathf.Max(0.15f, _config.HoldDuration.Value);
                if (_holdTimer >= required)
                {
                    var chosen = _hoveredTarget;
                    ResetAndHideOverlay();
                    _executor.TryStartWarp(chosen);
                    return;
                }
            }
            else
            {
                _holdTimer = Mathf.MoveTowards(_holdTimer, 0f, dt * 4f);
            }
        }
        else
        {
            _holdTimer = 0f;
        }

        Vector2 pinScreenPos = _hoveredTarget != null
            ? MapWorldToScreenPoint(_hoveredTarget.WorldPosition, mapCam, hudRect)
            : reticleScreenPos;

        float progress = _hoveredTarget != null && _config.HoldDuration.Value > 0.01f
            ? Mathf.Clamp01(_holdTimer / _config.HoldDuration.Value)
            : 0f;

        var glyph = _input.ResolvePromptGlyph(inputHandler);
        _overlay.UpdateView(
            hoveredTarget: _hoveredTarget,
            pinScreenPos: pinScreenPos,
            eligibility: _lastEligibility,
            glyph: glyph,
            holdProgress: progress,
            unscaledDeltaTime: dt);
    }

    public bool ShouldSuppressVanillaSubmit()
    {
        if (!_wasZoomedActive || _hoveredTarget == null || WarpExecutor.IsWarping)
        {
            return false;
        }

        return _input.DoesBindingConflictWithSubmit(_lastInputHandler);
    }

    public void ResetAndHideOverlay()
    {
        _wasZoomedActive = false;
        _hoveredTarget = null;
        _holdTimer = 0f;
        _lastEligibilityTime = -10f;
        _input.OnMapExited();
        _overlay.Hide();
    }

    private void ApplyMagneticSnap(
        GameMap gameMap,
        Camera mapCam,
        float mapPlaneDepth,
        WarpTarget target,
        InputHandler? inputHandler,
        float dt)
    {
        float strength = _config.SnapStrength.Value;
        if (strength <= 0.01f || target.PinTransform == null)
        {
            return;
        }

        Vector2 stick = inputHandler != null ? inputHandler.GetSticksInput(out _) : Vector2.zero;
        if (stick.magnitude > 0.25f)
        {
            return;
        }

        Vector3 centerWorld = mapCam.ViewportToWorldPoint(new Vector3(0.5f, 0.5f, mapPlaneDepth));
        Vector2 deltaWorld = (Vector2)centerWorld - (Vector2)target.WorldPosition;
        if (deltaWorld.sqrMagnitude < 0.0001f)
        {
            return;
        }

        Transform mapTransform = gameMap.transform;
        Transform? parent = mapTransform.parent;
        Vector2 deltaLocal = parent != null
            ? (Vector2)parent.InverseTransformVector(new Vector3(deltaWorld.x, deltaWorld.y, 0f))
            : deltaWorld;

        float t = 1f - Mathf.Exp(-strength * dt);
        Vector2 currentLocal = mapTransform.localPosition;
        Vector2 nextLocal = currentLocal + deltaLocal * t;

        mapTransform.SetLocalPosition2D(nextLocal);
        gameMap.KeepWithinBounds(mapTransform.localScale);
    }

    private static WarpTarget? FindNearestTarget(
        System.Collections.Generic.IReadOnlyList<WarpTarget> targets,
        Vector3 cursorWorldPos,
        float snapRadius)
    {
        float bestSqr = snapRadius * snapRadius;
        WarpTarget? best = null;

        for (int i = 0; i < targets.Count; i++)
        {
            var candidate = targets[i];
            if (candidate.PinTransform == null || !candidate.PinTransform.gameObject.activeInHierarchy)
            {
                continue;
            }

            Vector2 diff = (Vector2)candidate.WorldPosition - (Vector2)cursorWorldPos;
            float sqr = diff.sqrMagnitude;
            if (sqr <= bestSqr)
            {
                bestSqr = sqr;
                best = candidate;
            }
        }

        return best;
    }

    private static Camera? ResolveMapCamera(InventoryMapManager? mapManager)
    {
        if (mapManager != null && MapManagerCameraField?.GetValue(mapManager) is Camera cam && cam != null)
        {
            return cam;
        }

        if (GameCameras.instance != null && GameCameras.instance.hudCamera != null)
        {
            return GameCameras.instance.hudCamera;
        }

        return Camera.main;
    }

    private static bool IsMarkerPlacementActive(InventoryMapManager? mapManager)
    {
        if (mapManager == null)
        {
            return false;
        }

        var markerMenu = MapManagerMarkerMenuField?.GetValue(mapManager) as MapMarkerMenu;
        if (markerMenu == null)
        {
            return false;
        }

        return MarkerMenuInPlacementField?.GetValue(markerMenu) is bool active && active;
    }

    private static Rect GetHudViewportRect()
    {
        var hudCam = GameCameras.instance != null ? GameCameras.instance.hudCamera : null;
        if (hudCam != null && hudCam.rect.width > 0.01f && hudCam.rect.height > 0.01f)
        {
            return hudCam.rect;
        }

        return new Rect(0f, 0f, 1f, 1f);
    }

    private static Vector2 MapWorldToScreenPoint(Vector3 worldPos, Camera mapCam, Rect hudRect)
    {
        Vector3 vp = mapCam.WorldToViewportPoint(worldPos);
        return ViewportToScreenPoint(new Vector2(vp.x, vp.y), hudRect);
    }

    private static Vector2 ViewportToScreenPoint(Vector2 vp, Rect hudRect)
    {
        float sx = (hudRect.x + vp.x * hudRect.width) * Screen.width;
        float sy = (hudRect.y + vp.y * hudRect.height) * Screen.height;
        return new Vector2(sx, sy);
    }

    private static Vector3 ScreenToMapWorldPoint(Vector3 screenPos, Camera mapCam, Rect hudRect, float depth)
    {
        float nx = Screen.width > 0 ? screenPos.x / Screen.width : 0.5f;
        float ny = Screen.height > 0 ? screenPos.y / Screen.height : 0.5f;
        float vx = hudRect.width > 0.001f ? (nx - hudRect.x) / hudRect.width : 0.5f;
        float vy = hudRect.height > 0.001f ? (ny - hudRect.y) / hudRect.height : 0.5f;
        return mapCam.ViewportToWorldPoint(new Vector3(vx, vy, depth));
    }

    private static bool GetBoolField(FieldInfo? field, object instance)
    {
        return field?.GetValue(instance) is bool value && value;
    }
}
