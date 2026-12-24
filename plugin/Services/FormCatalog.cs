using Dalamud.Plugin.Services;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using CompanionRow = Lumina.Excel.Sheets.Companion;

namespace Formshift.Services;

internal sealed class FormCatalog
{
    private readonly IDataManager data;
    private readonly IPluginLog log;
    private readonly List<FormEntry> entries = [];
    private readonly Dictionary<string, FormEntry> byKey = [];
    private readonly Dictionary<string, HumanLook> humanLooks = [];
    private readonly Dictionary<string, GearPiece[]> demiGear = [];
    private readonly List<AnimationEntry> commonAnimations = [];
    private readonly Dictionary<ushort, List<AnimationEntry>> specialsByModel = [];
    private bool loaded;

    public FormCatalog(IDataManager data, IPluginLog log)
    {
        this.data = data;
        this.log = log;
    }

    public IReadOnlyList<FormEntry> Entries
    {
        get
        {
            EnsureLoaded();
            return entries;
        }
    }

    public string Status { get; private set; } = "The form list has not been loaded yet.";

    public void EnsureLoaded()
    {
        if (loaded)
            return;

        loaded = true;
        try
        {
            LoadMinions();
            LoadEnemies();
            LoadNpcs();
            LoadMounts();
            AssignIcons();
            LoadAnimations();
            entries.Sort((left, right) =>
            {
                var kind = left.Kind.CompareTo(right.Kind);
                return kind != 0 ? kind : string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase);
            });
            Status = $"{entries.Count} forms loaded.";
        }
        catch (Exception exception)
        {
            log.Error(exception, "Could not load the form list.");
            Status = "The form list could not be loaded. See /xllog for the error.";
        }
    }

    public FormEntry? Find(string key)
    {
        EnsureLoaded();
        return byKey.GetValueOrDefault(key);
    }

    public HumanLook? HumanLookFor(FormEntry entry)
    {
        EnsureLoaded();
        return humanLooks.GetValueOrDefault(entry.Key);
    }

    public GearPiece[] DemiGearFor(FormEntry entry)
    {
        EnsureLoaded();
        return demiGear.GetValueOrDefault(entry.Key) ?? [];
    }

    public IReadOnlyList<AnimationEntry> AnimationsFor(FormEntry? entry)
    {
        EnsureLoaded();
        if (entry == null)
            return commonAnimations;

        if (!specialsByModel.TryGetValue(entry.ModelId, out var specials) || specials.Count == 0)
            return commonAnimations;

        var combined = new List<AnimationEntry>(commonAnimations.Count + specials.Count);
        combined.AddRange(commonAnimations);
        combined.AddRange(specials);
        return combined;
    }

    public List<FormEntry> Search(string query, FormKind? kind, bool favoritesOnly, IReadOnlyCollection<string> favorites, int limit)
    {
        EnsureLoaded();
        var needle = query.Trim();
        var results = new List<FormEntry>();
        foreach (var entry in entries)
        {
            if (kind != null && entry.Kind != kind)
                continue;
            if (favoritesOnly && !favorites.Contains(entry.Key))
                continue;
            if (needle.Length > 0 && entry.SearchText.IndexOf(needle, StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            results.Add(entry);
            if (results.Count >= limit)
                break;
        }

        return results;
    }

    private void LoadMinions()
    {
        foreach (var row in Sheet<CompanionRow>())
        {
            var name = Clean(row.Singular.ToString());
            if (name.Length == 0 || !row.Model.IsValid)
                continue;

            var entry = MakeModelEntry(
                $"minion:{row.RowId}",
                FormKind.Minion,
                row.RowId,
                name,
                row.Model.Value,
                row.Scale <= 0 ? 1f : row.Scale / 100f);
            entry.IconId = row.Icon;
            Add(entry);
        }
    }

    private void LoadEnemies()
    {
        var bases = Sheet<BNpcBase>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var nameRow in Sheet<BNpcName>())
        {
            var name = Clean(nameRow.Singular.ToString());
            if (name.Length == 0 || !bases.TryGetRow(nameRow.RowId, out var bnpc) || !bnpc.ModelChara.IsValid)
                continue;

            var model = bnpc.ModelChara.Value;
            var dedupe = $"{name}|{model.RowId}|{bnpc.Scale:0.###}";
            if (!seen.Add(dedupe))
                continue;

            var entry = MakeModelEntry(
                $"enemy:{nameRow.RowId}",
                FormKind.Enemy,
                nameRow.RowId,
                name,
                model,
                bnpc.Scale <= 0f ? 1f : bnpc.Scale);
            Add(entry);

            if (entry.Family == ModelFamily.Demihuman)
                demiGear[entry.Key] = ReadNpcEquip(bnpc.NpcEquip.RowId);
            else if (entry.Family == ModelFamily.Human && bnpc.BNpcCustomize.IsValid)
                humanLooks[entry.Key] = HumanFromBattle(bnpc, ReadNpcEquip(bnpc.NpcEquip.RowId));
        }
    }

    private void LoadNpcs()
    {
        var bases = Sheet<ENpcBase>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var resident in Sheet<ENpcResident>())
        {
            var name = Clean(resident.Singular.ToString());
            if (name.Length == 0 || !bases.TryGetRow(resident.RowId, out var enpc))
                continue;

            var family = FamilyOf(enpc);
            var modelId = enpc.ModelChara.IsValid ? enpc.ModelChara.Value.Model : (ushort)0;
            var modelCharaId = enpc.ModelChara.RowId;
            var gear = ReadNpcGear(enpc);
            var dedupe = $"{name}|{modelCharaId}|{enpc.Race.RowId}|{enpc.Gender}|{gear.Body.Id}|{gear.Head.Id}|{enpc.Face}";
            if (!seen.Add(dedupe))
                continue;

            var entry = new FormEntry
            {
                Key = $"npc:{resident.RowId}",
                Kind = FormKind.Npc,
                SourceId = resident.RowId,
                Name = name,
                ModelCharaId = modelCharaId,
                Family = family,
                ModelId = modelId,
                NativeScale = enpc.Scale <= 0f ? 1f : enpc.Scale,
                Detail = family == ModelFamily.Human
                    ? $"Race {enpc.Race.RowId}, face {enpc.Face}"
                    : $"Model {modelCharaId}",
                SearchText = $"{name} npc {resident.RowId} {modelCharaId} {modelId}",
            };
            Add(entry);

            if (family == ModelFamily.Human)
                humanLooks[entry.Key] = HumanFromNpc(enpc, gear);
            else if (family == ModelFamily.Demihuman)
                demiGear[entry.Key] = gear.Slots;
        }
    }

    private void LoadMounts()
    {
        foreach (var row in Sheet<Mount>())
        {
            var name = Clean(row.Singular.ToString());
            if (name.Length == 0 || !row.ModelChara.IsValid)
                continue;

            var entry = MakeModelEntry(
                $"mount:{row.RowId}",
                FormKind.Mount,
                row.RowId,
                name,
                row.ModelChara.Value,
                1f);
            entry.IconId = row.Icon;
            Add(entry);
        }
    }

    private void LoadAnimations()
    {
        var wanted = new HashSet<ushort> { 3, 4, 5, 6, 13, 22, 34, 41 };
        foreach (var row in Sheet<ActionTimeline>())
        {
            var key = Clean(row.Key.ToString());
            if (key.Length == 0)
                continue;

            var entry = new AnimationEntry
            {
                Id = (ushort)row.RowId,
                Name = key,
                Loop = row.IsLoop,
            };

            if (wanted.Contains(entry.Id) || key is "normal/idle" or "normal/walk" or "normal/run" or "battle/idle")
                commonAnimations.Add(entry);

            var modelId = ModelIdFromKey(key);
            if (modelId == 0)
                continue;

            if (!specialsByModel.TryGetValue(modelId, out var list))
            {
                list = [];
                specialsByModel[modelId] = list;
            }

            list.Add(entry);
        }

        if (commonAnimations.Count == 0)
        {
            commonAnimations.Add(new AnimationEntry { Id = 3, Name = "normal/idle", Loop = true });
            commonAnimations.Add(new AnimationEntry { Id = 13, Name = "normal/walk", Loop = true });
            commonAnimations.Add(new AnimationEntry { Id = 22, Name = "normal/run", Loop = true });
        }
    }

    private void AssignIcons()
    {
        var byModel = new Dictionary<uint, uint>();
        foreach (var row in Sheet<CompanionRow>())
        {
            if (row.Icon != 0 && row.Model.IsValid)
                byModel.TryAdd(row.Model.RowId, row.Icon);
        }

        foreach (var row in Sheet<Mount>())
        {
            if (row.Icon != 0 && row.ModelChara.IsValid)
                byModel.TryAdd(row.ModelChara.RowId, row.Icon);
        }

        var bases = Sheet<BNpcBase>();
        foreach (var row in Sheet<MonsterNoteTarget>())
        {
            if (row.Icon == 0 || !row.BNpcName.IsValid)
                continue;
            if (!bases.TryGetRow(row.BNpcName.RowId, out var bnpc) || !bnpc.ModelChara.IsValid)
                continue;
            byModel.TryAdd(bnpc.ModelChara.RowId, (uint)row.Icon);
        }

        foreach (var entry in entries)
        {
            if (entry.IconId != 0 || entry.ModelCharaId == 0)
                continue;
            if (byModel.TryGetValue(entry.ModelCharaId, out var icon))
                entry.IconId = icon;
        }
    }

    private FormEntry MakeModelEntry(string key, FormKind kind, uint sourceId, string name, ModelChara model, float scale)
    {
        var family = FamilyFromType(model.Type);
        return new FormEntry
        {
            Key = key,
            Kind = kind,
            SourceId = sourceId,
            Name = name,
            ModelCharaId = model.RowId,
            Family = family,
            ModelId = model.Model,
            NativeScale = scale,
            Detail = $"Model {model.RowId} / {Prefix(family)}{model.Model:D4}",
            SearchText = $"{name} {kind} {sourceId} {model.RowId} {model.Model} {Prefix(family)}{model.Model:D4}",
        };
    }

    private void Add(FormEntry entry)
    {
        entries.Add(entry);
        byKey[entry.Key] = entry;
    }

    private ExcelSheet<T> Sheet<T>() where T : struct, IExcelRow<T>
        => data.GetExcelSheet<T>() ?? throw new InvalidOperationException($"The {typeof(T).Name} sheet is missing.");

    private static ModelFamily FamilyOf(ENpcBase enpc)
    {
        if (enpc.ModelChara.RowId == 0 || !enpc.ModelChara.IsValid)
            return ModelFamily.Human;
        return FamilyFromType(enpc.ModelChara.Value.Type);
    }

    private static ModelFamily FamilyFromType(byte type) => type switch
    {
        2 => ModelFamily.Demihuman,
        3 => ModelFamily.Monster,
        _ => ModelFamily.Human,
    };

    private static string Prefix(ModelFamily family) => family switch
    {
        ModelFamily.Demihuman => "d",
        ModelFamily.Monster => "m",
        _ => "c",
    };

    private static string Clean(string value) => value.Trim();

    private static ushort ModelIdFromKey(string key)
    {
        var marker = key.IndexOf("/m", StringComparison.OrdinalIgnoreCase);
        if (marker < 0 || marker + 6 > key.Length)
            return 0;
        return ushort.TryParse(key.AsSpan(marker + 2, 4), out var id) ? id : (ushort)0;
    }

    private GearPiece[] ReadNpcEquip(uint rowId)
    {
        if (rowId == 0 || data.GetExcelSheet<NpcEquip>() is not { } sheet || !sheet.TryGetRow(rowId, out var equip))
            return [];

        return
        [
            GearPiece.FromPacked(equip.ModelHead),
            GearPiece.FromPacked(equip.ModelBody),
            GearPiece.FromPacked(equip.ModelHands),
            GearPiece.FromPacked(equip.ModelLegs),
            GearPiece.FromPacked(equip.ModelFeet),
            GearPiece.FromPacked(equip.ModelEars),
            GearPiece.FromPacked(equip.ModelNeck),
            GearPiece.FromPacked(equip.ModelWrists),
            GearPiece.FromPacked(equip.ModelRightRing),
            GearPiece.FromPacked(equip.ModelLeftRing),
        ];
    }

    private NpcGear ReadNpcGear(ENpcBase enpc)
    {
        var slots = new GearPiece[10];
        var fromBase = new[]
        {
            GearPiece.FromPacked(enpc.ModelHead),
            GearPiece.FromPacked(enpc.ModelBody),
            GearPiece.FromPacked(enpc.ModelHands),
            GearPiece.FromPacked(enpc.ModelLegs),
            GearPiece.FromPacked(enpc.ModelFeet),
            GearPiece.FromPacked(enpc.ModelEars),
            GearPiece.FromPacked(enpc.ModelNeck),
            GearPiece.FromPacked(enpc.ModelWrists),
            GearPiece.FromPacked(enpc.ModelRightRing),
            GearPiece.FromPacked(enpc.ModelLeftRing),
        };

        var fromEquip = ReadNpcEquip(enpc.NpcEquip.RowId);
        for (var i = 0; i < 10; i++)
            slots[i] = !fromBase[i].IsEmpty ? fromBase[i] : i < fromEquip.Length ? fromEquip[i] : default;

        return new NpcGear(slots, WeaponPiece.FromPacked(enpc.ModelMainHand), WeaponPiece.FromPacked(enpc.ModelOffHand));
    }

    private static HumanLook HumanFromNpc(ENpcBase enpc, NpcGear gear)
    {
        var customize = new byte[26];
        customize[0] = (byte)enpc.Race.RowId;
        customize[1] = enpc.Gender;
        customize[2] = enpc.BodyType == 0 ? (byte)1 : enpc.BodyType;
        customize[3] = enpc.Height;
        customize[4] = (byte)enpc.Tribe.RowId;
        customize[5] = enpc.Face;
        customize[6] = enpc.HairStyle;
        customize[7] = (byte)(enpc.HairHighlight << 7);
        customize[8] = enpc.SkinColor;
        customize[9] = enpc.EyeHeterochromia != 0 ? enpc.EyeHeterochromia : enpc.EyeColor;
        customize[10] = enpc.HairColor;
        customize[11] = enpc.HairHighlightColor;
        customize[12] = enpc.FacialFeature;
        customize[13] = enpc.FacialFeatureColor;
        customize[14] = enpc.Eyebrows;
        customize[15] = enpc.EyeColor;
        customize[16] = enpc.EyeShape;
        customize[17] = enpc.Nose;
        customize[18] = enpc.Jaw;
        customize[19] = enpc.Mouth;
        customize[20] = enpc.LipColor;
        customize[21] = enpc.BustOrTone1;
        customize[22] = enpc.ExtraFeature1;
        customize[23] = enpc.ExtraFeature2OrBust;
        customize[24] = enpc.FacePaint;
        customize[25] = enpc.FacePaintColor;
        return new HumanLook
        {
            Customize = customize,
            Gear = gear.Slots,
            MainHand = gear.MainHand,
            OffHand = gear.OffHand,
        };
    }

    private static HumanLook HumanFromBattle(BNpcBase bnpc, GearPiece[] gear)
    {
        var look = bnpc.BNpcCustomize.Value;
        var customize = new byte[26];
        customize[0] = (byte)look.Race.RowId;
        customize[1] = look.Gender;
        customize[2] = look.BodyType == 0 ? (byte)1 : look.BodyType;
        customize[3] = look.Height;
        customize[4] = (byte)look.Tribe.RowId;
        customize[5] = look.Face;
        customize[6] = look.HairStyle;
        customize[7] = (byte)(look.HairHighlight << 7);
        customize[8] = look.SkinColor;
        customize[9] = look.EyeHeterochromia != 0 ? look.EyeHeterochromia : look.EyeColor;
        customize[10] = look.HairColor;
        customize[11] = look.HairHighlightColor;
        customize[12] = look.FacialFeature;
        customize[13] = look.FacialFeatureColor;
        customize[14] = look.Eyebrows;
        customize[15] = look.EyeColor;
        customize[16] = look.EyeShape;
        customize[17] = look.Nose;
        customize[18] = look.Jaw;
        customize[19] = look.Mouth;
        customize[20] = look.LipColor;
        customize[21] = look.BustOrTone1;
        customize[22] = look.ExtraFeature1;
        customize[23] = look.ExtraFeature2OrBust;
        customize[24] = look.FacePaint;
        customize[25] = look.FacePaintColor;
        return new HumanLook { Customize = customize, Gear = gear.Length == 10 ? gear : new GearPiece[10] };
    }

    private readonly record struct NpcGear(GearPiece[] Slots, WeaponPiece MainHand, WeaponPiece OffHand)
    {
        public GearPiece Head => Slots[0];
        public GearPiece Body => Slots[1];
    }
}
