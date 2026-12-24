using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace Formshift.Services;

internal sealed class AnimationPlayer
{
    private readonly IObjectTable objects;
    private readonly IPluginLog log;
    private ushort loopingId;
    private DateTimeOffset oneShotUntil = DateTimeOffset.MinValue;

    public AnimationPlayer(IObjectTable objects, IPluginLog log)
    {
        this.objects = objects;
        this.log = log;
    }

    public string Status { get; private set; } = "No form animation is playing.";

    public unsafe bool Play(AnimationEntry animation, bool loop)
    {
        var character = LocalCharacter();
        if (character == null)
        {
            Status = "Log into a character before playing an animation.";
            return false;
        }

        try
        {
            loopingId = 0;
            oneShotUntil = DateTimeOffset.MinValue;
            character->Timeline.BaseOverride = 0;

            if (loop)
            {
                loopingId = animation.Id;
                character->Timeline.BaseOverride = animation.Id;
                character->Timeline.PlayActionTimeline(animation.Id, animation.Id);
                Status = $"Looping {animation.Name}.";
            }
            else
            {
                character->Timeline.PlayActionTimeline(animation.Id, 0);
                if (animation.Loop)
                    oneShotUntil = DateTimeOffset.UtcNow.AddSeconds(3.2);
                Status = $"Playing {animation.Name} once.";
            }

            return true;
        }
        catch (Exception exception)
        {
            log.Error(exception, "Could not play timeline {Id}.", animation.Id);
            Status = "That animation could not be played. See /xllog for the error.";
            return false;
        }
    }

    public unsafe void Tick()
    {
        var character = LocalCharacter();
        if (character == null)
            return;

        try
        {
            if (loopingId != 0)
            {
                if (character->Timeline.BaseOverride != loopingId)
                    character->Timeline.BaseOverride = loopingId;
                return;
            }

            if (oneShotUntil != DateTimeOffset.MinValue && DateTimeOffset.UtcNow >= oneShotUntil)
            {
                oneShotUntil = DateTimeOffset.MinValue;
                character->Timeline.BaseOverride = 0;
                character->Timeline.PlayActionTimeline(3, 0);
                Status = "The one-shot animation finished.";
            }
        }
        catch (Exception exception)
        {
            log.Debug(exception, "Animation tick failed.");
        }
    }

    public unsafe void Unstick()
    {
        var character = LocalCharacter();
        if (character == null)
            return;

        try
        {
            loopingId = 0;
            oneShotUntil = DateTimeOffset.MinValue;
            character->Timeline.BaseOverride = 0;
            character->Timeline.OverallSpeed = 1f;
            character->SetMode(CharacterModes.Normal, 0);
            character->Timeline.PlayActionTimeline(3, 0);
            Status = "Returned to idle.";
        }
        catch (Exception exception)
        {
            log.Warning(exception, "Could not reset the animation.");
            Status = "The animation could not be reset.";
        }
    }

    private unsafe Character* LocalCharacter()
    {
        var player = objects.LocalPlayer;
        return player == null || player.Address == 0 ? null : (Character*)player.Address;
    }
}
