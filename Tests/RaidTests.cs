using Liquidwarp.WarpedTushonka.Server;
using NUnit.Framework;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using static Liquidwarp.WarpedTushonka.Tests.ServerData;

namespace Liquidwarp.WarpedTushonka.Tests;

[TestFixture]
public class RaidTests
{
    [Test]
    public void AllMapsChangeOnlyCoopRequirementsAndCarTimers()
    {
        var raids = Read<InRaidConfig>("configs/inraid.json");
        var cars = raids.CarExtracts;
        var found = new HashSet<string>();
        var converted = 0;
        foreach (var directory in Directory.GetDirectories(Path.Combine(Data, "database/locations")))
        {
            var map = Read<LocationBase>(Path.Combine(directory, "base.json"));
            var originals = map.Exits.Select(e => e with { }).ToArray();
            var limit = map.EscapeTimeLimit;
            var pve = map.EscapeTimeLimitPVE;
            var coop = map.EscapeTimeLimitCoop;
            Raids.Apply(map, cars, new Settings { CoopExtractRoubles = 7654, DefaultExtractsFromAnySide = false });
            var extra = limit > 0 && map.Id is not ("hideout" or "develop") ? 15 : 0;
            Assert.That(map.EscapeTimeLimit, Is.EqualTo(limit + extra), map.Id);
            if (pve > 0) Assert.That(map.EscapeTimeLimitPVE, Is.EqualTo(pve + extra));
            if (coop > 0) Assert.That(map.EscapeTimeLimitCoop, Is.EqualTo(coop + extra));
            foreach (var (exit, original) in map.Exits.Zip(originals))
            {
                if (original.ExfiltrationTime > 0 && original.PassageRequirement == RequirementState.ScavCooperation)
                {
                    converted++;
                    Assert.That(exit.Name, Is.EqualTo(original.Name));
                    Assert.That(raids.CoopExtracts, Does.Contain(exit.Name.Trim()));
                    Assert.That(exit.ExfiltrationType, Is.EqualTo(ExfiltrationType.SharedTimer));
                    Assert.That(exit.PassageRequirement, Is.EqualTo(RequirementState.TransferItem));
                    Assert.That(exit.Id, Is.EqualTo(ItemTpl.MONEY_ROUBLES.ToString()));
                    Assert.That(exit.Count, Is.EqualTo(7654));
                    Assert.That(exit.CountPVE, Is.EqualTo(7654));
                    Assert.That(exit.EligibleForPMC, Is.True);
                    Assert.That(exit.EligibleForScav, Is.False);
                    Assert.That(exit.Chance, Is.EqualTo(100));
                    Assert.That(exit.ChancePVE, Is.EqualTo(100));
                    Assert.That(exit.PlayersCount, Is.Zero);
                    Assert.That(exit.PlayersCountPVE, Is.Zero);
                    Assert.That(exit.RequiredSlot, Is.Null);
                    Assert.That(exit.ExfiltrationTime, Is.EqualTo(original.ExfiltrationTime));
                    Assert.That(exit.ExfiltrationTimePVE, Is.EqualTo(original.ExfiltrationTimePVE));
                    var spawns = map.SpawnPointParams.Select(p => p.Infiltration).Where(s => !string.IsNullOrWhiteSpace(s));
                    Assert.That(exit.EntryPoints!.Split(','), Is.SupersetOf(spawns.Distinct()));
                }
                else if (original.ExfiltrationTime > 0 && cars.Contains(exit.Name.Trim()))
                {
                    found.Add(exit.Name.Trim());
                    Assert.That(exit, Is.EqualTo(original with { ExfiltrationTime = 15, ExfiltrationTimePVE = 15 }));
                }
                else Assert.That(exit, Is.EqualTo(original), exit.Name);
            }
        }
        Assert.That(found, Is.EquivalentTo(cars));
        Assert.That(converted, Is.Positive);
    }

    [Test]
    public void DefaultExtractsAcceptEverySpawnWithoutChangingSpecialExitsOrChances()
    {
        var cars = Read<InRaidConfig>("configs/inraid.json").CarExtracts;
        var settings = new Settings { LongerRaids = false, PaidCoopExtracts = false, FasterCarExtracts = false };
        var changed = new HashSet<string>();
        foreach (var directory in Directory.GetDirectories(Path.Combine(Data, "database/locations")))
        {
            var map = Read<LocationBase>(Path.Combine(directory, "base.json"));
            var original = map.Exits.Select(exit => exit with { }).ToArray();
            var spawns = map.SpawnPointParams.Select(p => p.Infiltration).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct();

            Raids.Apply(map, cars, settings);

            foreach (var (exit, before) in map.Exits.Zip(original))
            {
                var label = $"{map.Id} / {exit.Name}";
                if (map.Id == "develop" || before.PassageRequirement != RequirementState.None ||
                    before.ExfiltrationTime == 0 || before.Chance == 0)
                {
                    Assert.That(exit, Is.EqualTo(before), label);
                    continue;
                }

                Assert.That(exit.EntryPoints!.Split(','), Is.SupersetOf(spawns), label);
                Assert.That(exit, Is.EqualTo(before with { EntryPoints = exit.EntryPoints }), label);
                if (before.EntryPoints != exit.EntryPoints) changed.Add(exit.Name);
            }
        }
        Assert.That(changed, Does.Contain("Outskirts"));
        Assert.That(changed, Does.Contain("ex_customs_pmc_crossroads"));
    }

    [Test]
    public void CompleteEntryListsAreTrimmedForDefaultAndPaidCoopExtracts()
    {
        var map = Read<LocationBase>("database/locations/woods/base.json");
        var regular = map.Exits.Single(e => e.Name == "Outskirts");
        var coop = map.Exits.Single(e => e.PassageRequirement == RequirementState.ScavCooperation);
        regular.EntryPoints = coop.EntryPoints = " House, Old Station , Custom ";

        Raids.Apply(map, [], new Settings());

        Assert.That(regular.EntryPoints, Is.EqualTo("House,Old Station,Custom"));
        Assert.That(coop.EntryPoints, Is.EqualTo("House,Old Station,Custom"));
    }

    [Test]
    public void DefaultExtractsKeepCustomEntriesAndExcludeScavOnlySpawns()
    {
        var map = Read<LocationBase>("database/locations/woods/base.json");
        var example = map.SpawnPointParams.First();
        map.SpawnPointParams =
        [
            example with { Infiltration = "North", Sides = ["Pmc"] },
            example with { Infiltration = "South", Sides = ["All"] },
            example with { Infiltration = "Scav only", Sides = ["Savage"] }
        ];
        var regular = map.Exits.Single(e => e.Name == "Outskirts") with { EntryPoints = "North,Custom" };
        var scav = regular with { Side = "Scav", EligibleForPMC = false };
        var disabled = regular with { Chance = 0, ChancePVE = 0 };
        map.Exits = [regular, scav, disabled];

        Raids.Apply(map, [], new Settings());

        Assert.That(regular.EntryPoints, Is.EqualTo("North,Custom,South"));
        Assert.That(scav.EntryPoints, Is.EqualTo("North,Custom"));
        Assert.That(disabled.EntryPoints, Is.EqualTo("North,Custom"));
    }

    [TestCase(false, false, false)]
    [TestCase(true, false, false)]
    [TestCase(false, true, false)]
    [TestCase(false, false, true)]
    public void RaidFeaturesSwitchIndependently(bool longer, bool paid, bool faster)
    {
        var map = Read<LocationBase>("database/locations/woods/base.json");
        var cars = Read<InRaidConfig>("configs/inraid.json").CarExtracts;
        var car = map.Exits.Single(e => cars.Contains(e.Name.Trim()));
        var coop = map.Exits.Single(e => e.PassageRequirement == RequirementState.ScavCooperation);
        var originalCar = car with { };
        var originalCoop = coop with { };
        var limit = map.EscapeTimeLimit;

        Raids.Apply(map, cars, new Settings
        {
            LongerRaids = longer, PaidCoopExtracts = paid, FasterCarExtracts = faster, DefaultExtractsFromAnySide = false
        });

        Assert.That(map.EscapeTimeLimit, Is.EqualTo(longer ? limit + 15 : limit));
        Assert.That(car, Is.EqualTo(faster ? originalCar with { ExfiltrationTime = 15, ExfiltrationTimePVE = 15 } : originalCar));
        if (paid) Assert.That(coop.Count, Is.EqualTo(5000));
        else Assert.That(coop, Is.EqualTo(originalCoop));
    }
}
