using System.Numerics;

namespace Formshift.Services;

internal sealed class CustomAnimation
{
    public string Name { get; set; } = "New animation";
    public string FormKey { get; set; } = "";
    public float Duration { get; set; } = 2f;
    public bool Loop { get; set; }
    public bool HoldLastFrame { get; set; } = true;
    public bool CancelOnMove { get; set; }
    public List<string> Bones { get; set; } = [];
    public List<CustomKeyframe> Keyframes { get; set; } = [];
}

internal sealed class CustomKeyframe
{
    public float Time { get; set; }
    public Dictionary<string, SavedBonePose> Pose { get; set; } = [];
}

internal sealed class SavedBonePose
{
    public float Px { get; set; }
    public float Py { get; set; }
    public float Pz { get; set; }
    public float Rx { get; set; }
    public float Ry { get; set; }
    public float Rz { get; set; }
    public float Rw { get; set; } = 1f;
    public float Sx { get; set; } = 1f;
    public float Sy { get; set; } = 1f;
    public float Sz { get; set; } = 1f;

    public static SavedBonePose From(Native.BonePose pose) => new()
    {
        Px = pose.Position.X,
        Py = pose.Position.Y,
        Pz = pose.Position.Z,
        Rx = pose.Rotation.X,
        Ry = pose.Rotation.Y,
        Rz = pose.Rotation.Z,
        Rw = pose.Rotation.W,
        Sx = pose.Scale.X,
        Sy = pose.Scale.Y,
        Sz = pose.Scale.Z,
    };

    public Native.BonePose ToPose() => new(
        new Vector3(Px, Py, Pz),
        Quaternion.Normalize(new Quaternion(Rx, Ry, Rz, Rw)),
        new Vector3(Sx, Sy, Sz));
}
