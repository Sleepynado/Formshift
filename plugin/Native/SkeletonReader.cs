using System.Numerics;
using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Animation.Rig;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace Formshift.Native;

internal readonly record struct BonePose(Vector3 Position, Quaternion Rotation, Vector3 Scale);

internal readonly record struct BoneInfo(int Partial, int Index, string Name, string Key);

internal unsafe sealed class CharacterSkeleton
{
    public required nint Actor { get; init; }
    public required Skeleton* Native { get; init; }
    public required List<PartialPose> Partials { get; init; }

    public List<BoneInfo> Bones()
    {
        var bones = new List<BoneInfo>();
        foreach (var partial in Partials)
        {
            foreach (var pair in partial.Bones.OrderBy(entry => entry.Value))
                bones.Add(new BoneInfo(partial.PartialIndex, pair.Value, pair.Key, Key(partial.PartialIndex, pair.Key)));
        }

        return bones;
    }

    public bool TryGetLocal(string key, out BonePose pose)
    {
        pose = default;
        return TryFind(key, out var partial, out var index) && partial.TryLocal(index, out pose);
    }

    public void WriteLocal(string key, BonePose pose)
    {
        if (TryFind(key, out var partial, out var index))
            partial.WriteLocal(index, pose);
    }

    public void FinishWrites()
    {
        foreach (var partial in Partials)
            partial.FinishWrites();
        if (Native != null)
            SkeletonHelper.SyncModelSpacePoses(Native);
    }

    public void ApplyLocalPose(IReadOnlyDictionary<string, BonePose> pose)
    {
        foreach (var partial in Partials)
            partial.ApplyLocalPose(pose);
        FinishWrites();
    }

    public Dictionary<string, BonePose> CaptureLocal()
    {
        var pose = new Dictionary<string, BonePose>(StringComparer.Ordinal);
        foreach (var bone in Bones())
        {
            if (TryGetLocal(bone.Key, out var local))
                pose[bone.Key] = local;
        }

        return pose;
    }

    private bool TryFind(string key, out PartialPose partial, out int index)
    {
        partial = null!;
        index = -1;
        foreach (var candidate in Partials)
        {
            foreach (var pair in candidate.Bones)
            {
                if (Key(candidate.PartialIndex, pair.Key) != key)
                    continue;
                partial = candidate;
                index = pair.Value;
                return true;
            }
        }

        return false;
    }

    public static string Key(int partial, string name) => partial + ":" + name;
}

internal unsafe sealed class PartialPose
{
    public required int PartialIndex { get; init; }
    public required nint[] PoseAddresses { get; init; }
    public required Dictionary<string, int> Bones { get; init; }
    public required short[] Parents { get; init; }
    public required string[] Names { get; init; }

    public bool TryLocal(int index, out BonePose pose)
    {
        pose = default;
        foreach (var address in PoseAddresses)
        {
            if (TryLocal((hkaPose*)address, index, out pose))
                return true;
        }

        return false;
    }

    public void WriteLocal(int index, BonePose pose)
    {
        foreach (var address in PoseAddresses)
            WriteLocal((hkaPose*)address, index, pose);
    }

    public void ApplyLocalPose(IReadOnlyDictionary<string, BonePose> pose)
    {
        var count = Names.Length;
        var locals = new BonePose[count];
        var modelPos = new Vector3[count];
        var modelRot = new Quaternion[count];
        var modelScl = new Vector3[count];
        var ready = new bool[count];
        for (var i = 0; i < count; i++)
        {
            modelRot[i] = Quaternion.Identity;
            modelScl[i] = Vector3.One;
            var local = default(BonePose);
            var hasLocal = !string.IsNullOrEmpty(Names[i])
                && pose.TryGetValue(CharacterSkeleton.Key(PartialIndex, Names[i]), out local);
            if (!hasLocal && !TryLocal(i, out local))
                local = new BonePose(Vector3.Zero, Quaternion.Identity, Vector3.One);
            locals[i] = local;
        }

        for (var i = 0; i < count; i++)
            ComposeModel(i, locals, modelPos, modelRot, modelScl, ready);

        for (var i = 0; i < count; i++)
            WriteModel(i, modelPos[i], modelRot[i], modelScl[i]);
    }

    private void ComposeModel(
        int index,
        BonePose[] locals,
        Vector3[] modelPos,
        Quaternion[] modelRot,
        Vector3[] modelScl,
        bool[] ready)
    {
        if (index < 0 || index >= locals.Length || ready[index])
            return;

        ready[index] = true;
        var local = locals[index];
        var parent = index < Parents.Length ? Parents[index] : (short)-1;
        if (parent < 0 || parent >= locals.Length || parent == index)
        {
            modelPos[index] = local.Position;
            modelRot[index] = local.Rotation;
            modelScl[index] = local.Scale;
            return;
        }

        ComposeModel(parent, locals, modelPos, modelRot, modelScl, ready);
        modelRot[index] = Quaternion.Normalize(modelRot[parent] * local.Rotation);
        modelScl[index] = modelScl[parent] * local.Scale;
        modelPos[index] = modelPos[parent] + Vector3.Transform(local.Position * modelScl[parent], modelRot[parent]);
    }

    public void FinishWrites()
    {
        foreach (var address in PoseAddresses)
        {
            var pose = (hkaPose*)address;
            if (pose == null)
                continue;
            pose->ModelInSync = 1;
            pose->LocalInSync = 0;
            pose->SyncLocalSpace();
        }
    }

    private void WriteModel(int index, Vector3 position, Quaternion rotation, Vector3 scale)
    {
        foreach (var address in PoseAddresses)
            WriteModel((hkaPose*)address, index, position, rotation, scale);
    }

    private static void WriteModel(hkaPose* pose, int index, Vector3 position, Quaternion rotation, Vector3 scale)
    {
        if (!BoneInRange(pose, index))
            return;

        var bonePtr = pose->AccessBoneModelSpace(index, hkaPose.PropagateOrNot.DontPropagate);
        if (bonePtr == null)
            return;

        var bone = *bonePtr;
        bone.Translation.X = position.X;
        bone.Translation.Y = position.Y;
        bone.Translation.Z = position.Z;
        bone.Rotation.X = rotation.X;
        bone.Rotation.Y = rotation.Y;
        bone.Rotation.Z = rotation.Z;
        bone.Rotation.W = rotation.W;
        bone.Scale.X = scale.X;
        bone.Scale.Y = scale.Y;
        bone.Scale.Z = scale.Z;
        *bonePtr = bone;
        pose->ModelInSync = 1;
        pose->LocalInSync = 0;
        if (pose->BoneFlags.Data != null && index < pose->BoneFlags.Length)
            pose->BoneFlags.Data[index] = (uint)hkaPose.BoneFlag.BoneLocalDirty;
    }

    private static bool TryLocal(hkaPose* pose, int index, out BonePose bonePose)
    {
        bonePose = default;
        if (!BoneInRange(pose, index))
            return false;

        var bonePtr = pose->AccessBoneLocalSpace(index);
        if (bonePtr == null)
            return false;

        var bone = *bonePtr;
        var position = new Vector3(bone.Translation.X, bone.Translation.Y, bone.Translation.Z);
        var rotation = new Quaternion(bone.Rotation.X, bone.Rotation.Y, bone.Rotation.Z, bone.Rotation.W);
        var scale = new Vector3(bone.Scale.X, bone.Scale.Y, bone.Scale.Z);
        if (!float.IsFinite(position.X) || !float.IsFinite(rotation.W))
            return false;

        bonePose = new BonePose(position, Quaternion.Normalize(rotation), scale);
        return true;
    }

    private static void WriteLocal(hkaPose* pose, int index, BonePose bonePose)
    {
        if (!BoneInRange(pose, index))
            return;

        var bonePtr = pose->AccessBoneLocalSpace(index);
        if (bonePtr == null)
            return;

        var bone = *bonePtr;
        bone.Translation.X = bonePose.Position.X;
        bone.Translation.Y = bonePose.Position.Y;
        bone.Translation.Z = bonePose.Position.Z;
        bone.Rotation.X = bonePose.Rotation.X;
        bone.Rotation.Y = bonePose.Rotation.Y;
        bone.Rotation.Z = bonePose.Rotation.Z;
        bone.Rotation.W = bonePose.Rotation.W;
        bone.Scale.X = bonePose.Scale.X;
        bone.Scale.Y = bonePose.Scale.Y;
        bone.Scale.Z = bonePose.Scale.Z;
        *bonePtr = bone;
        pose->LocalInSync = 1;
        pose->ModelInSync = 0;
        if (pose->BoneFlags.Data != null && index < pose->BoneFlags.Length)
            pose->BoneFlags.Data[index] = (uint)hkaPose.BoneFlag.BoneModelDirty;
    }

    private static bool BoneInRange(hkaPose* pose, int index)
    {
        if (pose == null || pose->Skeleton == null || index < 0)
            return false;
        return index < pose->LocalPose.Length
            && index < pose->ModelPose.Length
            && index < pose->Skeleton->Bones.Length;
    }
}

internal static unsafe class SkeletonReader
{
    public static bool TryRead(nint actor, out CharacterSkeleton? skeleton)
    {
        skeleton = null;
        if (actor == 0)
            return false;

        try
        {
            var gameObject = (GameObject*)actor;
            var draw = gameObject->DrawObject;
            if (draw == null || draw->GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase)
                return false;

            var characterBase = (CharacterBase*)draw;
            var native = characterBase->Skeleton;
            if (native == null || native->PartialSkeletons == null || native->PartialSkeletonCount == 0)
                return false;

            var partials = new List<PartialPose>();
            var count = Math.Min((int)native->PartialSkeletonCount, 8);
            for (var p = 0; p < count; p++)
            {
                var poseAddresses = new List<nint>(4);
                hkaPose* pose = null;
                for (var poseIndex = 0; poseIndex < 4; poseIndex++)
                {
                    var candidate = native->PartialSkeletons[p].GetHavokPose(poseIndex);
                    if (candidate == null || candidate->Skeleton == null || candidate->LocalPose.Data == null || candidate->ModelPose.Data == null)
                        continue;
                    poseAddresses.Add((nint)candidate);
                    if (pose == null)
                        pose = candidate;
                }

                if (pose == null || poseAddresses.Count == 0)
                    continue;

                var boneCount = Math.Min(pose->Skeleton->Bones.Length, Math.Min(pose->LocalPose.Length, pose->ModelPose.Length));
                if (boneCount <= 0 || boneCount > 1024)
                    continue;

                var names = new Dictionary<string, int>(StringComparer.Ordinal);
                var boneNames = new string[boneCount];
                for (var i = 0; i < boneCount; i++)
                {
                    var name = ReadBoneName(pose->Skeleton, i);
                    boneNames[i] = name ?? "";
                    if (!string.IsNullOrEmpty(name))
                        names.TryAdd(name, i);
                }

                var parents = new short[boneCount];
                Array.Fill(parents, (short)-1);
                if (pose->Skeleton->ParentIndices.Data != null)
                {
                    var parentCount = Math.Min(boneCount, pose->Skeleton->ParentIndices.Length);
                    for (var i = 0; i < parentCount; i++)
                        parents[i] = pose->Skeleton->ParentIndices.Data[i];
                }

                partials.Add(new PartialPose
                {
                    PartialIndex = p,
                    PoseAddresses = poseAddresses.ToArray(),
                    Bones = names,
                    Parents = parents,
                    Names = boneNames,
                });
            }

            if (partials.Count == 0)
                return false;

            skeleton = new CharacterSkeleton
            {
                Actor = actor,
                Native = native,
                Partials = partials,
            };
            return true;
        }
        catch
        {
            skeleton = null;
            return false;
        }
    }

    private static string? ReadBoneName(hkaSkeleton* skeleton, int index)
    {
        if (skeleton == null || skeleton->Bones.Data == null || index < 0 || index >= skeleton->Bones.Length)
            return null;

        var ptr = skeleton->Bones.Data[index].Name.StringAndFlag;
        if (ptr == null)
            return null;

        var text = Marshal.PtrToStringUTF8((nint)((ulong)ptr & ~1LU));
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }
}
