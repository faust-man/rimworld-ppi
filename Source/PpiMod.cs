using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using RimWorld;
using UnityEngine;
using Verse;

namespace PersonaPsycastInfusion
{
    public sealed class PpiMod : Mod
    {
        private static readonly HashSet<string> DefaultWeapons = new HashSet<string>(StringComparer.Ordinal)
        {
            "MeleeWeapon_MonoSword", "MeleeWeapon_Zeushammer", "MeleeWeapon_PlasmaSword",
            "MeleeWeapon_PsyfocusStaff", "VFEE_MeleeWeapon_Toxblade",
            "CAT_MonoGreatsword", "CAT_MonoBastardSword", "CAT_MonoBusterSword",
            "CAT_MonoWarSpear", "CAT_MonoGlaive", "CAT_MonoWhipClaw",
            "CAT_MonoOdachi", "CAT_MonoChargeLance",
            "CAT_ToxRapier", "CAT_ToxCurvedBlade", "CAT_ToxGauntlet", "CAT_ToxTriblade",
            "CAT_ToxScythe", "CAT_AcidScythe", "CAT_Fletcher_Crossbow",
            "CAT_PlasmaAxe", "CAT_PlasmaHalberd", "CAT_PlasmaKhopesh", "CAT_PlasmaScythe",
            "CAT_PlasmaTwinBlades", "CAT_PlasmaCleaver", "CAT_PlasmaGreatsword", "CAT_PlasmaSaw",
            "CAT_ZeusKanabo", "CAT_ZeusQuarterstaff", "CAT_ZeusNunchucks", "CAT_ZeusJian",
            "CAT_ZeusTome", "CAT_ZeusBaton", "CAT_ZeusGreathammer", "CAT_ZeusStandard"
        };

        private static readonly FieldInfo[] GameplayFields = typeof(InfusionSettings)
            .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Where(field => field.FieldType == typeof(bool) || field.FieldType == typeof(int) || field.FieldType == typeof(float))
            .ToArray();

        private static PpiUserSettings settings;
        private readonly Dictionary<string, string> input = new Dictionary<string, string>();
        private Vector2 scroll;
        private string query = "";
        private int selectedTab;
        private bool onlyBlocked;
        private bool onlyAllowedWeapons = true;
        private string weaponQuery = "";

        public PpiMod(ModContentPack content) : base(content)
        {
            settings = GetSettings<PpiUserSettings>();
            LongEventHandler.ExecuteWhenFinished(ApplyGameplay);
        }

        internal static bool IsBlocked(Def def) => settings?.Blocked.Contains(VpeCatalog.SaveId(def)) == true;
        internal static bool AllowsOrdinaryWeapon(string id) =>
            settings != null && settings.WeaponOverrides.TryGetValue(id, out var allowed)
                ? allowed : DefaultWeapons.Contains(id);

        public override string SettingsCategory() => "Persona Psycast Infusion";

        public override void DoSettingsWindowContents(Rect rect)
        {
            float tabWidth = rect.width / 3;
            DrawTab(rect.x, rect.y, tabWidth, 0, "PPI_SettingsPsycasts");
            DrawTab(rect.x + tabWidth, rect.y, tabWidth, 1, "PPI_SettingsGameplay");
            DrawTab(rect.x + 2 * tabWidth, rect.y, tabWidth, 2, "PPI_SettingsWeapons");
            var content = new Rect(rect.x, rect.y + 42, rect.width, Mathf.Max(0, rect.height - 42));
            switch (selectedTab)
            {
                case 1: DrawGameplay(content); break;
                case 2: DrawWeapons(content); break;
                default: DrawPsycasts(content); break;
            }
        }

        private void DrawTab(float x, float y, float width, int index, string label)
        {
            if (!Widgets.ButtonText(new Rect(x, y, width - 4, 32), label.Translate()) || selectedTab == index) return;
            selectedTab = index;
            scroll = Vector2.zero;
        }

        private void DrawWeapons(Rect rect)
        {
            Widgets.Label(new Rect(rect.x, rect.y, rect.width, 48), "PPI_SettingsWeaponsHelp".Translate());
            var search = new Rect(rect.x, rect.y + 50, rect.width * 0.6f, 27);
            weaponQuery = Widgets.TextField(search, weaponQuery);
            Widgets.CheckboxLabeled(new Rect(search.xMax + 8, search.y, rect.width - search.width - 8, 27),
                "PPI_SettingsOnlyAllowedWeapons".Translate(), ref onlyAllowedWeapons);

            var definitions = DefDatabase<ThingDef>.AllDefsListForReading
                .Where(def => def.IsWeapon && typeof(ThingWithComps).IsAssignableFrom(def.thingClass)
                    && !def.HasComp(typeof(CompBladelinkWeapon)))
                .ToDictionary(def => def.defName);
            var ids = definitions.Keys.Concat(settings.WeaponOverrides.Keys).Distinct()
                .Where(id => !onlyAllowedWeapons || AllowsOrdinaryWeapon(id))
                .Where(id => id.IndexOf(weaponQuery, StringComparison.OrdinalIgnoreCase) >= 0
                    || definitions.TryGetValue(id, out var def) && def.LabelCap.RawText.IndexOf(weaponQuery, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(id => definitions.TryGetValue(id, out var def) ? def.LabelCap.RawText : id).ToList();
            var outer = new Rect(rect.x, rect.y + 84, rect.width, Mathf.Max(0, rect.height - 84));
            var view = new Rect(0, 0, Mathf.Max(0, outer.width - 20), ids.Count * 32);
            Widgets.BeginScrollView(outer, ref scroll, view);
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                bool before = AllowsOrdinaryWeapon(id);
                bool allowed = before;
                string label = definitions.TryGetValue(id, out var definition)
                    ? definition.LabelCap + " (" + id + ")" : id;
                Widgets.CheckboxLabeled(new Rect(0, i * 32, view.width, 30), label, ref allowed);
                if (allowed == before) continue;
                if (allowed == DefaultWeapons.Contains(id)) settings.WeaponOverrides.Remove(id);
                else settings.WeaponOverrides[id] = allowed;
            }
            Widgets.EndScrollView();
        }

        private void DrawPsycasts(Rect rect)
        {
            Widgets.Label(new Rect(rect.x, rect.y, rect.width, 44), "PPI_SettingsBlockHelp".Translate());
            var search = new Rect(rect.x, rect.y + 47, rect.width * 0.60f, 27);
            query = Widgets.TextField(search, query);
            TooltipHandler.TipRegion(search, "PPI_Search".Translate());
            Widgets.CheckboxLabeled(new Rect(search.xMax + 8, search.y, rect.width - search.width - 8, 27),
                "PPI_SettingsOnlyBlocked".Translate(), ref onlyBlocked);
            if (Widgets.ButtonText(new Rect(rect.x, rect.y + 79, rect.width, 28), "PPI_SettingsClearBlocked".Translate()))
                settings.Blocked.Clear();

            var definitions = DefDatabase<AbilityDef>.AllDefsListForReading
                .Where(def => def.IsPsycast && !VpeCatalog.ReplacesRoyalty(def)).Cast<Def>()
                .Concat(VpeCatalog.Entries.Select(entry => entry.Definition))
                .ToDictionary(VpeCatalog.SaveId);
            var ids = definitions.Keys.Concat(settings.Blocked).Distinct().Where(id => !onlyBlocked || settings.Blocked.Contains(id))
                .Where(id => id.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                    || definitions.TryGetValue(id, out var def) && def.LabelCap.RawText.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(id => definitions.TryGetValue(id, out var def) ? def.LabelCap.RawText : id).ToList();
            var outer = new Rect(rect.x, rect.y + 114, rect.width, Mathf.Max(0, rect.height - 114));
            var view = new Rect(0, 0, Mathf.Max(0, outer.width - 20), ids.Count * 32);
            Widgets.BeginScrollView(outer, ref scroll, view);
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                bool blocked = settings.Blocked.Contains(id);
                bool before = blocked;
                string label = definitions.TryGetValue(id, out var definition)
                    ? definition.LabelCap + " (" + id + ")" : id;
                var row = new Rect(0, i * 32, view.width, 30);
                Widgets.CheckboxLabeled(row, label, ref blocked);
                if (definition != null && !InfusionRules.HasCastAdapter(definition))
                    TooltipHandler.TipRegion(row, "PPI_UnsupportedAbility".Translate());
                if (blocked != before)
                {
                    if (blocked) settings.Blocked.Add(id);
                    else settings.Blocked.Remove(id);
                }
            }
            Widgets.EndScrollView();
        }

        private void DrawGameplay(Rect outer)
        {
            var view = new Rect(0, 0, Mathf.Max(0, outer.width - 20), GameplayFields.Length * 32);
            var gameplay = InfusionRules.Settings;
            Widgets.BeginScrollView(outer, ref scroll, view);
            for (int i = 0; i < GameplayFields.Length; i++)
            {
                var field = GameplayFields[i];
                var row = new Rect(0, i * 32, view.width, 28);
                string label = field.Name;
                if (field.FieldType == typeof(bool))
                {
                    var value = (bool)field.GetValue(gameplay);
                    bool before = value;
                    Widgets.CheckboxLabeled(row, label, ref value);
                    if (value != before) SetValue(field, value);
                    continue;
                }
                float split = row.width * 0.67f;
                Widgets.Label(new Rect(row.x, row.y, split, row.height), label);
                if (!input.TryGetValue(field.Name, out var previous))
                    previous = Convert.ToString(field.GetValue(gameplay), CultureInfo.InvariantCulture);
                string edited = Widgets.TextField(new Rect(row.x + split, row.y, row.width - split, row.height), previous);
                if (edited == previous) continue;
                input[field.Name] = edited;
                if (TryParse(field.FieldType, edited, out var parsed)) SetValue(field, parsed);
            }
            Widgets.EndScrollView();
        }

        private static void SetValue(FieldInfo field, object value)
        {
            field.SetValue(InfusionRules.Settings, value);
            settings.Gameplay[field.Name] = Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static void ApplyGameplay()
        {
            if (settings.Gameplay.Remove("minimumIntellectual", out var previousMinimum)
                && !settings.Gameplay.ContainsKey(nameof(InfusionSettings.minimumCrafting)))
                settings.Gameplay[nameof(InfusionSettings.minimumCrafting)] = previousMinimum;
            foreach (var field in GameplayFields)
                if (settings.Gameplay.TryGetValue(field.Name, out var text) && TryParse(field.FieldType, text, out var value))
                    field.SetValue(InfusionRules.Settings, value);
        }

        private static bool TryParse(Type type, string text, out object value)
        {
            if (type == typeof(bool) && bool.TryParse(text, out var flag)) { value = flag; return true; }
            if (type == typeof(int) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer))
            { value = integer; return integer >= 0; }
            if (type == typeof(float) && float.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            { value = number; return number >= 0 && !float.IsInfinity(number); }
            value = null;
            return false;
        }
    }

    public sealed class PpiUserSettings : ModSettings
    {
        internal HashSet<string> Blocked = new HashSet<string>(StringComparer.Ordinal);
        internal Dictionary<string, string> Gameplay = new Dictionary<string, string>();
        internal Dictionary<string, bool> WeaponOverrides = new Dictionary<string, bool>(StringComparer.Ordinal);
        private List<string> keys;
        private List<string> values;
        private List<string> weaponKeys;
        private List<bool> weaponValues;

        public override void ExposeData()
        {
            Scribe_Collections.Look(ref Blocked, "blockedPsycasts", LookMode.Value);
            Scribe_Collections.Look(ref Gameplay, "gameplay", LookMode.Value, LookMode.Value, ref keys, ref values);
            Scribe_Collections.Look(ref WeaponOverrides, "weaponOverrides", LookMode.Value, LookMode.Value, ref weaponKeys, ref weaponValues);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                Blocked ??= new HashSet<string>(StringComparer.Ordinal);
                Gameplay ??= new Dictionary<string, string>();
                WeaponOverrides ??= new Dictionary<string, bool>(StringComparer.Ordinal);
            }
        }
    }
}
