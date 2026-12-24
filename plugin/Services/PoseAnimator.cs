using System.Numerics;
using Dalamud.Plugin.Services;
using Formshift.Native;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace Formshift.Services;

internal sealed class PoseAnimator
{
    private readonly IObjectTable objects;
    private readonly IPluginLog log;
    private readonly Dictionary<string, BonePose> working = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BonePose> rest = new(StringComparer.Ordinal);
    private float savedSpeed = 1f;
    private bool frozen;
    private Vector3? holdOrigin;
    private float holdGrace;

    public PoseAnimator(IObjectTable objects, IPluginLog log)
    {
        this.objects = objects;
        this.log = log;
    }

    public string Status { get; private set; } = "Start posing to edit the current form's bones.";

    public bool IsPosing { get; private set; }

    public bool IsPlaying { get; private set; }

    public bool IsHolding { get; private set; }

    public float Time { get; private set; }

    public string? SelectedBone { get; set; }

    public CustomAnimation Animation { get; private set; } = new();

    public IReadOnlyDictionary<string, BonePose> WorkingPose => working;

    public List<BoneInfo> CurrentBones { get; private set; } = [];

    public unsafe bool StartPosing()
    {
        var player = objects.LocalPlayer;
        if (player == null)
        {
            Status = "Log into a character before posing.";
            return false;
        }

        if (!SkeletonReader.TryRead(player.Address, out var skeleton) || skeleton == null)
        {
            Status = "The current form's bones could not be read yet. Transform, then try again.";
            return false;
        }

        CurrentBones = skeleton.Bones();
        working.Clear();
        rest.Clear();
        foreach (var pair in skeleton.CaptureLocal())
        {
            working[pair.Key] = pair.Value;
            rest[pair.Key] = pair.Value;
        }

        if (Animation.Keyframes.Count == 0)
            Animation.Bones = CurrentBones.Select(bone => bone.Key).ToList();

        Freeze((Character*)player.Address);
        IsPosing = true;
        IsPlaying = false;
        IsHolding = false;
        holdOrigin = null;
        Time = 0f;
        if (string.IsNullOrEmpty(SelectedBone) || CurrentBones.All(bone => bone.Key != SelectedBone))
            SelectedBone = CurrentBones.Count > 0 ? CurrentBones[0].Key : null;
        Status = $"Posing {CurrentBones.Count} bones.";
        return true;
    }

    public unsafe void StopPosing()
    {
        var wasPosing = IsPosing || frozen;
        IsPosing = false;
        IsPlaying = false;
        IsHolding = false;
        holdOrigin = null;
        var player = objects.LocalPlayer;
        if (player != null)
            Unfreeze((Character*)player.Address);
        if (wasPosing)
            Status = "Posing stopped. The form is using its normal animations again.";
    }

    public void NewAnimation()
    {
        Animation = new CustomAnimation
        {
            Bones = CurrentBones.Select(bone => bone.Key).ToList(),
        };
        Time = 0f;
        IsPlaying = false;
        IsHolding = false;
        Status = "Started a new animation.";
    }

    public void Load(CustomAnimation animation)
    {
        Animation = animation;
        Time = 0f;
        IsPlaying = false;
        IsHolding = false;
        ApplySample(Time);
        Status = $"Loaded {animation.Name}.";
    }

    public bool TryGetSelected(out BonePose pose)
    {
        pose = default;
        return SelectedBone != null && working.TryGetValue(SelectedBone, out pose);
    }

    public void SetSelected(BonePose pose)
    {
        if (SelectedBone == null)
            return;
        working[SelectedBone] = pose;
        IsPlaying = false;
        IsHolding = false;
        ApplyWorkingPose();
    }

    public void ResetSelected()
    {
        if (SelectedBone == null)
            return;

        var player = objects.LocalPlayer;
        if (player == null || !SkeletonReader.TryRead(player.Address, out var skeleton) || skeleton == null)
            return;

        if (rest.TryGetValue(SelectedBone, out var pose) || skeleton.TryGetLocal(SelectedBone, out pose))
        {
            working[SelectedBone] = pose;
            ApplyWorkingPose();
        }
    }

    public void CaptureKeyframe()
    {
        if (!IsPosing)
        {
            Status = "Start posing before adding a keyframe.";
            return;
        }

        var time = Math.Clamp(Time, 0f, Math.Max(0.1f, Animation.Duration));
        Animation.Keyframes.RemoveAll(frame => Math.Abs(frame.Time - time) < 0.001f);
        var frame = new CustomKeyframe { Time = time };
        foreach (var pair in working)
            frame.Pose[pair.Key] = SavedBonePose.From(pair.Value);
        Animation.Keyframes.Add(frame);
        Animation.Keyframes.Sort((left, right) => left.Time.CompareTo(right.Time));
        Animation.Bones = working.Keys.ToList();
        Status = $"Saved a keyframe at {time:0.00}s.";
    }

    public void DeleteKeyframe(float time)
    {
        Animation.Keyframes.RemoveAll(frame => Math.Abs(frame.Time - time) < 0.001f);
        Status = "Removed that keyframe.";
    }

    public void SetTime(float time)
    {
        Time = Math.Clamp(time, 0f, Math.Max(0.1f, Animation.Duration));
        if (Animation.Keyframes.Count > 0)
            ApplySample(Time);
    }

    public void Play(bool loop)
    {
        if (!IsPosing && !StartPosing())
            return;
        if (Animation.Keyframes.Count == 0)
        {
            Status = "Add at least one keyframe before playing.";
            return;
        }

        Animation.Loop = loop;
        IsPlaying = true;
        IsHolding = false;
        holdOrigin = objects.LocalPlayer?.Position;
        holdGrace = 0.45f;
        if (Time >= Animation.Duration)
            Time = 0f;
        Status = loop ? $"Looping {Animation.Name}." : $"Playing {Animation.Name}.";
    }

    public bool PlayNamed(CustomAnimation animation, bool loop)
    {
        Load(animation);
        Play(loop);
        return IsPlaying || IsHolding;
    }

    public void Pause()
    {
        IsPlaying = false;
        Status = "Playback paused.";
    }

    public void Tick(float dt)
    {
        if (!IsPosing)
            return;

        var player = objects.LocalPlayer;
        if (player == null || !SkeletonReader.TryRead(player.Address, out _))
            return;

        if (ShouldCancelForMove(player.Position, dt))
        {
            StopPosing();
            Status = "You moved, so the form is using its normal animations again.";
            return;
        }

        KeepFrozen();

        if (IsPlaying)
        {
            Time += Math.Max(0f, dt);
            if (Time >= Animation.Duration)
            {
                if (Animation.Loop)
                    Time %= Math.Max(0.1f, Animation.Duration);
                else
                {
                    Time = Animation.Duration;
                    IsPlaying = false;
                    if (Animation.HoldLastFrame)
                    {
                        IsHolding = true;
                        Status = Animation.CancelOnMove
                            ? "Holding the last pose. Move to return to normal animations."
                            : "Playback finished.";
                    }
                    else
                    {
                        StopPosing();
                        Status = "Playback finished. The form is using its normal animations again.";
                        return;
                    }
                }
            }

            ApplySample(Time);
        }
        else if (IsHolding)
        {
            Time = Animation.Duration;
            ApplySample(Time);
        }

        ApplyWorkingPose();
    }

    private bool ShouldCancelForMove(Vector3 position, float dt)
    {
        if (!Animation.CancelOnMove || (!IsPlaying && !IsHolding))
            return false;

        holdGrace -= Math.Max(0f, dt);
        holdOrigin ??= position;
        if (holdGrace > 0f)
        {
            holdOrigin = position;
            return false;
        }

        return Vector3.Distance(position, holdOrigin.Value) > 0.12f;
    }

    public void ApplyWorkingPose()
    {
        if (!IsPosing)
            return;

        var player = objects.LocalPlayer;
        if (player == null || !SkeletonReader.TryRead(player.Address, out var skeleton) || skeleton == null)
            return;

        try
        {
            skeleton.ApplyLocalPose(working);
        }
        catch (Exception exception)
        {
            log.Debug(exception, "Could not apply the custom pose.");
        }
    }

    private void ApplySample(float time)
    {
        if (Animation.Keyframes.Count == 0)
            return;

        var frames = Animation.Keyframes;
        if (time <= frames[0].Time)
        {
            LoadFrame(frames[0]);
            return;
        }

        if (time >= frames[^1].Time)
        {
            LoadFrame(frames[^1]);
            return;
        }

        for (var i = 0; i < frames.Count - 1; i++)
        {
            var left = frames[i];
            var right = frames[i + 1];
            if (time < left.Time || time > right.Time)
                continue;

            var span = Math.Max(0.0001f, right.Time - left.Time);
            var t = (time - left.Time) / span;
            foreach (var key in left.Pose.Keys.Union(right.Pose.Keys))
            {
                var a = left.Pose.TryGetValue(key, out var leftPose) ? leftPose.ToPose() : working.GetValueOrDefault(key);
                var b = right.Pose.TryGetValue(key, out var rightPose) ? rightPose.ToPose() : a;
                working[key] = new BonePose(
                    Vector3.Lerp(a.Position, b.Position, t),
                    Quaternion.Slerp(a.Rotation, b.Rotation, t),
                    Vector3.Lerp(a.Scale, b.Scale, t));
            }

            return;
        }
    }

    private void LoadFrame(CustomKeyframe frame)
    {
        foreach (var pair in frame.Pose)
            working[pair.Key] = pair.Value.ToPose();
    }

    private unsafe void KeepFrozen()
    {
        var player = objects.LocalPlayer;
        if (player == null)
            return;
        var character = (Character*)player.Address;
        character->Timeline.OverallSpeed = 0f;
        character->Timeline.BaseOverride = 0;
    }

    private unsafe void Freeze(Character* character)
    {
        if (frozen)
            return;
        savedSpeed = character->Timeline.OverallSpeed;
        if (savedSpeed <= 0.01f)
            savedSpeed = 1f;
        character->Timeline.OverallSpeed = 0f;
        character->Timeline.BaseOverride = 0;
        frozen = true;
    }

    private unsafe void Unfreeze(Character* character)
    {
        if (!frozen)
            return;
        character->Timeline.OverallSpeed = savedSpeed <= 0.01f ? 1f : savedSpeed;
        frozen = false;
    }
}
