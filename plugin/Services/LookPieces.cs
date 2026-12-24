using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace Formshift.Services;

internal readonly record struct GearPiece(ushort Id, byte Variant, byte Stain0, byte Stain1)
{
    public static GearPiece FromPacked(uint value) => new(
        (ushort)(value & 0xFFFF),
        (byte)((value >> 16) & 0xFF),
        (byte)((value >> 24) & 0xFF),
        0);

    public EquipmentModelId ToModel() => new()
    {
        Id = Id,
        Variant = Variant,
        Stain0 = Stain0,
        Stain1 = Stain1,
    };

    public bool IsEmpty => Id == 0;
}

internal readonly record struct WeaponPiece(ushort Id, ushort Type, ushort Variant, byte Stain0, byte Stain1)
{
    public static WeaponPiece FromPacked(ulong value) => new(
        (ushort)(value & 0xFFFF),
        (ushort)((value >> 16) & 0xFFFF),
        (ushort)((value >> 32) & 0xFFFF),
        (byte)((value >> 48) & 0xFF),
        (byte)((value >> 56) & 0xFF));

    public WeaponModelId ToModel() => new()
    {
        Id = Id,
        Type = Type,
        Variant = Variant,
        Stain0 = Stain0,
        Stain1 = Stain1,
    };
}

internal sealed class HumanLook
{
    public byte[] Customize { get; init; } = new byte[26];
    public GearPiece[] Gear { get; init; } = new GearPiece[10];
    public WeaponPiece MainHand { get; init; }
    public WeaponPiece OffHand { get; init; }
}
