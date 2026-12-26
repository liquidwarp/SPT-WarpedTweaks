using System.Text.Json;
using System.Text.Json.Serialization;

namespace Liquidwarp.WarpedTushonka.Server;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record Settings
{
    public bool PistolsInPrimarySlots { get; init; } = true;
    public bool SmgsInHolster { get; init; } = true;
    public bool FasterMagazineLoading { get; init; } = true;
    public bool FasterMagazineUnloading { get; init; } = true;
    public bool FasterExamination { get; init; } = true;
    public bool InfiniteKeys { get; init; } = true;
    public bool InfiniteKeycards { get; init; } = true;
    public bool InfiniteAirFilters { get; init; } = true;
    public bool InfiniteFuel { get; init; } = true;
    public bool InstantConstruction { get; init; } = true;
    public bool InstantProduction { get; init; } = true;
    public bool RemoveHideoutFirRequirements { get; init; } = true;
    public bool RemoveQuestFirRequirements { get; init; } = true;
    public bool FasterQuestPlanting { get; init; } = true;
    public bool DisableSkillFatigue { get; init; } = true;
    public bool KeepQuestItemsOnDeath { get; init; } = true;
    public bool PmcHealthForAllBots { get; init; } = true;
    public bool LongerRaids { get; init; } = true;
    public bool DefaultExtractsFromAnySide { get; init; } = true;
    public bool PaidCoopExtracts { get; init; } = true;
    public int CoopExtractRoubles { get; init; } = 5000;
    public bool FasterCarExtracts { get; init; } = true;

    internal static Settings Load(string path)
    {
        using var file = File.OpenRead(path);
        var settings = JsonSerializer.Deserialize<Settings>(file, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        }) ?? throw new JsonException("Expected a WarpedTushonka settings object.");
        if (settings.PaidCoopExtracts && settings.CoopExtractRoubles <= 0)
            throw new InvalidDataException("WarpedTushonka requires a positive coopExtractRoubles fee.");
        return settings;
    }
}
