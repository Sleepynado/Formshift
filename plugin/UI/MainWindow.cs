using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using Formshift.Services;

namespace Formshift.UI;

internal sealed partial class MainWindow : Window
{
    private readonly Plugin plugin;
    private string search = "";
    private string animationSearch = "";
    private int kindFilter;
    private bool favoritesOnly;
    private string? selectedKey;
    private ushort selectedAnimation;
    private bool loopAnimation;

    public MainWindow(Plugin plugin) : base("Formshift###FormshiftMain")
    {
        this.plugin = plugin;
        Size = new Vector2(920, 680);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(640, 420),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    public override void Draw()
    {
        plugin.Catalog.EnsureLoaded();
        ImGui.TextWrapped("This changes your look on your client only. Other players still see your real character. Revert puts your own form back.");
        ImGui.Spacing();
        ImGui.TextWrapped(plugin.FormStatus);
        ImGui.TextWrapped(plugin.Catalog.Status);
        ImGui.Spacing();

        if (!ImGui.BeginTabBar("FormshiftTabs"))
            return;

        if (ImGui.BeginTabItem("Forms"))
        {
            DrawForms();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Animations"))
        {
            DrawAnimations();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Animator"))
        {
            DrawAnimator();
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    private void DrawForms()
    {
        ImGui.SetNextItemWidth(280);
        ImGui.InputText("Search", ref search, 80);
        ImGui.SameLine();
        ImGui.Checkbox("Favorites only", ref favoritesOnly);
        ImGui.SameLine();
        if (ImGui.Button("Revert"))
            plugin.Revert();

        DrawKindFilter();
        DrawScale();

        var kind = kindFilter switch
        {
            1 => FormKind.Minion,
            2 => FormKind.Enemy,
            3 => FormKind.Npc,
            4 => FormKind.Mount,
            _ => (FormKind?)null,
        };

        var results = plugin.Catalog.Search(search, kind, favoritesOnly, plugin.Configuration.Favorites, 250);
        ImGui.TextUnformatted($"{results.Count} shown. Type a name to narrow a long list.");

        ImGui.BeginChild("form-list", new Vector2(420, -1), true);
        foreach (var entry in results)
        {
            var selected = entry.Key == selectedKey;
            var star = plugin.Configuration.IsFavorite(entry.Key) ? "* " : "";
            plugin.Icons.Draw(entry.IconId, new Vector2(32, 32));
            ImGui.SameLine();
            if (ImGui.Selectable($"{star}{entry.Name}##{entry.Key}", selected, ImGuiSelectableFlags.None, new Vector2(0, 32)))
                selectedKey = entry.Key;
        }
        ImGui.EndChild();

        ImGui.SameLine();
        ImGui.BeginChild("form-detail", new Vector2(0, -1), true);
        DrawSelected();
        ImGui.EndChild();
    }

    private void DrawKindFilter()
    {
        ImGui.RadioButton("All", ref kindFilter, 0);
        ImGui.SameLine();
        ImGui.RadioButton("Minions", ref kindFilter, 1);
        ImGui.SameLine();
        ImGui.RadioButton("Enemies", ref kindFilter, 2);
        ImGui.SameLine();
        ImGui.RadioButton("NPCs", ref kindFilter, 3);
        ImGui.SameLine();
        ImGui.RadioButton("Mounts", ref kindFilter, 4);
    }

    private void DrawScale()
    {
        var native = plugin.Configuration.UseNativeScale;
        if (ImGui.Checkbox("Use the form's own size", ref native))
        {
            plugin.Configuration.UseNativeScale = native;
            plugin.Configuration.Save();
        }

        if (!native)
        {
            var scale = plugin.Configuration.CustomScale;
            ImGui.SetNextItemWidth(220);
            if (ImGui.SliderFloat("Size", ref scale, 0.2f, 4f, "%.2f"))
            {
                plugin.Configuration.CustomScale = scale;
                plugin.Configuration.Save();
            }
        }
    }

    private void DrawSelected()
    {
        var entry = selectedKey == null ? null : plugin.Catalog.Find(selectedKey);
        if (entry == null)
        {
            ImGui.TextWrapped("Pick a minion, enemy, NPC, or mount from the list.");
            return;
        }

        plugin.Icons.Draw(entry.IconId, new Vector2(64, 64));
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.TextUnformatted(entry.Name);
        ImGui.TextUnformatted($"{entry.KindLabel}  ·  {entry.FamilyLabel}");
        ImGui.EndGroup();
        ImGui.TextWrapped(entry.Detail);
        ImGui.TextUnformatted($"Own size: {entry.NativeScale:0.##}");
        ImGui.Spacing();

        if (ImGui.Button("Transform"))
            plugin.Transform(entry);
        ImGui.SameLine();
        if (ImGui.Button(plugin.Configuration.IsFavorite(entry.Key) ? "Remove favorite" : "Add favorite"))
            plugin.Configuration.ToggleFavorite(entry.Key);
        ImGui.SameLine();
        if (ImGui.Button("Revert"))
            plugin.Revert();

        ImGui.Spacing();
        ImGui.TextWrapped(FamilyHelp(entry));
    }

    private void DrawAnimations()
    {
        ImGui.TextWrapped(plugin.Animator.IsPosing || plugin.Animator.IsHolding
            ? plugin.Animator.Status
            : plugin.AnimationStatus);
        ImGui.TextWrapped("Click an animation to play it. Leave Loop unchecked to play it once. These use the selected form's own skeleton.");
        ImGui.Spacing();
        ImGui.SetNextItemWidth(280);
        ImGui.InputText("Search animations", ref animationSearch, 80);
        ImGui.Checkbox("Loop the selected animation", ref loopAnimation);
        if (ImGui.Button("Unstick"))
            plugin.UnstickAnimation();

        if (plugin.CurrentForm?.ModelId == 8212)
        {
            ImGui.SameLine();
            if (ImGui.Button("Sit"))
                plugin.PlayFoxKitSit();
            ImGui.TextWrapped("Sit plays once, stays seated, and returns to Fox Kit's normal animations when you move.");
        }

        var form = plugin.CurrentForm ?? (selectedKey == null ? null : plugin.Catalog.Find(selectedKey));
        var animations = plugin.Catalog.AnimationsFor(form);
        ImGui.BeginChild("anim-list", new Vector2(0, -40), true);
        foreach (var animation in animations)
        {
            if (animationSearch.Length > 0
                && animation.Name.IndexOf(animationSearch, StringComparison.OrdinalIgnoreCase) < 0
                && animation.Id.ToString() != animationSearch)
                continue;

            var selected = animation.Id == selectedAnimation;
            if (ImGui.Selectable($"{animation.Id}  {animation.Name}", selected))
            {
                selectedAnimation = animation.Id;
                plugin.PlayAnimation(animation, loopAnimation);
            }
        }
        ImGui.EndChild();

        var chosen = animations.FirstOrDefault(animation => animation.Id == selectedAnimation);
        if (chosen != null && ImGui.Button($"Play {chosen.Name}"))
            plugin.PlayAnimation(chosen, loopAnimation);
    }

    private static string FamilyHelp(FormEntry entry) => entry.Family switch
    {
        ModelFamily.Monster => "This form uses a monster skeleton. Idle and movement come from that creature's own animations.",
        ModelFamily.Demihuman => "This form uses a demihuman skeleton and that NPC's clothing.",
        _ => "This form uses a human look: race, face, and clothing. Some unique NPC faces may not stay on a player character.",
    };
}
