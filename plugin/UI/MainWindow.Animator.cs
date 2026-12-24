using System.Numerics;
using Dalamud.Bindings.ImGui;
using Formshift.Native;

namespace Formshift.UI;

internal sealed partial class MainWindow
{
    private string boneSearch = "";
    private string animationName = "New animation";
    private string? selectedSaved;
    private bool loopCustom;
    private bool holdLastFrame = true;
    private bool cancelOnMove;
    private string syncedAnimationName = "";
    private Vector3 editEuler;
    private Vector3 editPosition;
    private string? lastEditedBone;
    private float lastEditedTime = -1f;

    private void DrawAnimator()
    {
        var animator = plugin.Animator;
        SyncAnimatorFields(animator);
        ImGui.TextWrapped("Pose the current form in-game. Start posing, move a bone, add keyframes, then play or save.");
        ImGui.TextWrapped(animator.Status);
        ImGui.TextWrapped(plugin.Library.Status);
        ImGui.Spacing();

        if (!animator.IsPosing)
        {
            if (ImGui.Button("Start posing"))
            {
                animator.StartPosing();
                plugin.EnablePosing();
                lastEditedBone = null;
            }
        }
        else if (ImGui.Button("Stop posing"))
        {
            animator.StopPosing();
        }

        ImGui.SameLine();
        if (ImGui.Button("New animation"))
        {
            animator.NewAnimation();
            SyncAnimatorFields(animator, force: true);
        }

        ImGui.SameLine();
        if (ImGui.Button("Add keyframe"))
            animator.CaptureKeyframe();

        ImGui.SetNextItemWidth(220);
        if (ImGui.InputText("Animation name", ref animationName, 60))
        {
            animator.Animation.Name = animationName;
            syncedAnimationName = animationName;
        }
        ImGui.SameLine();
        if (ImGui.Button("Save"))
            plugin.Library.Save(animator.Animation);

        var duration = animator.Animation.Duration;
        ImGui.SetNextItemWidth(220);
        if (ImGui.SliderFloat("Duration", ref duration, 0.2f, 12f, "%.2fs"))
            animator.Animation.Duration = duration;

        var time = animator.Time;
        ImGui.SetNextItemWidth(220);
        if (ImGui.SliderFloat("Time", ref time, 0f, Math.Max(0.2f, animator.Animation.Duration), "%.2fs"))
            animator.SetTime(time);

        ImGui.Checkbox("Loop playback", ref loopCustom);
        ImGui.SameLine();
        if (ImGui.Checkbox("Hold last frame", ref holdLastFrame))
            animator.Animation.HoldLastFrame = holdLastFrame;
        ImGui.SameLine();
        if (ImGui.Checkbox("Stop when I move", ref cancelOnMove))
            animator.Animation.CancelOnMove = cancelOnMove;
        if (!animator.IsPlaying)
        {
            if (ImGui.Button("Play"))
            {
                animator.Play(loopCustom);
                plugin.EnablePosing();
            }
        }
        else if (ImGui.Button("Pause"))
        {
            animator.Pause();
        }

        ImGui.Spacing();
        ImGui.BeginChild("bone-list", new Vector2(280, 280), true);
        ImGui.SetNextItemWidth(-1);
        ImGui.InputText("##bone-search", ref boneSearch, 60);
        foreach (var bone in animator.CurrentBones)
        {
            if (boneSearch.Length > 0 && bone.Name.IndexOf(boneSearch, StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            var selected = bone.Key == animator.SelectedBone;
            if (ImGui.Selectable($"{bone.Name}##{bone.Key}", selected))
                animator.SelectedBone = bone.Key;
        }
        ImGui.EndChild();

        ImGui.SameLine();
        ImGui.BeginChild("bone-edit", new Vector2(0, 280), true);
        DrawBoneEditor();
        ImGui.EndChild();

        ImGui.Spacing();
        ImGui.TextUnformatted("Keyframes");
        ImGui.BeginChild("key-list", new Vector2(280, 140), true);
        var deleteIndex = -1;
        for (var i = 0; i < animator.Animation.Keyframes.Count; i++)
        {
            var frame = animator.Animation.Keyframes[i];
            if (ImGui.Selectable($"{frame.Time:0.00}s##key{i}", Math.Abs(animator.Time - frame.Time) < 0.001f, ImGuiSelectableFlags.None, new Vector2(150, 0)))
                animator.SetTime(frame.Time);
            ImGui.SameLine();
            if (ImGui.SmallButton($"Delete##key{i}"))
                deleteIndex = i;
        }
        ImGui.EndChild();
        if (deleteIndex >= 0 && deleteIndex < animator.Animation.Keyframes.Count)
            animator.DeleteKeyframe(animator.Animation.Keyframes[deleteIndex].Time);

        ImGui.SameLine();
        ImGui.BeginChild("saved-list", new Vector2(0, 140), true);
        ImGui.TextUnformatted("Saved animations");
        foreach (var name in plugin.Library.ListNames())
        {
            if (ImGui.Selectable(name, selectedSaved == name))
                selectedSaved = name;
        }
        ImGui.EndChild();

        if (selectedSaved != null)
        {
            if (ImGui.Button("Load saved"))
            {
                var loaded = plugin.Library.Load(selectedSaved);
                if (loaded != null)
                {
                    animator.Load(loaded);
                    SyncAnimatorFields(animator, force: true);
                }
            }

            ImGui.SameLine();
            if (ImGui.Button("Play saved"))
                plugin.PlayCustom(selectedSaved, loopCustom);

            ImGui.SameLine();
            if (ImGui.Button("Delete saved"))
            {
                plugin.Library.Delete(selectedSaved);
                selectedSaved = null;
            }
        }
    }

    private void DrawBoneEditor()
    {
        var animator = plugin.Animator;
        if (!animator.IsPosing)
        {
            ImGui.TextWrapped("Start posing to see and move bones.");
            return;
        }

        if (animator.SelectedBone == null || !animator.TryGetSelected(out var pose))
        {
            ImGui.TextWrapped("Pick a bone from the list.");
            return;
        }

        if (lastEditedBone != animator.SelectedBone
            || animator.IsPlaying
            || (!ImGui.IsAnyItemActive() && Math.Abs(lastEditedTime - animator.Time) > 0.0001f))
        {
            lastEditedBone = animator.SelectedBone;
            lastEditedTime = animator.Time;
            editEuler = ToEulerDegrees(pose.Rotation);
            editPosition = pose.Position;
        }

        var bone = animator.CurrentBones.FirstOrDefault(entry => entry.Key == animator.SelectedBone);
        ImGui.TextUnformatted(string.IsNullOrEmpty(bone.Name) ? animator.SelectedBone : bone.Name);
        ImGui.TextWrapped("Rotation is in degrees. Position is local to the parent bone.");

        var changed = false;
        changed |= ImGui.SliderFloat("Turn X", ref editEuler.X, -180f, 180f, "%.1f");
        changed |= ImGui.SliderFloat("Turn Y", ref editEuler.Y, -180f, 180f, "%.1f");
        changed |= ImGui.SliderFloat("Turn Z", ref editEuler.Z, -180f, 180f, "%.1f");
        changed |= ImGui.SliderFloat("Move X", ref editPosition.X, -2f, 2f, "%.3f");
        changed |= ImGui.SliderFloat("Move Y", ref editPosition.Y, -2f, 2f, "%.3f");
        changed |= ImGui.SliderFloat("Move Z", ref editPosition.Z, -2f, 2f, "%.3f");

        if (changed)
        {
            animator.SetSelected(new BonePose(editPosition, FromEulerDegrees(editEuler), pose.Scale));
        }

        if (ImGui.Button("Reset this bone"))
        {
            animator.ResetSelected();
            lastEditedBone = null;
        }
    }

    private void SyncAnimatorFields(Formshift.Services.PoseAnimator animator, bool force = false)
    {
        if (!force && syncedAnimationName == animator.Animation.Name
            && holdLastFrame == animator.Animation.HoldLastFrame
            && cancelOnMove == animator.Animation.CancelOnMove
            && loopCustom == animator.Animation.Loop)
            return;

        if (force || syncedAnimationName != animator.Animation.Name)
        {
            animationName = animator.Animation.Name;
            syncedAnimationName = animator.Animation.Name;
        }

        loopCustom = animator.Animation.Loop;
        holdLastFrame = animator.Animation.HoldLastFrame;
        cancelOnMove = animator.Animation.CancelOnMove;
    }

    private static Vector3 ToEulerDegrees(Quaternion rotation)
    {
        var q = Quaternion.Normalize(rotation);
        var sinr = 2f * (q.W * q.X + q.Y * q.Z);
        var cosr = 1f - 2f * (q.X * q.X + q.Y * q.Y);
        var roll = MathF.Atan2(sinr, cosr);

        var sinp = 2f * (q.W * q.Y - q.Z * q.X);
        var pitch = Math.Abs(sinp) >= 1f ? MathF.CopySign(MathF.PI / 2f, sinp) : MathF.Asin(sinp);

        var siny = 2f * (q.W * q.Z + q.X * q.Y);
        var cosy = 1f - 2f * (q.Y * q.Y + q.Z * q.Z);
        var yaw = MathF.Atan2(siny, cosy);

        return new Vector3(roll, pitch, yaw) * (180f / MathF.PI);
    }

    private static Quaternion FromEulerDegrees(Vector3 degrees)
    {
        var radians = degrees * (MathF.PI / 180f);
        return Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(radians.Z, radians.Y, radians.X));
    }
}
