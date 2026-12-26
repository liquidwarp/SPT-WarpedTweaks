using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Items;

namespace Liquidwarp.WarpedTushonka.Server;

internal static class Tweaks
{
    public static void ApplyGlobals(GlobalConfig globals, Settings settings)
    {
        if (settings.FasterMagazineLoading) globals.BaseLoadTime *= 0.5;
        if (settings.FasterMagazineUnloading) globals.BaseUnloadTime *= 0.5;
        if (settings.DisableSkillFatigue)
        {
            globals.SkillFatiguePerPoint = 0;
            globals.SkillMinEffectiveness = 1;
        }
    }

    public static void ApplyItems(Dictionary<MongoId, TemplateItem> items, ItemBaseClassService classes, Settings settings)
    {
        if ((settings.PistolsInPrimarySlots || settings.SmgsInHolster)
            && items.TryGetValue(ItemTpl.INVENTORY_DEFAULT, out var inventory))
        {
            foreach (var slot in inventory.Properties.Slots ?? [])
            {
                if (slot.Properties.Filters.FirstOrDefault() is not { } filter) continue;
                if (settings.PistolsInPrimarySlots && slot.Name is "FirstPrimaryWeapon" or "SecondPrimaryWeapon")
                {
                    filter.Filter.Add(BaseClasses.PISTOL);
                    filter.Filter.Add(BaseClasses.REVOLVER_PISTOL);
                }
                if (settings.SmgsInHolster && slot.Name == "Holster")
                    filter.Filter.Add(BaseClasses.SMG);
            }
        }

        if (!settings.FasterExamination && !settings.InfiniteKeys && !settings.InfiniteKeycards) return;
        foreach (var item in items.Values)
        {
            if (item.Type != "Item") continue;
            var props = item.Properties;
            if (settings.FasterExamination && props.ExamineTime > 0)
                props.ExamineTime *= 0.5;

            if (props.MaximumNumberOfUsage is not > 0) continue;
            if ((settings.InfiniteKeys && classes.ItemHasBaseClass(item.Id, BaseClasses.KEY_MECHANICAL))
                || (settings.InfiniteKeycards && classes.ItemHasBaseClass(item.Id, BaseClasses.KEYCARD)))
                props.MaximumNumberOfUsage = 0;
        }
    }

    public static void ApplyBotHealth(BotTable bots, Settings settings)
    {
        if (!settings.PmcHealthForAllBots) return;

        // SPT rolls one preset per spawn. Give each role its own fixed PMC preset.
        foreach (var bot in bots.Types.Values)
            if (bot?.BotHealth is { } health)
                health.BodyParts = [CreatePmcBodyParts()];
    }

    private static BodyPart CreatePmcBodyParts() => new()
    {
        Head = new(35, 35),
        Chest = new(85, 85),
        Stomach = new(70, 70),
        LeftArm = new(60, 60),
        RightArm = new(60, 60),
        LeftLeg = new(65, 65),
        RightLeg = new(65, 65)
    };

    public static void ApplyHideout(HideoutTable hideout, Settings settings)
    {
        if (settings.InfiniteAirFilters) hideout.Settings.AirFilterUnitFlowRate = 0;
        if (settings.InfiniteFuel) hideout.Settings.GeneratorFuelFlowRate = 0;

        if (!settings.InstantConstruction && !settings.RemoveHideoutFirRequirements) return;
        foreach (var area in hideout.Areas)
        {
            if (area.Stages == null) continue;
            foreach (var stage in area.Stages.Values)
            {
                if (settings.InstantConstruction && stage.ConstructionTime > 0)
                {
                    // SPT needs a positive timer to start automatic wall upgrades and ignore duplicate reports.
                    stage.ConstructionTime = stage.AutoUpgrade ? 1 : 0;
                }

                if (!settings.RemoveHideoutFirRequirements) continue;
                foreach (var requirement in stage.Requirements)
                    if (requirement.IsSpawnedInSession == true) requirement.IsSpawnedInSession = false;
                foreach (var requirement in stage.Improvements.SelectMany(i => i.Requirements))
                    requirement.IsSpawnedInSession = false;
            }
        }
    }

    public static void ApplyQuests(TemplateTable templates, QuestConfig quests, Settings settings)
    {
        if (!settings.FasterQuestPlanting && !settings.RemoveQuestFirRequirements) return;
        foreach (var quest in templates.Quests.Values)
        {
            if (settings.FasterQuestPlanting)
            {
                // Hot Wheels defines the same planting action in both lists.
                foreach (var condition in quest.Conditions.AvailableForFinish.Concat(quest.Conditions.Fail))
                    if (condition.PlantTime > 0) condition.PlantTime *= 0.1;
            }

            if (settings.RemoveQuestFirRequirements) RemoveQuestFirRequirements(quest);
        }

        if (!settings.RemoveQuestFirRequirements) return;

        // Change the sources of future repeatables. Already-issued tasks live in the profile.
        foreach (var completion in quests.RepeatableQuests.SelectMany(g => g.QuestConfig.CompletionConfig))
            completion.RequiredItemsAreFiR = false;

        var repeatables = templates.RepeatableQuests;
        if (repeatables.Templates?.Pickup is { } pickup) RemoveQuestFirRequirements(pickup);
        if (repeatables.Templates?.Completion is { } completionTemplate) RemoveQuestFirRequirements(completionTemplate);
        if (repeatables.FixedPools is { } pools)
            foreach (var quest in pools.Values.SelectMany(pool => pool))
                RemoveQuestFirRequirements(quest);
    }

    private static void RemoveQuestFirRequirements(Quest quest)
    {
        foreach (var condition in quest.Conditions.AvailableForFinish)
            if (condition.OnlyFoundInRaid == true) condition.OnlyFoundInRaid = false;
    }
}
