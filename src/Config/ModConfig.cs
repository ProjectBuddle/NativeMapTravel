using BepInEx.Configuration;
using InControl;
using UnityEngine;

namespace NativeMapTravel.Config;

public enum WarpRestrictionMode
{
    OutsideBossAndScriptedLocks,
    BenchOnly,
    Unrestricted
}

internal sealed class ModConfig
{
    public ConfigEntry<WarpRestrictionMode> RestrictionMode { get; }
    public ConfigEntry<bool> AllowBellways { get; }
    public ConfigEntry<bool> AllowVentrica { get; }

    public ConfigEntry<float> HoldDuration { get; }
    public ConfigEntry<float> SnapRadius { get; }
    public ConfigEntry<float> SnapStrength { get; }

    public ConfigEntry<InputControlType> ControllerButton { get; }
    public ConfigEntry<KeyCode> KeyboardKey { get; }
    public ConfigEntry<bool> EnableMouseSupport { get; }

    public ConfigEntry<bool> VerboseLogging { get; }

    public ModConfig(ConfigFile config)
    {
        RestrictionMode = config.Bind(
            "1. Warp Rules",
            "RestrictionMode",
            WarpRestrictionMode.OutsideBossAndScriptedLocks,
            new ConfigDescription(
                "Controls when map travel is permitted. OutsideBossAndScriptedLocks blocks boss fights, locked arenas, captures, and cutscenes; BenchOnly requires sitting on a bench; Unrestricted allows warping anytime outside active scene loads.",
                null,
                new ConfigurationManagerAttributes { Order = 30, DispName = "Warp Restriction Mode" }));

        AllowBellways = config.Bind(
            "1. Warp Rules",
            "AllowBellways",
            true,
            new ConfigDescription(
                "Allow warping directly to unlocked Bellway stations from their map pins.",
                null,
                new ConfigurationManagerAttributes { Order = 20, DispName = "Allow Bellway Stations" }));

        AllowVentrica = config.Bind(
            "1. Warp Rules",
            "AllowVentrica",
            true,
            new ConfigDescription(
                "Allow warping directly to unlocked Ventrica stops from their map pins.",
                null,
                new ConfigurationManagerAttributes { Order = 10, DispName = "Allow Ventrica Stops" }));

        HoldDuration = config.Bind(
            "2. Map Controls",
            "HoldDuration",
            0.4f,
            new ConfigDescription(
                "Seconds to hold the warp button while hovering a pin before traveling.",
                new AcceptableValueRange<float>(0.15f, 1.5f),
                new ConfigurationManagerAttributes { Order = 40, DispName = "Hold Duration (s)" }));

        SnapRadius = config.Bind(
            "2. Map Controls",
            "SnapRadius",
            1.15f,
            new ConfigDescription(
                "Selection and magnetic snap radius around eligible map pins (in map units).",
                new AcceptableValueRange<float>(0.25f, 3.0f),
                new ConfigurationManagerAttributes { Order = 30, DispName = "Pin Snap Radius" }));

        SnapStrength = config.Bind(
            "2. Map Controls",
            "SnapStrength",
            8.5f,
            new ConfigDescription(
                "How strongly the map center eases toward a nearby pin when stick input settles. Set to 0 to disable magnetic pull.",
                new AcceptableValueRange<float>(0f, 20f),
                new ConfigurationManagerAttributes { Order = 20, DispName = "Magnetic Snap Strength", IsAdvanced = true }));

        ControllerButton = config.Bind(
            "3. Input Bindings",
            "ControllerButton",
            InputControlType.Action1,
            new ConfigDescription(
                "Gamepad button (InControl) used to hold-to-warp on the map. Action1 is Xbox A / PlayStation Cross / Switch B.",
                null,
                new ConfigurationManagerAttributes { Order = 30, DispName = "Controller Button" }));

        KeyboardKey = config.Bind(
            "3. Input Bindings",
            "KeyboardKey",
            KeyCode.Return,
            new ConfigDescription(
                "Keyboard key used to hold-to-warp on the map. When set to Return, Space is also accepted.",
                null,
                new ConfigurationManagerAttributes { Order = 20, DispName = "Keyboard Key" }));

        EnableMouseSupport = config.Bind(
            "3. Input Bindings",
            "EnableMouseSupport",
            true,
            new ConfigDescription(
                "Allow hovering map pins with the mouse cursor and holding left-click to travel.",
                null,
                new ConfigurationManagerAttributes { Order = 10, DispName = "Enable Mouse Hover & Hold" }));

        VerboseLogging = config.Bind(
            "4. Diagnostics",
            "VerboseLogging",
            false,
            new ConfigDescription(
                "Write detailed pin discovery, eligibility, and transition logs to BepInEx/LogOutput.log.",
                null,
                new ConfigurationManagerAttributes { Order = 10, DispName = "Verbose Logging", IsAdvanced = true }));
    }
}
