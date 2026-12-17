using GlobalEnums;
using UnityEngine;

namespace NativeMapTravel.Discovery;

public enum WarpTargetKind
{
    Bench,
    Bellway,
    Ventrica
}

internal sealed class WarpTarget
{
    public string Id { get; set; } = string.Empty;
    public WarpTargetKind Kind { get; set; }
    public string SceneName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string AreaName { get; set; } = string.Empty;
    public MapZone MapZone { get; set; }
    public string RespawnMarkerName { get; set; } = string.Empty;
    public int RespawnType { get; set; } = 1;
    public bool FacingRight { get; set; } = true;
    public string EntryGateName { get; set; } = string.Empty;
    public MapPin? Pin { get; set; }
    public Transform? PinTransform { get; set; }

    public Vector3 WorldPosition => PinTransform != null ? PinTransform.position : Vector3.zero;
}
