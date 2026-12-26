using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Items;

namespace Liquidwarp.WarpedTushonka.Server;

[Injectable(TypePriority = OnLoadOrder.PostLoad)]
public sealed class Mod(ModHelper mods, GlobalTable globals, TemplateTable templates, ItemBaseClassService classes,
    HideoutTable hideout, LocationTable locations, InRaidConfig raids, LostOnDeathConfig death, QuestConfig quests,
    BotTable bots) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken ct = default)
    {
        var folder = mods.GetAbsolutePathToModFolder(typeof(Mod).Assembly);
        var settings = Settings.Load(Path.Combine(folder, "settings.json"));
        Apply(settings);
        return Task.CompletedTask;
    }

    internal void Apply(Settings settings)
    {
        Tweaks.ApplyGlobals(globals.Configuration, settings);
        Tweaks.ApplyItems(templates.Items, classes, settings);
        Tweaks.ApplyHideout(hideout, settings);
        if (settings.InstantProduction)
            InstantProductionPatch.EnableFor(hideout.Production);
        Tweaks.ApplyQuests(templates, quests, settings);
        Tweaks.ApplyBotHealth(bots, settings);

        foreach (var location in locations.GetDictionary().Values)
            if (location?.Base is { } map)
                Raids.Apply(map, raids.CarExtracts, settings);

        if (settings.KeepQuestItemsOnDeath)
        {
            new KeepQuestItemPickupProgressPatch().Enable();
            death.QuestItems = false;
        }
    }
}
