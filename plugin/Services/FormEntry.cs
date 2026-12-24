namespace Formshift.Services;

internal enum FormKind
{
    Minion,
    Enemy,
    Npc,
    Mount,
}

internal enum ModelFamily
{
    Human = 1,
    Demihuman = 2,
    Monster = 3,
}

internal sealed class FormEntry
{
    public required string Key { get; init; }
    public required FormKind Kind { get; init; }
    public required uint SourceId { get; init; }
    public required string Name { get; init; }
    public required uint ModelCharaId { get; init; }
    public required ModelFamily Family { get; init; }
    public required ushort ModelId { get; init; }
    public required float NativeScale { get; init; }
    public uint IconId { get; set; }
    public string Detail { get; init; } = "";

    public string KindLabel => Kind switch
    {
        FormKind.Minion => "Minion",
        FormKind.Enemy => "Enemy",
        FormKind.Npc => "NPC",
        FormKind.Mount => "Mount",
        _ => "Form",
    };

    public string FamilyLabel => Family switch
    {
        ModelFamily.Human => "Human",
        ModelFamily.Demihuman => "Demihuman",
        ModelFamily.Monster => "Monster",
        _ => "Unknown",
    };

    public string SearchText { get; init; } = "";
}
