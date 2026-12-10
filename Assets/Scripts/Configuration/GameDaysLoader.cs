using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace MarblesECS
{
    public static class GameDaysLoader
    {
        public static DayCampaignDefinition Load(GameBalance balance, DayBehaviorRegistry behaviors = null, TextAsset source = null)
        {
            source = source != null ? source : Resources.Load<TextAsset>("GameDays");
            if (source == null) throw new ArgumentException("Resources/GameDays.json is missing.");
            return Parse(source.text, balance, behaviors, source.name);
        }

        public static DayCampaignDefinition Parse(string json, GameBalance balance, DayBehaviorRegistry behaviors = null,
            string source = "GameDays.json")
        {
            if (balance == null) throw new ArgumentNullException(nameof(balance));
            behaviors = behaviors ?? new DayBehaviorRegistry();
            try
            {
                if (string.IsNullOrWhiteSpace(json)) throw new ArgumentException("JSON is empty.");
                if (json[0] == '\uFEFF') json = json.Substring(1);
                // Use the existing bounded reader so required fields, JSON types and duplicate keys are checked.
                var input = new ConfigFields(ConfigJson.Parse(json, "JSON"), "sequence");
                int schemaVersion = input.Int("schemaVersion");
                bool dailyLoadouts = schemaVersion == DayCampaignDefinition.CurrentSchemaVersion;
                if (!dailyLoadouts && schemaVersion != DayCampaignDefinition.LegacySchemaVersion)
                    throw new ArgumentException($"schemaVersion: expected {DayCampaignDefinition.CurrentSchemaVersion} or {DayCampaignDefinition.LegacySchemaVersion}.");
                long startingScrip = input.Has("startingCompanyScrip")
                    ? ReadInteger(input, "startingCompanyScrip", 0, CampaignWalletSystem.MaxBalance) : 0;
                string sequenceId = Id(input.String("sequenceId"), "sequenceId");
                var defaultFeatures = ReadProductionFeatures(input, "defaultProductionFeatures");
                var defaultProduction = dailyLoadouts ? ProductionSettings.Daily : ProductionSettings.Inventory;
                if (input.Has("defaultProductionSettings"))
                    defaultProduction = ReadProductionSettings(input.Object("defaultProductionSettings"), defaultProduction);
                var defaultBlood = input.Has("defaultInitialBlood")
                    ? new BloodProgressionDefinition(ReadInitialBlood(input, "defaultInitialBlood", balance.Marble.BloodCapacity),
                        Array.Empty<BloodValueStage>()) : null;
                if (input.Has("defaultBloodProgression"))
                    defaultBlood = ReadBloodProgression(input.Object("defaultBloodProgression"), balance, defaultBlood);
                var marbleTypes = ReadMarbleTypes(input);
                var baseValueAttribute = balance.Content?.Definition(GameAttribute.BALL_BASE_VALUE);
                var devices = balance.Devices.ToDictionary(device => device.Id);
                DeviceUnlockCatalog unlocks = null;
                if (input.Has("deviceUnlocks"))
                {
                    if (!dailyLoadouts || balance.Content == null)
                        throw input.Error("deviceUnlocks (requires schema 3 and GameContent)");
                    unlocks = ReadDeviceUnlocks(input.Object("deviceUnlocks"), balance.Devices, devices);
                }
                var events = ReadIndex(input, "events", "eventId", (entry, id) => ReadEvent(entry, id, behaviors));
                var rules = ReadIndex(input, "rules", "ruleId", (entry, id) => ReadRule(entry, id, balance, behaviors));
                var campaignRules = ReadRefs(input, "campaignRuleIds", rules);
                CheckRuleScope(campaignRules, true, "campaignRuleIds");
                var days = ReadIndex(input, "days", "dayId", (entry, id) =>
                {
                    string path = entry.Context;
                    int order = entry.Int("order");
                    if (order <= 0) throw new ArgumentException($"{path}.order: expected a positive integer.");
                    long targetScore = ReadInteger(entry, "targetScore", 1, balance.Marble.MaxRoundScore);
                    var loadout = dailyLoadouts ? ReadDailyLoadout(entry, devices, unlocks) : null;
                    var blood = entry.Has("bloodProgression")
                        ? ReadBloodProgression(entry.Object("bloodProgression"), balance, defaultBlood) : defaultBlood;
                    var dayRules = ReadRefs(entry, "ruleIds", rules);
                    CheckRuleScope(dayRules, false, path + ".ruleIds");
                    string boardLayoutFile = entry.Has("boardLayout") ? entry.String("boardLayout") : null;
                    BoardLayoutDefinition boardLayout = null;
                    if (boardLayoutFile != null)
                    {
                        try { boardLayout = BoardLayoutLoader.Load(boardLayoutFile); }
                        catch (ArgumentException error) { throw new ArgumentException($"{path}.boardLayout: {error.Message}", error); }
                    }
                    var features = defaultFeatures | ReadProductionFeatures(entry, "productionFeatures");
                    features &= ~ProductionFeature.Shop;
                    if (loadout != null) features |= ProductionFeature.DevicePlacement;
                    if (loadout?.Shop != null) features |= ProductionFeature.Shop;
                    long scrap = dailyLoadouts || entry.Has("initialBiomassScrap")
                        ? ReadInteger(entry, "initialBiomassScrap", 0, CampaignWalletSystem.MaxBalance) : 0;
                    long clearScrip = dailyLoadouts || entry.Has("clearCompanyScripReward")
                        ? ReadInteger(entry, "clearCompanyScripReward", 0, CampaignWalletSystem.MaxBalance) : 0;
                    var production = entry.Has("productionSettings")
                        ? ReadProductionSettings(entry.Object("productionSettings"), defaultProduction) : defaultProduction;
                    var trainingStock = ReadTrainingStock(entry, devices, loadout, production);
                    var morningPrep = ReadMorningPrep(entry);
                    bool skipMorningPrep = entry.Bool("skipMorningPrep", false);
                    bool requireBriefing = entry.Bool("requireMorningPrepBeforeLoadout", false);
                    if (requireBriefing && (skipMorningPrep || morningPrep.Length == 0 || loadout == null))
                        throw entry.Error("requireMorningPrepBeforeLoadout (requires morningPrep and a daily loadout)");
                    if (production.RequiresFullSupply)
                    {
                        if (balance.Content == null) throw entry.Error("productionSettings.originalMarbleQuota (requires GameContent)");
                        if ((double)(blood?.InitialBlood ?? balance.Marble.BloodCapacity) < production.OriginalMarbleQuota)
                            throw entry.Error("productionSettings.originalMarbleQuota (one blood per original marble must be available at the start)");
                    }
                    var successRequirements = ReadSuccessRequirements(entry, devices, loadout);
                    var materialBatches = ReadMaterialBatches(entry, marbleTypes, production.OriginalMarbleQuota, baseValueAttribute);
                    var marbleSupply = entry.Has("marbleSupply")
                        ? ReadMarbleSupply(entry, "marbleSupply", marbleTypes, production.OriginalMarbleQuota, baseValueAttribute)
                        : Array.Empty<MarbleSupplyEntry>();
                    if (successRequirements.Length != 0 && balance.Content == null)
                        throw entry.Error("successRequirements (requires GameContent)");
                    return new DayDefinition(id, order, targetScore, features, boardLayoutFile,
                        boardLayout, morningPrep, ReadRefs(entry, "eventIds", events), dayRules, loadout, blood,
                        scrap, clearScrip, skipMorningPrep, production, successRequirements, marbleSupply, trainingStock, requireBriefing,
                        materialBatches, entry.Bool("employeeQualificationOnClear", false));
                }, required: true);
                var ordered = new List<DayDefinition>(days.Values);
                ordered.Sort((a, b) => a.Order.CompareTo(b.Order));
                for (int i = 1; i < ordered.Count; i++)
                    if (ordered[i - 1].Order == ordered[i].Order)
                        throw new ArgumentException($"Day '{ordered[i].DayId}'.order conflicts with '{ordered[i - 1].DayId}'.");
                if (unlocks != null)
                    foreach (var unlock in unlocks.Entries)
                        if (unlock.DayId != null && !days.ContainsKey(unlock.DayId))
                            throw input.Error($"deviceUnlocks (device {unlock.DeviceId} references unknown dayId '{unlock.DayId}')");
                return new DayCampaignDefinition(schemaVersion, sequenceId, startingScrip, ordered.ToArray(), campaignRules, unlocks);
            }
            catch (ArgumentException error)
            {
                throw new ArgumentException($"{source}: {error.Message}", error);
            }
        }

        private static Dictionary<string, (int shell, float passiveBounceScale)> ReadMarbleTypes(ConfigFields input)
        {
            var types = new Dictionary<string, (int, float)>(StringComparer.Ordinal) { { MarbleShell.NormalTypeId, (0, 1) } };
            var rows = input.Array("marbleTypes", optional: true);
            for (int i = 0; i < rows.Count; i++)
            {
                var row = ConfigFields.From(rows[i], $"{input.Context}/marbleTypes[{i}]");
                string id = row.String("typeId");
                if (id.Length == 0 || id.Length > 60 || id.Any(c => !(c >= 'a' && c <= 'z' ||
                    c >= '0' && c <= '9' || c == '-' || c == '_')) || types.ContainsKey(id))
                    throw row.Error("typeId (expected a unique lowercase resource folder name)");
                double scale = row.Number("passiveBounceScale", 1, optional: true);
                if (!MarbleRules.IsFinite(scale) || scale < 0 || scale > 1) throw row.Error("passiveBounceScale (expected 0–1)");
                int shell = (int)ReadInteger(row, "initialShell", 0, int.MaxValue);
                types.Add(id, (shell, (float)scale));
            }
            return types;
        }

        private static MarbleSupplyBatch[] ReadMaterialBatches(ConfigFields day,
            Dictionary<string, (int shell, float passiveBounceScale)> types, int quota, AttributeDefinition baseValueAttribute)
        {
            if (!day.Has("materialBatches")) return Array.Empty<MarbleSupplyBatch>();
            if (day.Has("marbleSupply")) throw day.Error("materialBatches (specify only one of materialBatches and marbleSupply)");
            if (quota <= 0) throw day.Error("materialBatches (requires originalMarbleQuota)");

            var rows = day.Array("materialBatches");
            var batches = new MarbleSupplyBatch[rows.Count];
            long total = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                var batch = ConfigFields.From(rows[i], $"{day.Context}/materialBatches[{i}]");
                int count = (int)ReadInteger(batch, "count", 1, quota);
                batches[i] = new MarbleSupplyBatch(count, ReadMarbleSupply(batch, "marbles", types, count, baseValueAttribute));
                total += count;
            }
            if (total != quota) throw day.Error("materialBatches (batch sizes must sum to originalMarbleQuota)");
            return batches;
        }

        private static MarbleSupplyEntry[] ReadMarbleSupply(ConfigFields source, string field,
            Dictionary<string, (int shell, float passiveBounceScale)> types, int countRequired, AttributeDefinition baseValueAttribute)
        {
            if (countRequired <= 0) throw source.Error($"{field} (requires originalMarbleQuota)");
            var rows = source.Array(field);
            var supply = new MarbleSupplyEntry[rows.Count];
            long total = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                var row = ConfigFields.From(rows[i], $"{source.Context}/{field}[{i}]");
                string id = row.String("typeId");
                if (!types.TryGetValue(id, out var type))
                    throw row.Error("typeId (expected a configured marble type)");
                int count = (int)ReadInteger(row, "count", 1, countRequired);
                double? baseValue = row.Has("baseValue") ? (double?)row.Number("baseValue") : null;
                if (baseValue < (baseValueAttribute?.MinValue ?? 0) || baseValue > (baseValueAttribute?.MaxValue ?? float.MaxValue))
                    throw row.Error("baseValue (expected a value in the BALL_BASE_VALUE range)");
                supply[i] = new MarbleSupplyEntry(id, count, type.shell, type.passiveBounceScale, baseValue);
                total += count;
            }
            if (total != countRequired) throw source.Error($"{field} (counts must sum to {countRequired})");
            return supply;
        }

        private static ProductionSettings ReadProductionSettings(ConfigFields entry, ProductionSettings fallback)
        {
            if (entry.String("currency", nameof(GameCurrency.BiomassScrap), optional: true) != nameof(GameCurrency.BiomassScrap))
                throw entry.Error("currency (expected BiomassScrap)");
            return new ProductionSettings(
                ReadEnum<DeviceSupply>(entry.String("deviceSupply", fallback.Supply.ToString(), optional: true), entry.Context + ".deviceSupply"),
                entry.Bool("installDuringProduction", fallback.InstallDuringProduction),
                entry.Bool("destroyExhaustedDevices", fallback.DestroyExhaustedDevices),
                entry.Bool("allowDeviceReturn", fallback.AllowDeviceReturn),
                entry.Bool("allowDeviceSale", fallback.AllowDeviceSale),
                entry.Bool("clearDevicesOnDaySettlement", fallback.ClearDevicesOnDaySettlement),
                entry.Has("originalMarbleQuota")
                    ? (int)ReadInteger(entry, "originalMarbleQuota", 0, int.MaxValue) : fallback.OriginalMarbleQuota);
        }

        private static DaySuccessRequirement[] ReadSuccessRequirements(ConfigFields day,
            Dictionary<uint, DeviceDefinition> devices, DailyLoadoutDefinition loadout)
        {
            var array = day.Array("successRequirements", optional: true);
            var requirements = new DaySuccessRequirement[array.Count];
            var seen = new HashSet<(uint, DeviceBenefit)>();
            for (int i = 0; i < array.Count; i++)
            {
                var entry = ConfigFields.From(array[i], $"{day.Context}/successRequirements[{i}]");
                uint id = (uint)ReadInteger(entry, "deviceId", 1, uint.MaxValue);
                if (!devices.ContainsKey(id) || (loadout != null && !loadout.UnlockedPegIds.Contains(id)))
                    throw entry.Error("deviceId (expected an eligible device ID)");
                var benefit = ReadEnum<DeviceBenefit>(entry.String("benefit"), entry.Context + ".benefit");
                if (!seen.Add((id, benefit))) throw entry.Error("benefit (duplicate requirement for this device)");
                int count = (int)ReadInteger(entry, "minimumCount", 1, int.MaxValue);
                requirements[i] = new DaySuccessRequirement(id, benefit, count);
            }
            return requirements;
        }

        private static TrainingStockEntry[] ReadTrainingStock(ConfigFields day, Dictionary<uint, DeviceDefinition> devices,
            DailyLoadoutDefinition loadout, ProductionSettings production)
        {
            var array = day.Array("trainingStock", optional: true);
            if (!production.UsesTrainingStock)
            {
                if (day.Has("trainingStock")) throw day.Error("trainingStock (requires deviceSupply TrainingStock)");
                return Array.Empty<TrainingStockEntry>();
            }
            if (array.Count == 0 || loadout == null || loadout.Shop != null)
                throw day.Error("trainingStock (requires stock entries and a daily loadout without shop draws)");
            var result = new TrainingStockEntry[array.Count];
            var ids = new HashSet<uint>();
            for (int i = 0; i < array.Count; i++)
            {
                var entry = ConfigFields.From(array[i], $"{day.Context}/trainingStock[{i}]");
                uint id = (uint)ReadInteger(entry, "deviceId", 1, uint.MaxValue);
                if (!loadout.UnlockedPegIds.Contains(id) || devices[id].PurchaseQuantity != 1 || !ids.Add(id))
                    throw entry.Error("deviceId (expected a unique, installable single-instance device)");
                int count = (int)ReadInteger(entry, "count", 1, int.MaxValue);
                result[i] = new TrainingStockEntry(id, count, entry.Bool("requiresPermanentPermission", false));
            }
            return result;
        }

        private static float ReadInitialBlood(ConfigFields fields, string field, float fallback)
        {
            float initialBlood = (float)fields.Number(field, fallback, optional: true);
            if (!MarbleRules.IsFinite(initialBlood) || initialBlood <= 0)
                throw fields.Error($"{field} (expected a positive finite amount)");
            return initialBlood;
        }

        private static BloodProgressionDefinition ReadBloodProgression(ConfigFields fields, GameBalance balance,
            BloodProgressionDefinition fallback)
        {
            float initialBlood = ReadInitialBlood(fields, "initialBlood", fallback?.InitialBlood ?? balance.Marble.BloodCapacity);
            if (!fields.Has("stages"))
                return new BloodProgressionDefinition(initialBlood, fallback?.Stages ?? Array.Empty<BloodValueStage>());

            var array = fields.Array("stages");
            var stages = new BloodValueStage[array.Count];
            var attribute = balance.Content?.Definition(GameAttribute.BALL_BASE_VALUE);
            for (int i = 0; i < array.Count; i++)
            {
                var stage = ConfigFields.From(array[i], $"{fields.Context}/stages[{i}]");
                double spent = stage.Number("spentBlood");
                double value = stage.Number("baseValue");
                if (i == 0 ? spent != 0 : spent <= stages[i - 1].SpentBlood)
                    throw stage.Error("spentBlood (start at zero and increase at each stage)");
                if (value < (attribute?.MinValue ?? 0) || value > (attribute?.MaxValue ?? float.MaxValue) ||
                    (i > 0 && value < stages[i - 1].BaseValue))
                    throw stage.Error("baseValue (expected a nondecreasing value in the BALL_BASE_VALUE range)");
                stages[i] = new BloodValueStage(spent, value);
            }
            return new BloodProgressionDefinition(initialBlood, Array.AsReadOnly(stages));
        }

        private static DeviceUnlockCatalog ReadDeviceUnlocks(ConfigFields config, DeviceDefinition[] catalog,
            Dictionary<uint, DeviceDefinition> devices)
        {
            long defaultPrice = ReadInteger(config, "defaultCompanyScripPrice", 1, CampaignWalletSystem.MaxBalance);
            var rows = config.Array("entries", optional: true);
            var overrides = new Dictionary<uint, DeviceUnlockDefinition>();
            for (int i = 0; i < rows.Count; i++)
            {
                var row = ConfigFields.From(rows[i], $"{config.Context}/entries[{i}]");
                uint id = (uint)ReadInteger(row, "deviceId", 1, uint.MaxValue);
                if (!devices.ContainsKey(id) || overrides.ContainsKey(id))
                    throw row.Error("deviceId (expected a unique ID from GameContent.Devices)");
                var method = ReadEnum<DeviceUnlockMethod>(row.String("method"), row.Context + ".method");
                if (method != DeviceUnlockMethod.CompanyScrip && (row.Has("companyScripPrice") || row.Has("earliestDayId")))
                    throw row.Error("companyScripPrice / earliestDayId (only CompanyScrip accepts these fields)");
                if (method != DeviceUnlockMethod.DayClear && row.Has("clearDayId"))
                    throw row.Error("clearDayId (only DayClear accepts this field)");

                long price = 0;
                string dayId = null;
                if (method == DeviceUnlockMethod.DayClear)
                    dayId = Id(row.String("clearDayId"), row.Context + ".clearDayId");
                if (method == DeviceUnlockMethod.CompanyScrip)
                {
                    price = row.Has("companyScripPrice")
                        ? ReadInteger(row, "companyScripPrice", 1, CampaignWalletSystem.MaxBalance) : defaultPrice;
                    if (row.Has("earliestDayId")) dayId = Id(row.String("earliestDayId"), row.Context + ".earliestDayId");
                }
                overrides.Add(id, new DeviceUnlockDefinition(id, method, price, dayId));
            }

            return new DeviceUnlockCatalog(catalog.Select(device => overrides.TryGetValue(device.Id, out var unlock)
                ? unlock : new DeviceUnlockDefinition(device.Id, DeviceUnlockMethod.CompanyScrip, defaultPrice, null)).ToArray());
        }

        private static DailyLoadoutDefinition ReadDailyLoadout(ConfigFields day, Dictionary<uint, DeviceDefinition> devices,
            DeviceUnlockCatalog unlocks)
        {
            if (unlocks != null && (day.Has("defaultPegIds") || day.Bool("shopEnabled", false)))
                throw day.Error("deviceUnlocks supplies permissions for this sequence");
            var unlocked = unlocks != null && !day.Has("unlockedPegIds")
                ? unlocks.Entries.Select(unlock => unlock.DeviceId).ToArray()
                : ReadPegIds(day, "unlockedPegIds", devices.ContainsKey, optional: false);
            foreach (uint id in unlocked)
                if (devices[id].PlacementRadius <= 0)
                    throw new ArgumentException($"{day.Context}.unlockedPegIds: device {id} must support placement.");
            var defaults = unlocks == null ? ReadPegIds(day, "defaultPegIds", unlocked.Contains)
                : unlocks.Entries.Where(unlock => unlock.Method == DeviceUnlockMethod.Initial && unlocked.Contains(unlock.DeviceId))
                    .Select(unlock => unlock.DeviceId).ToArray();
            var required = ReadPegIds(day, "requiredPegIds", id => defaults.Contains(id));
            int max = (int)ReadInteger(day, "maxLoadoutTypeCount", 1, Math.Min(200, unlocked.Length));
            int min = day.Has("minLoadoutTypeCount") ? (int)ReadInteger(day, "minLoadoutTypeCount", 0, max) : 1;
            if (required.Length > max) throw day.Error("requiredPegIds (exceeds maxLoadoutTypeCount)");
            var mode = ReadEnum<LoadoutSelectionMode>(day.String("loadoutSelectionMode",
                nameof(LoadoutSelectionMode.Manual), optional: true), day.Context + ".loadoutSelectionMode");
            var shop = unlocks == null ? ReadDailyShop(day, unlocked, defaults) : null;
            return new DailyLoadoutDefinition(unlocked, defaults, required, max, min, mode, shop);
        }

        private static DailyShopDefinition ReadDailyShop(ConfigFields day, uint[] unlocked, uint[] defaults)
        {
            if (day.String("shopCurrencyType", nameof(GameCurrency.CompanyScrip), optional: true) != nameof(GameCurrency.CompanyScrip))
                throw day.Error("shopCurrencyType (expected CompanyScrip)");
            if (!day.Bool("shopEnabled", false)) return null;

            bool CanOffer(uint id) => unlocked.Contains(id) && !defaults.Contains(id);
            var guaranteed = ReadPegIds(day, "shopGuaranteedPegIds", CanOffer);
            var pool = day.Has("shopRandomPool")
                ? ReadPegIds(day, "shopRandomPool", CanOffer) : unlocked.Where(CanOffer).ToArray();
            int offerCount = (int)ReadInteger(day, "shopOfferCount", Math.Max(1, guaranteed.Length),
                Math.Min(200, pool.Union(guaranteed).Count()));
            long drawCost = ReadInteger(day, "shopDrawCost", 1, CampaignWalletSystem.MaxBalance);
            long? refreshCost = day.Has("shopRefreshCost")
                ? ReadInteger(day, "shopRefreshCost", 1, CampaignWalletSystem.MaxBalance) : (long?)null;
            int limit = day.Has("shopSelectionLimit") ? (int)ReadInteger(day, "shopSelectionLimit", 1, 200) : 200;
            uint seed = day.Has("shopRandomSeed") ? (uint)ReadInteger(day, "shopRandomSeed", 0, uint.MaxValue) : 0;
            var scope = ReadEnum<PegPermissionScope>(day.String("pegPermissionScope",
                nameof(PegPermissionScope.CampaignPermanent), optional: true), day.Context + ".pegPermissionScope");
            var weights = Enum.GetValues(typeof(DeviceRarity)).Cast<DeviceRarity>().Select(DeviceRarityRules.ShopWeight).ToArray();
            if (day.Has("shopRarityWeights"))
            {
                var values = day.Array("shopRarityWeights");
                if (values.Count != weights.Length) throw day.Error("shopRarityWeights (expected common, uncommon, rare, legendary)");
                for (int i = 0; i < values.Count; i++)
                {
                    if (!(values[i] is double number) || number < 1 || number > 100000 || number != Math.Truncate(number))
                        throw day.Error($"shopRarityWeights[{i}]");
                    weights[i] = (int)number;
                }
            }
            return new DailyShopDefinition(drawCost, refreshCost, offerCount, limit, seed, scope, guaranteed, pool, weights);
        }

        private static uint[] ReadPegIds(ConfigFields day, string field, Predicate<uint> allowed, bool optional = true)
        {
            var values = day.Array(field, optional);
            var ids = new uint[values.Count];
            var seen = new HashSet<uint>();
            for (int i = 0; i < values.Count; i++)
            {
                if (!(values[i] is double value) || value < 1 || value > uint.MaxValue || value != Math.Truncate(value) ||
                    !allowed((uint)value) || !seen.Add((uint)value))
                    throw day.Error($"{field}[{i}] (expected a unique eligible device ID)");
                ids[i] = (uint)value;
            }
            return ids;
        }

        private static ProductionFeature ReadProductionFeatures(ConfigFields entry, string field)
        {
            var features = ProductionFeature.None;
            string path = entry.Context + "." + field;
            foreach (var value in entry.Array(field, optional: true))
            {
                var flag = ReadEnum<ProductionFeature>(value as string, path);
                if (flag == ProductionFeature.None || flag == ProductionFeature.All || (features & flag) != 0)
                    throw new ArgumentException($"{path}: expected unique individual features, got '{value}'.");
                features |= flag;
            }
            return features;
        }

        private static MorningPrepDefinition[] ReadMorningPrep(ConfigFields day)
        {
            var input = day.Array("morningPrep", optional: true);
            var result = new MorningPrepDefinition[input.Count];
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < input.Count; i++)
            {
                string path = $"{day.Context}.morningPrep[{i}]";
                var entry = ConfigFields.From(input[i], path);
                string id = Id(entry.String("objectiveId"), path + ".objectiveId");
                if (!ids.Add(id)) throw new ArgumentException($"{path}: duplicate Morning Prep objective '{id}'.");
                var interaction = ReadEnum<MorningPrepInteraction>(entry.String("type"), path + ".type");
                string anchor = Id(entry.String("anchorId"), path + ".anchorId");
                string text = entry.String("text");
                if (string.IsNullOrWhiteSpace(text)) throw entry.Error("text");
                result[i] = new MorningPrepDefinition(id, interaction, anchor, text);
            }
            return result;
        }

        private static long ReadInteger(ConfigFields entry, string field, long min, long max)
        {
            double value = entry.Number(field);
            if (value < min || value > max || value != Math.Truncate(value)) throw entry.Error(field);
            return (long)value;
        }

        private static DayEventDefinition ReadEvent(ConfigFields entry, string id, DayBehaviorRegistry behaviors)
        {
            string path = entry.Context;
            var trigger = ReadEnum<DayTrigger>(entry.String("trigger"), path + ".trigger");
            var policy = ReadEnum<DayEventPolicy>(entry.String("executionPolicy", nameof(DayEventPolicy.OncePerAttempt), optional: true),
                path + ".executionPolicy");
            Func<DayLifecycleNotice, bool> condition = null;
            if (entry.Has("condition"))
            {
                var spec = entry.Object("condition");
                condition = behaviors.ReadCondition(spec.String("type"), spec.String("parameters", optional: true), path + ".condition");
            }
            var input = entry.Array("actions");
            if (input.Count == 0) throw new ArgumentException($"{path}.actions: expected at least one action.");
            var actions = new DayAction[input.Count];
            for (int i = 0; i < actions.Length; i++)
            {
                var action = ConfigFields.From(input[i], $"{path}.actions[{i}]");
                actions[i] = behaviors.ReadAction(action.String("type"), action.String("parameters", optional: true), action.Context);
            }
            return new DayEventDefinition(id, trigger, entry.Int("priority", optional: true), policy, condition, actions);
        }

        private static DayRuleDefinition ReadRule(ConfigFields entry, string id, GameBalance balance, DayBehaviorRegistry behaviors)
        {
            string path = entry.Context;
            var scope = ReadEnum<DayRuleScope>(entry.String("scope"), path + ".scope");
            DayPhase? phase = scope == DayRuleScope.Phase ? ReadEnum<DayPhase>(entry.String("phase"), path + ".phase") : (DayPhase?)null;
            if (scope != DayRuleScope.Phase && entry.Has("phase"))
                throw new ArgumentException($"{path}.phase: only Phase rules accept this field.");
            long duration = 0;
            if (scope == DayRuleScope.Temporary)
            {
                double ticks = entry.Number("durationTicks");
                if (ticks <= 0 || ticks >= long.MaxValue || ticks != Math.Truncate(ticks)) throw entry.Error("durationTicks");
                duration = (long)ticks;
            }
            else if (entry.Has("durationTicks")) throw new ArgumentException($"{path}.durationTicks: only Temporary rules accept this field.");

            string type = entry.String("type");
            if (type != "Attribute")
                return new DayRuleDefinition(id, type, scope, phase, duration, null,
                    behaviors.ReadFeature(type, entry.String("parameters", optional: true), path));

            var attribute = ReadEnum<GameAttribute>(entry.String("attribute"), path + ".attribute");
            if (attribute == GameAttribute.Count || balance.Content == null)
                throw new ArgumentException($"{path}.attribute: expected an available content attribute.");
            var operation = ReadEnum<AttributeOperation>(entry.String("operation"), path + ".operation");
            if (!balance.Content.Definition(attribute).Allows(operation))
                throw new ArgumentException($"{path}.operation: {operation} is unavailable for {attribute}.");
            double value = entry.Number("value");
            if (operation == AttributeOperation.Multiply && value < 0)
                throw new ArgumentException($"{path}.value: invalid value for {operation}.");
            return new DayRuleDefinition(id, type, scope, phase, duration, new AttributeEffect
            {
                Attribute = attribute, Operation = operation, Value = value, Priority = entry.Int("priority", optional: true)
            }, null);
        }

        private static void CheckRuleScope(DayRuleDefinition[] rules, bool campaign, string path)
        {
            foreach (var rule in rules)
                if ((rule.Scope == DayRuleScope.Campaign) != campaign)
                    throw new ArgumentException($"{path}: rule '{rule.RuleId}' has incompatible scope {rule.Scope}.");
        }

        private static Dictionary<string, T> ReadIndex<T>(ConfigFields root, string field, string idField, Func<ConfigFields, string, T> read,
            bool required = false)
        {
            var result = new Dictionary<string, T>(StringComparer.Ordinal);
            var input = root.Array(field, optional: !required);
            for (int i = 0; i < input.Count; i++)
            {
                string path = $"{field}[{i}]";
                var item = ConfigFields.From(input[i], path);
                string id = Id(item.String(idField), path + "." + idField);
                path += $" ('{id}')";
                if (result.ContainsKey(id)) throw new ArgumentException($"{path}: duplicate ID '{id}'.");
                result.Add(id, read(new ConfigFields(item.Fields, path), id));
            }
            return result;
        }

        private static T[] ReadRefs<T>(ConfigFields entry, string field, Dictionary<string, T> index)
        {
            var input = entry.Array(field, optional: true);
            var result = new T[input.Count];
            var used = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < input.Count; i++)
            {
                string item = entry.Context + "." + field + "[" + i + "]";
                var id = input[i] as string;
                result[i] = Find(index, id, item);
                if (!used.Add(id)) throw new ArgumentException($"{item}: duplicate reference '{id}'.");
            }
            return result;
        }

        private static T Find<T>(Dictionary<string, T> index, string id, string path)
        {
            if (index.TryGetValue(Id(id, path), out var result)) return result;
            throw new ArgumentException($"{path}: unknown reference '{id}'.");
        }

        private static string Id(string value, string path)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Trim() != value || value.IndexOf('\0') >= 0 ||
                Encoding.UTF8.GetByteCount(value) > 120)
                throw new ArgumentException($"{path}: expected a stable ID of 1–120 UTF-8 bytes without surrounding whitespace.");
            return value;
        }

        private static T ReadEnum<T>(string value, string path) where T : struct, Enum
        {
            if (Enum.TryParse(value, out T result) && Enum.GetName(typeof(T), result) == value) return result;
            throw new ArgumentException($"{path}: unknown {typeof(T).Name} '{value}'.");
        }
    }
}
