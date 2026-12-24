using Dalamud.Game.Command;
using Dalamud.Hooking;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Formshift.Services;
using Formshift.UI;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;

namespace Formshift;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/formshift";
    private const string UpdateAnimationsSignature = "E8 ?? ?? ?? ?? 48 8B 0D ?? ?? ?? ?? 48 8B 6C 24 58";
    private const string RenderSignature = "E8 ?? ?? ?? ?? 48 81 C3 ?? ?? ?? ?? BF ?? ?? ?? ?? 33 ED";

    private readonly IDalamudPluginInterface pluginInterface;
    private readonly ICommandManager commandManager;
    private readonly IFramework framework;
    private readonly WindowSystem windows = new("Formshift");
    private readonly MainWindow mainWindow;
    private readonly FormApplier applier;
    private readonly AnimationPlayer animations;
    private readonly IconDrawer icons;
    private readonly IGameInteropProvider interop;
    private readonly ISigScanner scanner;
    private Hook<UpdateAnimationsDelegate>? updateHook;
    private Hook<RenderDelegate>? renderHook;

    private unsafe delegate void UpdateAnimationsDelegate(Skeleton* first, float deltaTime);

    private delegate nint RenderDelegate(nint a1, nint a2, nint a3, int a4);

    public Plugin(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commandManager,
        IFramework framework,
        IObjectTable objects,
        IClientState clientState,
        IDataManager data,
        ITextureProvider textures,
        IGameInteropProvider interop,
        ISigScanner scanner,
        IPluginLog log)
    {
        this.pluginInterface = pluginInterface;
        this.commandManager = commandManager;
        this.framework = framework;
        this.interop = interop;
        this.scanner = scanner;
        Log = log;

        Configuration = pluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Configuration.Initialize(pluginInterface);
        Catalog = new FormCatalog(data, log);
        applier = new FormApplier(objects, clientState, Catalog, Configuration, log);
        animations = new AnimationPlayer(objects, log);
        icons = new IconDrawer(textures);
        Library = new AnimationLibrary(pluginInterface, log);
        Animator = new PoseAnimator(objects, log);
        mainWindow = new MainWindow(this);
        windows.AddWindow(mainWindow);

        commandManager.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Formshift. Search a minion, enemy, NPC, or mount, then transform or revert.",
        });

        pluginInterface.UiBuilder.Draw += windows.Draw;
        pluginInterface.UiBuilder.OpenMainUi += ToggleMain;
        pluginInterface.UiBuilder.OpenConfigUi += ToggleMain;
        framework.Update += OnFramework;
        log.Information("Formshift loaded.");
    }

    public Configuration Configuration { get; }

    internal FormCatalog Catalog { get; }

    internal IconDrawer Icons => icons;

    internal AnimationLibrary Library { get; }

    internal PoseAnimator Animator { get; }

    internal void EnablePosing()
    {
        if (Animator.IsPosing)
            EnablePoseHooks();
    }

    internal IPluginLog Log { get; }

    public string FormStatus => applier.Status;

    public string AnimationStatus => animations.Status;

    internal FormEntry? CurrentForm => applier.Current;

    internal bool Transform(FormEntry entry)
    {
        Animator.StopPosing();
        DisablePoseHooks();
        return applier.Transform(entry);
    }

    public bool Revert()
    {
        Animator.StopPosing();
        DisablePoseHooks();
        animations.Unstick();
        return applier.Revert();
    }

    internal bool PlayAnimation(AnimationEntry animation, bool loop)
    {
        Animator.StopPosing();
        DisablePoseHooks();
        return animations.Play(animation, loop);
    }

    internal bool PlayCustom(string name, bool loop)
    {
        var loaded = Library.Load(name);
        if (loaded == null)
            return false;

        animations.Unstick();
        if (!Animator.PlayNamed(loaded, loop))
            return false;

        EnablePosing();
        return true;
    }

    internal bool PlayFoxKitSit()
    {
        Library.LoadBuiltIn("Fox Kit Sit");
        return PlayCustom("Fox Kit Sit", loop: false);
    }

    public void UnstickAnimation()
    {
        Animator.StopPosing();
        DisablePoseHooks();
        animations.Unstick();
    }

    public void Dispose()
    {
        framework.Update -= OnFramework;
        pluginInterface.UiBuilder.Draw -= windows.Draw;
        pluginInterface.UiBuilder.OpenMainUi -= ToggleMain;
        pluginInterface.UiBuilder.OpenConfigUi -= ToggleMain;
        commandManager.RemoveHandler(Command);
        windows.RemoveAllWindows();
        Animator.StopPosing();
        animations.Unstick();
        DisablePoseHooks();
        applier.Dispose();
        Configuration.Save();
    }

    private void OnCommand(string command, string args) => ToggleMain();

    private void ToggleMain() => mainWindow.Toggle();

    private void OnFramework(IFramework framework)
    {
        try
        {
            applier.Tick();
            animations.Tick();
            SyncPoseHooks();
            Animator.Tick((float)framework.UpdateDelta.TotalSeconds);
            if (Animator.IsPosing && updateHook == null && renderHook == null)
                Animator.ApplyWorkingPose();
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Formshift update failed.");
        }
    }

    private void SyncPoseHooks()
    {
        if (Animator.IsPosing)
            EnablePoseHooks();
        else
            DisablePoseHooks();
    }

    private void EnablePoseHooks()
    {
        if (updateHook != null || renderHook != null)
            return;
        TryHook();
    }

    private void DisablePoseHooks()
    {
        updateHook?.Disable();
        updateHook?.Dispose();
        updateHook = null;
        renderHook?.Disable();
        renderHook?.Dispose();
        renderHook = null;
    }

    private unsafe void TryHook()
    {
        try
        {
            var address = ResolveCall(scanner, UpdateAnimationsSignature);
            if (address == nint.Zero)
            {
                logMissing("animation update");
            }
            else
            {
                updateHook = interop.HookFromAddress<UpdateAnimationsDelegate>(address, OnUpdateAnimations);
                updateHook.Enable();
            }
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "Animation hook failed, so custom poses will use the framework tick.");
            updateHook = null;
        }

        try
        {
            var renderAddress = ResolveCall(scanner, RenderSignature);
            if (renderAddress == nint.Zero)
            {
                logMissing("bone render update");
                return;
            }

            renderHook = interop.HookFromAddress<RenderDelegate>(renderAddress, OnRender);
            renderHook.Enable();
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "Bone render hook failed, so custom poses will use the framework tick.");
            renderHook = null;
        }

        void logMissing(string name)
            => Log.Warning("Could not find the {Name}, so custom poses will use a fallback update.", name);
    }

    private nint OnRender(nint a1, nint a2, nint a3, int a4)
    {
        Animator.ApplyWorkingPose();
        return renderHook!.Original(a1, a2, a3, a4);
    }

    private unsafe void OnUpdateAnimations(Skeleton* first, float deltaTime)
    {
        updateHook!.Original(first, deltaTime);
        if (renderHook == null)
            Animator.ApplyWorkingPose();
    }

    private static nint ResolveCall(ISigScanner scanner, string signature)
    {
        if (!scanner.TryScanText(signature, out var address) || address == nint.Zero)
            return nint.Zero;

        unsafe
        {
            var ptr = (byte*)address;
            if (*ptr != 0xE8)
                return address;
            var relative = *(int*)(ptr + 1);
            return address + 5 + relative;
        }
    }
}
