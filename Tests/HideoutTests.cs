using HarmonyLib;
using Liquidwarp.WarpedTushonka.Server;
using NUnit.Framework;
using SPTarkov.Common.Logger;
using SPTarkov.Server.Core.Callbacks;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Eft.HttpResponse;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Routers;
using SPTarkov.Server.Core.Utils;
using Settings = Liquidwarp.WarpedTushonka.Server.Settings;
using static Liquidwarp.WarpedTushonka.Tests.ServerData;

namespace Liquidwarp.WarpedTushonka.Tests;

[TestFixture]
public class HideoutTests
{
    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void InfiniteSuppliesAreIndependent(bool infiniteFuel, bool infiniteAirFilters)
    {
        var hideout = ReadHideout();
        var before = hideout.Settings with { };
        Tweaks.ApplyHideout(hideout, new Settings { InfiniteFuel = infiniteFuel, InfiniteAirFilters = infiniteAirFilters });

        Assert.That(hideout.Settings.GeneratorFuelFlowRate, Is.EqualTo(infiniteFuel ? 0 : before.GeneratorFuelFlowRate));
        Assert.That(hideout.Settings.AirFilterUnitFlowRate, Is.EqualTo(infiniteAirFilters ? 0 : before.AirFilterUnitFlowRate));

        // A ten-minute tick exposes slow consumption that SPT might round away on short ticks.
        var profile = new PmcData { Bonuses = [], Hideout = new() { SptUpdateLastRunTimestamp = new TimeUtil().GetTimeStamp() - 600 } };
        var generator = Supply();
        var filter = Supply();
        new TestHideoutHelper(hideout).UpdateSupplies(profile, generator, filter);
        Assert.That(generator.Active, Is.True);
        Assert.That(Remaining(generator), infiniteFuel ? Is.EqualTo(25) : Is.LessThan(25));
        Assert.That(Remaining(filter), infiniteAirFilters ? Is.EqualTo(25) : Is.LessThan(25));
    }

    private static BotHideoutArea Supply() => new()
    {
        Active = true, Slots = [new() { Items = [new() { Upd = new() { Resource = new() { Value = 25 } } }] }]
    };

    private static double? Remaining(BotHideoutArea area) => area.Slots![0].Items![0].Upd!.Resource!.Value;

    private sealed class TestHideoutHelper(HideoutTable hideout) : HideoutHelper(
        new SptLogger<HideoutHelper>(new(), null!), null!, hideout, new TimeUtil(),
        null!, null!, null!, null!, null!, null!, null!)
    {
        public void UpdateSupplies(PmcData profile, BotHideoutArea generator, BotHideoutArea filter)
        {
            UpdateFuel(generator, profile, true);
            UpdateAirFilters(filter, profile, true);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ConstructionFirDoesNotAffectCraftsOrOtherRequirements(bool removeFir)
    {
        var hideout = ReadHideout();
        var stages = hideout.Areas.SelectMany(a => a.Stages!.Values).ToArray();
        var requirements = stages.SelectMany(s => s.Requirements).ToArray();
        var improvement = stages.SelectMany(s => s.Improvements).SelectMany(i => i.Requirements).First();
        var craft = hideout.Production.Recipes.SelectMany(r => r.Requirements).First(r => r.Type == "Item");
        improvement.IsSpawnedInSession = true;
        craft.IsSpawnedInSession = true;
        Assert.That(requirements.Any(r => r.IsSpawnedInSession == true), Is.True);
        var expected = requirements.Select(r => r with
        {
            IsSpawnedInSession = removeFir && r.IsSpawnedInSession == true ? false : r.IsSpawnedInSession
        }).ToArray();
        var times = stages.Select(s => s.ConstructionTime).ToArray();

        Tweaks.ApplyHideout(hideout, new Settings { RemoveHideoutFirRequirements = removeFir, InstantConstruction = false });

        Assert.That(requirements, Is.EqualTo(expected));
        Assert.That(improvement.IsSpawnedInSession, Is.EqualTo(!removeFir));
        Assert.That(craft.IsSpawnedInSession, Is.True);
        Assert.That(stages.Select(s => s.ConstructionTime), Is.EqualTo(times));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void InstantConstructionPreservesAutomaticStages(bool instantConstruction)
    {
        var hideout = ReadHideout();
        var stages = hideout.Areas.SelectMany(a => a.Stages!.Values).Select(s => (Stage: s, Time: s.ConstructionTime)).ToList();
        Tweaks.ApplyHideout(hideout, new Settings { InstantConstruction = instantConstruction });
        foreach (var (stage, time) in stages)
        {
            var expected = instantConstruction && time > 0 ? (stage.AutoUpgrade ? 1 : 0) : time;
            Assert.That(stage.ConstructionTime, Is.EqualTo(expected));
        }

        var wall = new BotHideoutArea { Type = HideoutAreas.EmergencyWall, Level = 1 };
        var pmc = new PmcData { Bonuses = [], Hideout = new() { Areas = [wall] } };
        var helper = new TestHideoutHelper(hideout);
        helper.StartAutoUpgrade(wall, new TimeUtil().GetTimeStamp() - 3);
        helper.FinishAutoUpgrades(pmc);
        Assert.That(wall.Level, Is.EqualTo(instantConstruction ? 3 : 1));
        Assert.That(wall.Constructing, Is.EqualTo(!instantConstruction));
    }

    [TestCase(true)]
    [TestCase(false)]
    [NonParallelizable]
    public async Task InstantProductionOnlyCompletesNewSingleCraftsAndScavRuns(bool instantProduction)
    {
        var hideout = ReadHideout();
        var helper = new TestHideoutHelper(hideout);
        var mod = CreateMod(ReadTemplates(), Read<LostOnDeathConfig>("configs/lostondeath.json"),
            Read<InRaidConfig>("configs/inraid.json"), hideout);
        var recipes = hideout.Production.Recipes;
        var scavRecipes = hideout.Production.ScavRecipes;
        var times = recipes.ToDictionary(r => r.Id, r => r.ProductionTime);
        var scavTimes = scavRecipes.ToDictionary(r => r.Id, r => r.ProductionTime);
        var id = recipes.First(r => !r.Continuous).Id;
        var existing = helper.InitProduction(id, 60, false);
        try
        {
            mod.Apply(new Settings
            {
                InstantProduction = instantProduction,
                InstantConstruction = !instantProduction,
                KeepQuestItemsOnDeath = false
            });
            Assert.That(existing.Progress, Is.Zero);
            Assert.That(existing.ProductionTime, Is.EqualTo(60));

            // A recipe registered after the server chose its instant jobs must keep its real timer on both sides.
            var late = recipes.First(r => !r.Continuous) with { Id = new MongoId(), ProductionTime = 120 };
            recipes.Add(late);
            times.Add(late.Id, late.ProductionTime);
            var client = await GetClientRecipes(hideout);
            foreach (var recipe in client.Recipes)
                Assert.That(recipe.ProductionTime, Is.EqualTo(instantProduction && !recipe.Continuous && recipe.Id != late.Id
                    ? 0.001 : times[recipe.Id]));
            Assert.That(helper.InitProduction(late.Id, 120, false).Progress, Is.Zero);
            foreach (var recipe in client.ScavRecipes)
                Assert.That(recipe.ProductionTime, Is.EqualTo(instantProduction ? 0.001 : scavTimes[recipe.Id]));
            foreach (var recipe in recipes)
                Assert.That(recipe.ProductionTime, Is.EqualTo(times[recipe.Id]));
            foreach (var recipe in scavRecipes)
                Assert.That(recipe.ProductionTime, Is.EqualTo(scavTimes[recipe.Id]));

            var craft = helper.InitProduction(id, 5, true);
            var scav = helper.InitProduction(scavRecipes.First().Id, 60, false);
            foreach (var job in new[] { craft, scav })
            {
                Assert.That(job.IsCraftComplete(), Is.EqualTo(instantProduction));
                Assert.That(job.ProductionTime, Is.Positive);
                Assert.That(job.InProgress, Is.True, "The job must remain available for collection.");
                Assert.That(job.Progress, Is.EqualTo(instantProduction ? job.ProductionTime : 0));
            }
            Assert.That(craft.NeedFuelForAllProductionTime, Is.True);
            var continuous = recipes.Where(r => r.Continuous).Select(r => r.Id);
            var rituals = hideout.Production.CultistRecipes.Select(r => r.Id);
            foreach (var other in continuous.Concat(rituals))
            {
                var job = helper.InitProduction(other, 600, true);
                Assert.That(job.Progress, Is.Zero);
                Assert.That(job.ProductionTime, Is.EqualTo(600));
            }
        }
        finally
        {
            DisableInstantProduction();
        }

        Assert.That(helper.InitProduction(id, 5, false).Progress, Is.Zero);
    }

    private static async Task<HideoutProductionData> GetClientRecipes(HideoutTable hideout)
    {
        var callbacks = new DataCallbacks(new HttpResponseUtil(null!, null!), null!, null!, null!, null!,
            hideout, null!, null!, null!, null!);
        var body = await callbacks.GetHideoutProduction("/client/hideout/production/recipes", null!, new MongoId());
        return ((GetBodyResponseData<HideoutProductionData>)body.Payload!).Data!;
    }

    private static void DisableInstantProduction()
    {
        new Harmony(nameof(InstantProductionPatch)).UnpatchSelf();
        new Harmony(nameof(InstantRecipeTimesPatch)).UnpatchSelf();
    }

    [TestCase(true)]
    [TestCase(false)]
    [NonParallelizable]
    public async Task CollectionCreditsOriginalCraftTime(bool existingJob)
    {
        var hideout = ReadHideout();
        var config = Read<HideoutConfig>("configs/hideout.json");
        var globals = Read<GlobalTable>("database/globals.json");
        var templates = ReadTemplates();
        var recipe = hideout.Production.Recipes.First(r => !r.Continuous && r.Count == 1
            && templates.Items[r.EndProduct].Properties.StackMaxSize == 1);
        recipe.ProductionTime = config.HoursForSkillCrafting + 37;
        var helper = new TestHideoutHelper(hideout);
        var session = new MongoId();
        var crafting = new CommonSkill { Id = SkillTypes.Crafting, Progress = 1000 };
        var pmc = new PmcData
        {
            TaskConditionCounters = [],
            Skills = new()
            {
                Common = [crafting, new() { Id = SkillTypes.HideoutManagement },
                    new() { Id = SkillTypes.Intellect }, new() { Id = SkillTypes.Charisma }]
            },
            // Repeating the same recipe excludes the alternating-recipe bonus.
            Hideout = new() { Areas = [new() { Type = recipe.AreaType, LastRecipe = recipe.Id }], Production = [] }
        };
        var job = existingJob ? helper.InitProduction(recipe.Id, (int)recipe.ProductionTime, false) : null;
        if (job != null) job.Progress = job.ProductionTime;
        var inventory = new Harmony(nameof(CollectionCreditsOriginalCraftTime));
        try
        {
            InstantProductionPatch.EnableFor(hideout.Production);
            Assert.That((await GetClientRecipes(hideout)).Recipes.Single(r => r.Id == recipe.Id).ProductionTime, Is.EqualTo(0.001));
            job ??= helper.InitProduction(recipe.Id, (int)recipe.ProductionTime, false);
            pmc.Hideout.Production[recipe.Id] = job;
            Assert.That(job.IsCraftComplete(), Is.True);

            // Exercise SPT's collection and skill logic without writing to a player stash.
            inventory.Patch(AccessTools.Method(typeof(InventoryHelper), nameof(InventoryHelper.CanPlaceItemsInInventory)),
                prefix: new HarmonyMethod(typeof(HideoutTests), nameof(AllowPlacement)));
            inventory.Patch(AccessTools.Method(typeof(InventoryHelper), nameof(InventoryHelper.AddItemsToStash)),
                prefix: new HarmonyMethod(typeof(HideoutTests), nameof(SkipStashWrite)));
            var items = new ItemHelper(null!, templates, null!, null!, null!, null!, null!, null!, null!);
            var profiles = new ProfileHelper(new SptLogger<ProfileHelper>(new(), null!), templates, globals, null!,
                null!, null!, new TimeUtil(), null!, Read<InventoryConfig>("configs/inventory.json"));
            var stash = new InventoryHelper(null!, null!, null!, profiles, items, null!, null!, null!);
            var controller = new HideoutController(null!, hideout, globals, new TimeUtil(), stash, items, null!,
                new PresetHelper(globals, items, null!), null!, new TestOutput(session), null!, profiles, helper,
                null!, null!, null!, null!, null!, null!, config);
            controller.TakeProduction(pmc, new() { RecipeId = recipe.Id }, session);

            Assert.That(job.SptIsComplete, Is.True);
            Assert.That(crafting.Progress, Is.GreaterThan(1000));
            Assert.That(pmc.TaskConditionCounters[HideoutController.NameTaskConditionCountersCraftingId].Value, Is.EqualTo(37));
        }
        finally
        {
            inventory.UnpatchSelf();
            DisableInstantProduction();
        }
    }

    private sealed class TestOutput : EventOutputHolder
    {
        public TestOutput(MongoId session) : base(null!, null!, null!) => _outputStore[session] = new();
    }

    private static bool AllowPlacement(ref bool __result)
    {
        __result = true;
        return false;
    }

    private static bool SkipStashWrite() => false;
}
