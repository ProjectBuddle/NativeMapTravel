using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using NativeMapTravel.Config;
using NativeMapTravel.Discovery;
using NativeMapTravel.Guards;
using NativeMapTravel.Input;
using NativeMapTravel.Map;
using NativeMapTravel.UI;
using NativeMapTravel.Warp;

namespace NativeMapTravel;

[BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
public sealed class NativeMapTravelPlugin : BaseUnityPlugin
{
    internal static NativeMapTravelPlugin? Instance { get; private set; }
    internal static ManualLogSource Log { get; private set; } = null!;
    internal static ModConfig? ConfigValues { get; private set; }
    internal static VisitedBenchStore? VisitedBenches { get; private set; }
    internal static WarpEligibilityGuard? EligibilityGuard { get; private set; }
    internal static WarpExecutor? WarpExecutor { get; private set; }
    internal static MapWarpController? MapController { get; private set; }

    private Harmony? _harmony;
    private MapWarpOverlay? _overlay;

    private void Awake()
    {
        Instance = this;
        Log = Logger;

        ConfigValues = new ModConfig(Config);

        var overrides = new TargetOverrideTable();
        overrides.Load();

        VisitedBenches = new VisitedBenchStore();
        var discovery = new PinDiscoveryService(ConfigValues, overrides, VisitedBenches);
        ConfigValues.AllowBellways.SettingChanged += (_, _) => discovery.InvalidateCache();
        ConfigValues.AllowVentrica.SettingChanged += (_, _) => discovery.InvalidateCache();
        EligibilityGuard = new WarpEligibilityGuard(ConfigValues);
        var inputTracker = new WarpInputTracker(ConfigValues);
        _overlay = new MapWarpOverlay();
        WarpExecutor = new WarpExecutor();
        MapController = new MapWarpController(
            ConfigValues,
            discovery,
            EligibilityGuard,
            inputTracker,
            _overlay,
            WarpExecutor);

        _harmony = new Harmony(MyPluginInfo.PLUGIN_GUID);
        _harmony.PatchAll();

        Log.LogInfo($"{MyPluginInfo.PLUGIN_NAME} {MyPluginInfo.PLUGIN_VERSION} initialized.");
    }

    private void OnDestroy()
    {
        MapController?.ResetAndHideOverlay();
        _overlay?.Dispose();
        _harmony?.UnpatchSelf();

        if (Instance == this)
        {
            Instance = null;
        }
    }
}
