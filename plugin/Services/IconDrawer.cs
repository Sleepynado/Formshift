using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;

namespace Formshift.Services;

internal sealed class IconDrawer
{
    private readonly ITextureProvider textures;

    public IconDrawer(ITextureProvider textures)
    {
        this.textures = textures;
    }

    public void Draw(uint iconId, Vector2 size)
    {
        var min = ImGui.GetCursorScreenPos();
        Draw(iconId, min, size);
        ImGui.Dummy(size);
    }

    public void Draw(uint iconId, Vector2 position, Vector2 size)
    {
        if (iconId != 0
            && textures.TryGetFromGameIcon(new GameIconLookup(iconId), out var texture)
            && texture.TryGetWrap(out var wrap, out _))
        {
            ImGui.GetWindowDrawList().AddImage(wrap.Handle, position, position + size);
            return;
        }

        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(position, position + size, ImGui.GetColorU32(ImGuiCol.FrameBg), 4f);
        draw.AddRect(position, position + size, ImGui.GetColorU32(ImGuiCol.Border), 4f);
    }
}
