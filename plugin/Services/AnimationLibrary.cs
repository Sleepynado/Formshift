using System.Text.Json;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace Formshift.Services;

internal sealed class AnimationLibrary
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    private readonly string folder;
    private readonly IPluginLog log;

    public AnimationLibrary(IDalamudPluginInterface pluginInterface, IPluginLog log)
    {
        this.log = log;
        folder = Path.Combine(pluginInterface.ConfigDirectory.FullName, "animations");
        Directory.CreateDirectory(folder);
        EnsureBuiltIn();
    }

    public CustomAnimation? LoadBuiltIn(string name) => Load(name);

    private void EnsureBuiltIn()
    {
        try
        {
            var path = Path.Combine(folder, "Fox Kit Sit.json");
            if (!File.Exists(path))
                File.WriteAllText(path, FoxKitSit.Json);
        }
        catch (Exception exception)
        {
            log.Warning(exception, "Could not install the Fox Kit sit animation.");
        }
    }

    public string Status { get; private set; } = "No custom animation has been saved yet.";

    public List<string> ListNames()
    {
        Directory.CreateDirectory(folder);
        return Directory.GetFiles(folder, "*.json")
            .Select(Path.GetFileNameWithoutExtension)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Cast<string>()
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public bool Save(CustomAnimation animation)
    {
        try
        {
            var name = Sanitize(animation.Name);
            if (name.Length == 0)
            {
                Status = "Give the animation a name before saving.";
                return false;
            }

            animation.Name = name;
            var path = Path.Combine(folder, name + ".json");
            File.WriteAllText(path, JsonSerializer.Serialize(animation, JsonOptions));
            Status = $"Saved {name}.";
            return true;
        }
        catch (Exception exception)
        {
            log.Error(exception, "Could not save custom animation.");
            Status = "The animation could not be saved. See /xllog for the error.";
            return false;
        }
    }

    public CustomAnimation? Load(string name)
    {
        try
        {
            var path = Path.Combine(folder, Sanitize(name) + ".json");
            if (!File.Exists(path))
            {
                Status = "That saved animation could not be found.";
                return null;
            }

            var animation = JsonSerializer.Deserialize<CustomAnimation>(File.ReadAllText(path));
            if (animation == null)
            {
                Status = "That saved animation could not be read.";
                return null;
            }

            Status = $"Loaded {animation.Name}.";
            return animation;
        }
        catch (Exception exception)
        {
            log.Error(exception, "Could not load custom animation {Name}.", name);
            Status = "The animation could not be loaded. See /xllog for the error.";
            return null;
        }
    }

    public bool Delete(string name)
    {
        try
        {
            var path = Path.Combine(folder, Sanitize(name) + ".json");
            if (File.Exists(path))
                File.Delete(path);
            Status = $"Deleted {Sanitize(name)}.";
            return true;
        }
        catch (Exception exception)
        {
            log.Error(exception, "Could not delete custom animation {Name}.", name);
            Status = "The animation could not be deleted. See /xllog for the error.";
            return false;
        }
    }

    private static string Sanitize(string name)
    {
        var cleaned = new string(name.Trim().Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch).ToArray());
        return cleaned.Length > 60 ? cleaned[..60] : cleaned;
    }
}
