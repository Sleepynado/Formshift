using Dalamud.Configuration;
using Dalamud.Plugin;

namespace Formshift;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public bool UseNativeScale { get; set; } = true;
    public float CustomScale { get; set; } = 1f;
    public List<string> Favorites { get; set; } = [];

    [NonSerialized]
    private IDalamudPluginInterface? pluginInterface;

    public void Initialize(IDalamudPluginInterface pi) => pluginInterface = pi;

    public bool IsFavorite(string key) => Favorites.Contains(key);

    public void ToggleFavorite(string key)
    {
        if (!Favorites.Remove(key))
            Favorites.Add(key);
        Save();
    }

    public void Save() => pluginInterface?.SavePluginConfig(this);
}
