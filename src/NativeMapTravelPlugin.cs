using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace NativeMapTravel;

[BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
public sealed class NativeMapTravelPlugin : BaseUnityPlugin
{
    internal static NativeMapTravelPlugin? Instance { get; private set; }
    internal static ManualLogSource Log { get; private set; } = null!;

    private Harmony? _harmony;

    private void Awake()
    {
        Instance = this;
        Log = Logger;

        _harmony = new Harmony(MyPluginInfo.PLUGIN_GUID);
        _harmony.PatchAll();

        Log.LogInfo($"{MyPluginInfo.PLUGIN_NAME} {MyPluginInfo.PLUGIN_VERSION} loaded.");
    }

    private void OnDestroy()
    {
        _harmony?.UnpatchSelf();
        if (Instance == this)
        {
            Instance = null;
        }
    }
}
