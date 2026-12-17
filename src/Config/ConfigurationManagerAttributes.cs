using System;

namespace NativeMapTravel.Config;

// Standard attribute bag read by BepInExConfigurationManager via reflection.
#pragma warning disable 0169, 0414, 0649
internal sealed class ConfigurationManagerAttributes
{
    public bool? ShowRangeAsPercent;
    public Action<BepInEx.Configuration.ConfigEntryBase>? CustomDrawer;
    public bool? Browsable;
    public string? Category;
    public object? DefaultValue;
    public bool? HideDefaultButton;
    public bool? HideSettingName;
    public string? Description;
    public string? DispName;
    public int? Order;
    public bool? ReadOnly;
    public bool? IsAdvanced;
}
#pragma warning restore 0169, 0414, 0649
