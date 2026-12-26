using Liquidwarp.WarpedTushonka.Server;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Items;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using Path = System.IO.Path;

namespace Liquidwarp.WarpedTushonka.Tests;

internal static class ServerData
{
    public static readonly string Data = Path.Combine(Environment.GetEnvironmentVariable("WARPEDTUSHONKA_TEST_SPT_PATH")!,
        "SPT_Runtime", "SPT_Data");
    private static readonly JsonUtil Json = new([new SptJsonConverterRegistrator()]);

    public static T Read<T>(string file) => Json.DeserializeFromFile<T>(Path.Combine(Data, file))!;

    public static T Snapshot<T>(T value) => Json.Deserialize<T>(Json.Serialize(value))!;

    public static BotTable ReadBots() => new()
    {
        Types = Directory.EnumerateFiles(Path.Combine(Data, "database/bots/types"), "*.json")
            .ToDictionary(path => Path.GetFileNameWithoutExtension(path), path => Read<BotType?>(path)),
        Base = null!, Core = null!
    };

    public static HideoutTable ReadHideout() => new()
    {
        Settings = Read<HideoutSettingsBase>("database/hideout/settings.json"),
        Areas = Read<List<HideoutArea>>("database/hideout/areas.json"),
        Production = Read<HideoutProductionData>("database/hideout/production.json"),
        CustomAreas = [], Qte = [], Customisation = null!
    };

    public static TemplateTable ReadTemplates() => Activator.CreateInstance<TemplateTable>() with
    {
        Items = Read<Dictionary<MongoId, TemplateItem>>("database/templates/items.json"),
        Quests = Read<Dictionary<MongoId, Quest>>("database/templates/quests.json"),
        RepeatableQuests = Read<RepeatableQuestDatabase>("database/templates/repeatableQuests.json")
    };

    public static Mod CreateMod(TemplateTable templates, LostOnDeathConfig death, InRaidConfig raids, HideoutTable? hideout = null) =>
        new(new ModHelper(null!, Json), Read<GlobalTable>("database/globals.json"), templates,
            new ItemBaseClassService(null!, templates, null!), hideout ?? ReadHideout(), Activator.CreateInstance<LocationTable>(),
            raids, death, Read<QuestConfig>("configs/quest.json"), new BotTable { Types = [], Base = null!, Core = null! });
}
