namespace Formshift.Services;

internal sealed class AnimationEntry
{
    public required ushort Id { get; init; }
    public required string Name { get; init; }
    public required bool Loop { get; init; }
}
