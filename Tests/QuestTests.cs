using HarmonyLib;
using Liquidwarp.WarpedTushonka.Server;
using NUnit.Framework;
using SPTarkov.Server.Core.Helpers.InRaid;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.InRaid;
using Settings = Liquidwarp.WarpedTushonka.Server.Settings;
using static Liquidwarp.WarpedTushonka.Tests.ServerData;

namespace Liquidwarp.WarpedTushonka.Tests;

[TestFixture]
public class QuestTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void QuestFirAppliesToRegularQuestsAndBothRepeatableSources(bool removeFir)
    {
        var templates = ReadTemplates();
        var config = Read<QuestConfig>("configs/quest.json");
        var regular = templates.Quests.Values.SelectMany(q => q.Conditions.AvailableForFinish).ToArray();
        var fixedPool = templates.RepeatableQuests.FixedPools!.Values.SelectMany(pool => pool)
            .SelectMany(q => q.Conditions.AvailableForFinish).ToArray();
        var generated = config.RepeatableQuests.SelectMany(g => g.QuestConfig.CompletionConfig).ToArray();
        Assert.That(regular.Any(c => c.OnlyFoundInRaid == true), Is.True);
        Assert.That(fixedPool.Any(c => c.OnlyFoundInRaid == true), Is.True);
        Assert.That(generated.Any(c => c.RequiredItemsAreFiR), Is.True);
        var conditions = regular.Concat(fixedPool).ToArray();
        var expected = conditions.Select(c => c with
        {
            OnlyFoundInRaid = removeFir && c.OnlyFoundInRaid == true ? false : c.OnlyFoundInRaid
        }).ToArray();
        var expectedBands = generated.Select(c => c with { RequiredItemsAreFiR = !removeFir && c.RequiredItemsAreFiR }).ToArray();

        Tweaks.ApplyQuests(templates, config, new Settings { RemoveQuestFirRequirements = removeFir, FasterQuestPlanting = false });

        Assert.That(conditions, Is.EqualTo(expected));
        Assert.That(generated, Is.EqualTo(expectedBands));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void PlantingRespectsItsSwitch(bool enabled)
    {
        var templates = ReadTemplates();
        var death = Read<LostOnDeathConfig>("configs/lostondeath.json");
        var originalDeathSetting = death.QuestItems;
        var mod = CreateMod(templates, death, Read<InRaidConfig>("configs/inraid.json"));
        var planting = templates.Quests.Values.SelectMany(q => q.Conditions.AvailableForFinish.Concat(q.Conditions.Fail))
            .Where(c => c.PlantTime > 0).Select(c => (Condition: c, Time: c.PlantTime)).ToList();
        Assert.That(planting, Is.Not.Empty);

        mod.Apply(new Settings { FasterQuestPlanting = enabled, KeepQuestItemsOnDeath = false, InstantProduction = false });

        foreach (var (condition, time) in planting)
            Assert.That(condition.PlantTime, Is.EqualTo(enabled ? time * 0.1 : time));
        Assert.That(death.QuestItems, Is.EqualTo(originalDeathSetting));
    }

    [TestCase(true, 1.5)]
    [TestCase(false, 15)]
    public void HotWheelsUsesTheSameTimeForBothWrongWheelsConditions(bool enabled, double expected)
    {
        var templates = ReadTemplates();
        var conditions = templates.Quests[QuestTpl.HOT_WHEELS].Conditions;
        var finish = conditions.AvailableForFinish.Single(c => c.ZoneIds is ["Wrong_wheels"]);
        var fail = conditions.Fail.Single(c => c.ZoneIds is ["Wrong_wheels"]);

        Tweaks.ApplyQuests(templates, Read<QuestConfig>("configs/quest.json"),
            new Settings { FasterQuestPlanting = enabled, RemoveQuestFirRequirements = false });

        Assert.That(finish.PlantTime, Is.EqualTo(expected));
        Assert.That(fail.PlantTime, Is.EqualTo(expected));
    }

    [Test, NonParallelizable]
    public void DeathKeepsBothTheItemAndItsCompletedPickupCondition()
    {
        var templates = ReadTemplates();
        var death = Read<LostOnDeathConfig>("configs/lostondeath.json");
        var raids = Read<InRaidConfig>("configs/inraid.json");
        var mod = CreateMod(templates, death, raids);
        var (quest, pickup) = templates.Quests.Values
            .SelectMany(q => q.Conditions.AvailableForFinish.Select(c => (Quest: q, Condition: c)))
            .First(p => p.Condition.ConditionType == "FindItem" && p.Condition.Target?.List is [var id]
                && templates.Items.TryGetValue(id, out var target) && target.Properties.QuestItem);
        var container = new MongoId();
        var item = new Item { Id = new MongoId(), Template = pickup.Target!.List![0], ParentId = container.ToString() };
        var status = new QuestStatus
        {
            QId = quest.Id, StartTime = 0, Status = QuestStatusEnum.Started, StatusTimers = [],
            CompletedConditions = [pickup.Id]
        };
        var pmc = new PmcData { Inventory = new() { QuestRaidItems = container, Items = [item] }, Quests = [status] };

        // Only the template table is needed by SPT's pickup reset. Leave unrelated raid services out of this fixture.
        var constructor = typeof(LocationLifecycleService).GetConstructors().Single();
        var args = constructor.GetParameters().Select(p => p.ParameterType == typeof(TemplateTable) ? templates : null);
        var service = constructor.Invoke(args.ToArray());
        var reset = AccessTools.Method(typeof(LocationLifecycleService), "CheckForAndFixPickupQuestsAfterDeath");
        void ResetPickup() => reset.Invoke(service, [new MongoId(), new[] { item }, pmc.Quests]);

        ResetPickup();
        Assert.That(status.CompletedConditions, Is.Empty, "Stock SPT must reset this pickup.");
        status.CompletedConditions = [pickup.Id];
        try
        {
            mod.Apply(new Settings { InstantProduction = false });
            Assert.That(death.QuestItems, Is.False);
            ResetPickup();
            new InRaidHelper(null!, templates, null!, raids, death, null!).DeleteInventory(pmc, new MongoId());
            Assert.That(pmc.Inventory.Items, Does.Contain(item));
            Assert.That(status.CompletedConditions, Is.EqualTo(new[] { pickup.Id.ToString() }));
        }
        finally
        {
            var prefix = AccessTools.Method(typeof(KeepQuestItemPickupProgressPatch), "Prefix");
            new Harmony(nameof(KeepQuestItemPickupProgressPatch)).Unpatch(reset, prefix);
        }

        ResetPickup();
        Assert.That(status.CompletedConditions, Is.Empty, "The test must leave the original method active.");
    }
}
