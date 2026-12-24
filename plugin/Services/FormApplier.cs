using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;

namespace Formshift.Services;

internal sealed class FormApplier : IDisposable
{
    private const int MinDrawWaitTicks = 2;
    private const int MaxDrawWaitTicks = 60;
    private const int SettleTicks = 3;

    private readonly IObjectTable objects;
    private readonly IClientState clientState;
    private readonly FormCatalog catalog;
    private readonly Configuration config;
    private readonly IPluginLog log;
    private SavedLook? saved;
    private FormEntry? current;
    private PendingDraw? pending;
    private uint lastTerritory;
    private bool disposed;

    public FormApplier(IObjectTable objects, IClientState clientState, FormCatalog catalog, Configuration config, IPluginLog log)
    {
        this.objects = objects;
        this.clientState = clientState;
        this.catalog = catalog;
        this.config = config;
        this.log = log;
        lastTerritory = clientState.TerritoryType;
        clientState.TerritoryChanged += OnTerritoryChanged;
    }

    public string Status { get; private set; } = "You are in your own form.";

    public FormEntry? Current => current;

    public bool IsTransformed => current != null;

    public unsafe bool Transform(FormEntry entry)
    {
        var character = LocalCharacter();
        if (character == null)
        {
            Status = "Log into a character before transforming.";
            return false;
        }

        try
        {
            saved ??= Capture(character);
            current = entry;
            log.Information("Captured original look race {Race} sex {Sex} tribe {Tribe} before {Name}.", saved.Customize.Race, saved.Customize.Sex, saved.Customize.Tribe, entry.Name);

            var liveId = character->ModelContainer.ModelCharaId;
            var targetId = TargetModelCharaId(entry);
            var sameModel = liveId == targetId;
            var drawMismatch = character->IsReadyToDraw() && !FormLooksApplied(character, entry);
            if (sameModel || (saved != null && liveId != saved.ModelCharaId && drawMismatch))
            {
                RestoreModelIds(character, saved);
                BeginRedraw(character, applyForm: true, revertFirst: true);
                Status = $"Changing into {entry.Name}.";
                return true;
            }

            ApplyForm(character, entry);
            BeginRedraw(character, applyForm: true, revertFirst: false);
            Status = $"Changing into {entry.Name}.";
            return true;
        }
        catch (Exception exception)
        {
            log.Error(exception, "Could not transform into {Name}.", entry.Name);
            Status = "That form could not be applied. See /xllog for the error.";
            return false;
        }
    }

    public unsafe bool Revert()
    {
        var character = LocalCharacter();
        current = null;
        if (character == null)
        {
            saved = null;
            Status = "You are in your own form.";
            return true;
        }

        try
        {
            if (saved == null)
            {
                if (character->ModelContainer.ModelCharaId == 0)
                {
                    Status = "You are in your own form.";
                    return true;
                }

                character->ModelContainer.ModelCharaId = 0;
                character->ModelContainer.ModelCharaId_2 = -1;
                character->ModelContainer.ModelSkeletonId = 0;
                character->ModelContainer.ModelSkeletonId_2 = 0;
                character->GameObject.Scale = 1f;
                BeginRedraw(character, applyForm: false, revertFirst: false);
                Status = "Changing back to your own form.";
                return true;
            }

            RestoreForRedraw(character, saved);
            BeginRedraw(character, applyForm: false, revertFirst: false);
            Status = "Changing back to your own form.";
            return true;
        }
        catch (Exception exception)
        {
            log.Error(exception, "Could not revert the form.");
            Status = "Your own form could not be restored. See /xllog for the error.";
            return false;
        }
    }

    public unsafe void Tick()
    {
        if (disposed)
            return;

        var character = LocalCharacter();
        if (character == null)
            return;

        if (pending != null)
        {
            FinishRedraw(character);
            return;
        }

        if (current == null)
            return;

        if (NeedsReapply(character))
        {
            Transform(current);
            return;
        }

        ApplyScale(character);
    }

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        clientState.TerritoryChanged -= OnTerritoryChanged;
        try
        {
            RestoreOnUnload();
        }
        catch (Exception exception)
        {
            log.Warning(exception, "Could not revert the form while unloading.");
        }
    }

    private void OnTerritoryChanged(uint territory)
    {
        lastTerritory = territory;
        if (current != null)
            Status = $"Changing into {current.Name} after the zone change.";
    }

    private unsafe Character* LocalCharacter()
    {
        var player = objects.LocalPlayer;
        return player == null || player.Address == 0 ? null : (Character*)player.Address;
    }

    private unsafe void BeginRedraw(Character* character, bool applyForm, bool revertFirst)
    {
        character->GameObject.DisableDraw();
        pending = new PendingDraw(applyForm, revertFirst);
    }

    private unsafe void FinishRedraw(Character* character)
    {
        if (pending == null)
            return;

        pending.WaitTicks++;
        if (pending.Phase == 0)
        {
            if (pending.WaitTicks < MinDrawWaitTicks)
                return;
            if (!character->IsReadyToDraw() && pending.WaitTicks < MaxDrawWaitTicks)
                return;

            character->GameObject.EnableDraw();
            pending.Phase = 1;
            pending.WaitTicks = 0;
            return;
        }

        character->SetReadyToDraw();
        if (pending.RevertFirst)
        {
            if (pending.WaitTicks < SettleTicks)
                return;
            if (!character->IsReadyToDraw() && pending.WaitTicks < MaxDrawWaitTicks)
                return;
            if (current == null)
            {
                pending = null;
                return;
            }

            ApplyForm(character, current);
            log.Information("Applied form {Name} ModelChara {ModelCharaId} after restoring the original model. Character now {CurrentId}.", current.Name, current.ModelCharaId, character->ModelContainer.ModelCharaId);
            pending.RevertFirst = false;
            pending.Phase = 0;
            pending.WaitTicks = 0;
            character->GameObject.DisableDraw();
            return;
        }

        if (!character->IsReadyToDraw() && pending.WaitTicks < MaxDrawWaitTicks)
            return;

        if (pending.ApplyForm && current != null && !FormLooksApplied(character, current) && pending.Retries < 2 && saved != null)
        {
            pending.Retries++;
            log.Warning("Form {Name} did not take. Retry {Retry}. {Draw}", current.Name, pending.Retries, DescribeDraw(character));
            RestoreModelIds(character, saved);
            pending.RevertFirst = true;
            pending.Phase = 0;
            pending.WaitTicks = 0;
            character->GameObject.DisableDraw();
            return;
        }

        ApplyScale(character);
        if (pending.ApplyForm && current != null)
        {
            log.Information("Form {Name} draw result: {Draw}", current.Name, DescribeDraw(character));
            Status = FormLooksApplied(character, current)
                ? $"You are now {current.Name}. Other players still see your real character."
                : $"Tried {current.Name}, but the model did not change. {DescribeDraw(character)}";
        }
        else
        {
            if (saved != null)
            {
                ApplySavedLook(character, saved);
                if (!LookMatches(character, saved) && pending.Retries < 2)
                {
                    pending.Retries++;
                    log.Warning("Revert look did not take. Retry {Retry}. Live race {Race} sex {Sex}. {Draw}", pending.Retries, character->DrawData.CustomizeData.Race, character->DrawData.CustomizeData.Sex, DescribeDraw(character));
                    RestoreForRedraw(character, saved);
                    pending.Phase = 0;
                    pending.WaitTicks = 0;
                    character->GameObject.DisableDraw();
                    return;
                }

                log.Information("Reverted to race {Race} sex {Sex} tribe {Tribe}. {Draw}", character->DrawData.CustomizeData.Race, character->DrawData.CustomizeData.Sex, character->DrawData.CustomizeData.Tribe, DescribeDraw(character));
            }

            saved = null;
            Status = "You are in your own form.";
        }

        pending = null;
    }

    private unsafe bool NeedsReapply(Character* character)
    {
        if (current == null)
            return false;

        if (clientState.TerritoryType != lastTerritory)
        {
            lastTerritory = clientState.TerritoryType;
            return true;
        }

        if (current.Family == ModelFamily.Human)
            return character->ModelContainer.ModelCharaId != 0 && current.ModelCharaId == 0;

        return character->ModelContainer.ModelCharaId != (int)current.ModelCharaId;
    }

    private static int TargetModelCharaId(FormEntry entry)
        => entry.Family == ModelFamily.Human ? 0 : (int)entry.ModelCharaId;

    private static unsafe string DescribeDraw(Character* character)
    {
        var draw = character->GameObject.DrawObject;
        if (draw == null)
            return $"ModelChara {character->ModelContainer.ModelCharaId}, no draw object.";
        if (draw->GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase)
            return $"ModelChara {character->ModelContainer.ModelCharaId}, draw type {draw->GetObjectType()}.";
        return $"ModelChara {character->ModelContainer.ModelCharaId}, model type {((CharacterBase*)draw)->GetModelType()}.";
    }

    private static unsafe bool FormLooksApplied(Character* character, FormEntry form)
    {
        var draw = character->GameObject.DrawObject;
        if (draw == null || draw->GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase)
            return false;

        var modelType = ((CharacterBase*)draw)->GetModelType();
        return form.Family switch
        {
            ModelFamily.Monster => modelType == CharacterBase.ModelType.Monster,
            ModelFamily.Demihuman => modelType == CharacterBase.ModelType.DemiHuman,
            _ => modelType == CharacterBase.ModelType.Human,
        };
    }

    private unsafe void ApplyForm(Character* character, FormEntry entry)
    {
        if (entry.Family == ModelFamily.Human)
        {
            ApplyHuman(character, entry);
            return;
        }

        character->ModelContainer.ModelCharaId = (int)entry.ModelCharaId;
        character->ModelContainer.ModelCharaId_2 = -1;
        character->ModelContainer.ModelSkeletonId = 0;
        character->ModelContainer.ModelSkeletonId_2 = 0;
        character->DrawData.HideWeapons(true);

        if (entry.Family == ModelFamily.Demihuman)
            ApplyGear(character, catalog.DemiGearFor(entry));
    }

    private unsafe void ApplyHuman(Character* character, FormEntry entry)
    {
        character->ModelContainer.ModelCharaId = 0;
        character->ModelContainer.ModelCharaId_2 = -1;

        var look = catalog.HumanLookFor(entry);
        if (look == null)
            return;

        fixed (byte* bytes = look.Customize)
        {
            var custom = *(CustomizeData*)bytes;
            character->DrawData.CustomizeData.Normalize(&custom);
            character->DrawData.CustomizeData = custom;
        }

        ApplyGear(character, look.Gear);
        var main = look.MainHand.ToModel();
        var off = look.OffHand.ToModel();
        character->DrawData.LoadWeapon(DrawDataContainer.WeaponSlot.MainHand, main, 1, 0, 0, 0, false);
        character->DrawData.LoadWeapon(DrawDataContainer.WeaponSlot.OffHand, off, 1, 0, 0, 0, false);
        character->DrawData.HideWeapons(false);
    }

    private static unsafe void ApplyGear(Character* character, GearPiece[] gear)
    {
        for (var slot = 0; slot < gear.Length && slot < 10; slot++)
        {
            var model = gear[slot].ToModel();
            character->DrawData.LoadEquipment((DrawDataContainer.EquipmentSlot)slot, &model, true);
        }
    }

    private unsafe void ApplyScale(Character* character)
    {
        if (current == null)
            return;

        var scale = config.UseNativeScale ? current.NativeScale : config.CustomScale;
        if (scale <= 0.05f)
            scale = 0.05f;
        character->GameObject.Scale = scale;
    }

    private static unsafe SavedLook Capture(Character* character)
    {
        var gear = new EquipmentModelId[10];
        var source = character->DrawData.EquipmentModelIds;
        for (var i = 0; i < gear.Length && i < source.Length; i++)
            gear[i] = source[i];

        var weapons = character->DrawData.WeaponData;
        var modelCharaId = character->ModelContainer.ModelCharaId;
        var skeletonId = character->ModelContainer.ModelSkeletonId;
        if (modelCharaId != 0)
        {
            modelCharaId = 0;
            skeletonId = 0;
        }

        return new SavedLook
        {
            ModelCharaId = modelCharaId,
            ModelSkeletonId = skeletonId,
            ModelCharaId2 = character->ModelContainer.ModelCharaId_2,
            ModelSkeletonId2 = character->ModelContainer.ModelSkeletonId_2,
            Scale = character->GameObject.Scale,
            Sex = character->GameObject.Sex,
            HatHidden = character->DrawData.IsHatHidden,
            Customize = character->DrawData.CustomizeData,
            Gear = gear,
            MainHand = weapons.Length > 0 ? weapons[0].ModelId : default,
            OffHand = weapons.Length > 1 ? weapons[1].ModelId : default,
        };
    }

    private static unsafe void RestoreModelIds(Character* character, SavedLook look)
    {
        character->ModelContainer.ModelCharaId = look.ModelCharaId;
        character->ModelContainer.ModelSkeletonId = look.ModelSkeletonId;
        character->ModelContainer.ModelCharaId_2 = look.ModelCharaId2;
        character->ModelContainer.ModelSkeletonId_2 = look.ModelSkeletonId2;
    }

    private static unsafe void RestoreForRedraw(Character* character, SavedLook look)
    {
        RestoreModelIds(character, look);
        character->GameObject.Sex = look.Customize.Sex;
        character->DrawData.CustomizeData = look.Customize;
        character->GameObject.Scale = look.Scale <= 0f ? 1f : look.Scale;
    }

    private static unsafe void ApplySavedLook(Character* character, SavedLook look)
    {
        RestoreForRedraw(character, look);
        for (var slot = 0; slot < look.Gear.Length; slot++)
        {
            var model = look.Gear[slot];
            character->DrawData.LoadEquipment((DrawDataContainer.EquipmentSlot)slot, &model, true);
        }

        character->DrawData.LoadWeapon(DrawDataContainer.WeaponSlot.MainHand, look.MainHand, 1, 0, 0, 0, false);
        character->DrawData.LoadWeapon(DrawDataContainer.WeaponSlot.OffHand, look.OffHand, 1, 0, 0, 0, false);
        character->DrawData.HideWeapons(false);
        character->DrawData.IsHatHidden = look.HatHidden;
        character->GameObject.Sex = look.Sex;
        character->DrawData.CustomizeData = look.Customize;
    }

    private static unsafe bool LookMatches(Character* character, SavedLook look)
    {
        if (character->ModelContainer.ModelCharaId != 0)
            return false;

        var live = character->DrawData.CustomizeData;
        if (live.Race != look.Customize.Race || live.Sex != look.Customize.Sex || live.Tribe != look.Customize.Tribe)
            return false;

        var draw = character->GameObject.DrawObject;
        if (draw == null || draw->GetObjectType() != FFXIVClientStructs.FFXIV.Client.Graphics.Scene.ObjectType.CharacterBase)
            return false;
        if (((CharacterBase*)draw)->GetModelType() != CharacterBase.ModelType.Human)
            return false;

        var human = (Human*)draw;
        return human->Customize.Race == look.Customize.Race && human->Customize.Sex == look.Customize.Sex && human->Customize.Tribe == look.Customize.Tribe;
    }

    private unsafe void RestoreOnUnload()
    {
        var character = LocalCharacter();
        current = null;
        pending = null;
        if (character == null)
        {
            saved = null;
            return;
        }

        if (saved != null)
            ApplySavedLook(character, saved);
        else if (character->ModelContainer.ModelCharaId != 0)
        {
            character->ModelContainer.ModelCharaId = 0;
            character->ModelContainer.ModelCharaId_2 = -1;
            character->GameObject.Scale = 1f;
        }

        character->GameObject.EnableDraw();
        saved = null;
    }

    private sealed class SavedLook
    {
        public int ModelCharaId;
        public int ModelSkeletonId;
        public int ModelCharaId2;
        public int ModelSkeletonId2;
        public float Scale;
        public byte Sex;
        public bool HatHidden;
        public CustomizeData Customize;
        public EquipmentModelId[] Gear = [];
        public WeaponModelId MainHand;
        public WeaponModelId OffHand;
    }

    private sealed class PendingDraw(bool applyForm, bool revertFirst)
    {
        public bool ApplyForm { get; } = applyForm;
        public bool RevertFirst { get; set; } = revertFirst;
        public int Phase { get; set; }
        public int WaitTicks { get; set; }
        public int Retries { get; set; }
    }
}
