using System.Text.Json;
using Liquidwarp.WarpedTushonka.Server;
using NUnit.Framework;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Items;
using Roles = SPTarkov.Server.Core.Constants.Roles;
using Settings = Liquidwarp.WarpedTushonka.Server.Settings;
using static Liquidwarp.WarpedTushonka.Tests.ServerData;

namespace Liquidwarp.WarpedTushonka.Tests;

[TestFixture]
public class ServerTests
{
    [Test]
    public void ShippedSettingsExposeEverySwitch()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "settings.json");
        Assert.That(Settings.Load(file), Is.EqualTo(new Settings()));
        using var document = JsonDocument.Parse(File.ReadAllText(file));
        foreach (var property in typeof(Settings).GetProperties())
            Assert.That(document.RootElement.TryGetProperty(JsonNamingPolicy.CamelCase.ConvertName(property.Name), out _), Is.True, property.Name);
    }

    [TestCase(false, false, false)]
    [TestCase(true, false, false)]
    [TestCase(false, true, false)]
    [TestCase(false, false, true)]
    public void MagazineTimesAndSkillFatigueAreIndependent(bool loading, bool unloading, bool disableFatigue)
    {
        var config = Read<GlobalTable>("database/globals.json").Configuration;
        var expected = config with
        {
            BaseLoadTime = loading ? config.BaseLoadTime * 0.5 : config.BaseLoadTime,
            BaseUnloadTime = unloading ? config.BaseUnloadTime * 0.5 : config.BaseUnloadTime,
            SkillFatiguePerPoint = disableFatigue ? 0 : config.SkillFatiguePerPoint,
            SkillMinEffectiveness = disableFatigue ? 1 : config.SkillMinEffectiveness
        };

        Tweaks.ApplyGlobals(config, new Settings
        {
            FasterMagazineLoading = loading, FasterMagazineUnloading = unloading, DisableSkillFatigue = disableFatigue
        });

        Assert.That(config, Is.EqualTo(expected));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BotHealthOnlyReplacesBodyPartPresetsWhenEnabled(bool enabled)
    {
        var bots = ReadBots();
        var originals = Snapshot(bots.Types.ToDictionary(p => p.Key, p => p.Value!.BotHealth));
        var pmc = originals[Roles.PmcUsec].BodyParts.Single();
        Assert.That(originals[Roles.PmcBear].BodyParts.Single(), Is.EqualTo(pmc));
        Assert.That(originals.Values.Any(h => h.BodyParts.Count() > 1), Is.True);

        Tweaks.ApplyBotHealth(bots, new Settings { PmcHealthForAllBots = enabled });

        foreach (var (role, original) in originals)
        {
            var health = bots.Types[role]!.BotHealth;
            Assert.That(health.BodyParts, Is.EqualTo(enabled ? new[] { pmc } : original.BodyParts), role);
            Assert.That(health.Energy, Is.EqualTo(original.Energy), role);
            Assert.That(health.Hydration, Is.EqualTo(original.Hydration), role);
            Assert.That(health.Temperature, Is.EqualTo(original.Temperature), role);
        }
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void WeaponsOnlyGainTheRequestedSlots(bool pistols, bool smgs)
    {
        var templates = ReadTemplates();
        var inventory = templates.Items[ItemTpl.INVENTORY_DEFAULT];
        var slots = inventory.Properties.Slots!.ToDictionary(s => s.Name!, s => s.Properties.Filters.First().Filter);
        var expected = slots.ToDictionary(p => p.Key, p => p.Value.ToHashSet());
        if (pistols)
            foreach (var name in new[] { "FirstPrimaryWeapon", "SecondPrimaryWeapon" })
                expected[name].UnionWith([BaseClasses.PISTOL, BaseClasses.REVOLVER_PISTOL]);
        if (smgs) expected["Holster"].Add(BaseClasses.SMG);

        Tweaks.ApplyItems(templates.Items, new ItemBaseClassService(null!, templates, null!),
            new Settings { PistolsInPrimarySlots = pistols, SmgsInHolster = smgs });

        foreach (var (name, filter) in expected)
            Assert.That(slots[name], Is.EquivalentTo(filter), name);
    }

    [TestCase(false, false, false)]
    [TestCase(true, false, false)]
    [TestCase(false, true, false)]
    [TestCase(false, false, true)]
    public void KeyUsesAndExaminationAreIndependent(bool infiniteKeys, bool infiniteKeycards, bool examine)
    {
        var templates = ReadTemplates();
        var key = templates.Items[ItemTpl.KEY_DORM_ROOM_103].Properties;
        var card = templates.Items[ItemTpl.KEYCARD_TERRAGROUP_LABS_ACCESS].Properties;
        var keyUses = key.MaximumNumberOfUsage;
        var cardUses = card.MaximumNumberOfUsage;
        var exam = key.ExamineTime;
        Assert.That(keyUses, Is.Positive);
        Assert.That(cardUses, Is.Positive);
        Assert.That(exam, Is.Positive);

        Tweaks.ApplyItems(templates.Items, new ItemBaseClassService(null!, templates, null!), new Settings
        {
            InfiniteKeys = infiniteKeys, InfiniteKeycards = infiniteKeycards, FasterExamination = examine
        });

        Assert.That(key.MaximumNumberOfUsage, Is.EqualTo(infiniteKeys ? 0 : keyUses));
        Assert.That(card.MaximumNumberOfUsage, Is.EqualTo(infiniteKeycards ? 0 : cardUses));
        Assert.That(key.ExamineTime, Is.EqualTo(examine ? exam * 0.5 : exam));
    }
}
