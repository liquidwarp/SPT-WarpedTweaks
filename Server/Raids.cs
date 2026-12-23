using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Enums;

namespace Liquidwarp.WarpedTushonka.Server;

internal static class Raids
{
    public static void Apply(LocationBase map, HashSet<string> cars, Settings settings)
    {
        if (map.Id is "hideout" or "develop" || map.EscapeTimeLimit <= 0) return;

        if (settings.LongerRaids)
        {
            const int extraMinutes = 15;
            map.EscapeTimeLimit += extraMinutes;
            if (map.EscapeTimeLimitCoop > 0) map.EscapeTimeLimitCoop += extraMinutes;
            if (map.EscapeTimeLimitPVE > 0) map.EscapeTimeLimitPVE += extraMinutes;
            map.AveragePlayTime += extraMinutes;
        }

        if (!settings.DefaultExtractsFromAnySide && !settings.PaidCoopExtracts && !settings.FasterCarExtracts) return;

        var spawns = map.SpawnPointParams
            .Where(p => p.Sides.Any(side => side is "All" or "Pmc" or "Bear" or "Usec"))
            .Select(p => p.Infiltration)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct()
            .ToArray();

        foreach (var exit in map.Exits ?? [])
        {
            // Terminal has disabled copies of Ground Zero exits. Icebreaker's helicopter also takes payment.
            if (exit.ExfiltrationTime <= 0) continue;
            if (settings.DefaultExtractsFromAnySide && IsDefaultExtract(exit))
            {
                AllowAllSpawns(exit, spawns);
            }
            else if (settings.PaidCoopExtracts && exit.PassageRequirement == RequirementState.ScavCooperation)
            {
                ConvertCoopExit(exit, spawns, settings.CoopExtractRoubles);
            }
            else if (settings.FasterCarExtracts && exit.PassageRequirement == RequirementState.TransferItem
                     && cars.Contains(exit.Name.Trim()))
            {
                exit.ExfiltrationTime = 15;
                exit.ExfiltrationTimePVE = 15;
            }
        }
    }

    private static bool IsDefaultExtract(Exit exit) =>
        exit.PassageRequirement == RequirementState.None
        && exit.ExfiltrationType is null or ExfiltrationType.Individual
        && exit.EligibleForPMC != false && exit.Side is null or "Pmc"
        && (exit.Chance != 0 || exit.ChancePVE > 0);

    private static void AllowAllSpawns(Exit exit, string[] spawns)
    {
        var entries = exit.EntryPoints?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
        // EFT splits on commas without trimming, even when all spawns are already listed.
        if (entries.Length > 0 || spawns.Length > 0)
            exit.EntryPoints = string.Join(',', entries.Union(spawns));
    }

    private static void ConvertCoopExit(Exit exit, string[] spawns, int roubles)
    {
        // Keep the original name so SPT still awards Fence standing and gifts.
        exit.PassageRequirement = RequirementState.TransferItem;
        exit.ExfiltrationType = ExfiltrationType.SharedTimer;
        exit.Id = ItemTpl.MONEY_ROUBLES.ToString();
        exit.Count = roubles;
        exit.CountPVE = roubles;
        exit.RequirementTip = "EXFIL_Item";
        exit.EligibleForPMC = true;
        exit.EligibleForScav = false;
        exit.Side = "Pmc";
        exit.RequiredSlot = null;
        exit.PlayersCount = 0;
        exit.PlayersCountPVE = 0;
        exit.Chance = 100;
        exit.ChancePVE = 100;
        exit.MinTime = 0;
        exit.MinTimePVE = 0;
        exit.MaxTime = 0;
        exit.MaxTimePVE = 0;
        AllowAllSpawns(exit, spawns);
    }
}
