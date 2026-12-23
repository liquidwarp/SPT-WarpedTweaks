using System.Reflection;
using HarmonyLib;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Services.InRaid;

namespace Liquidwarp.WarpedTushonka.Server;

// SPT resets FindItem conditions before it consults LostOnDeathConfig when deleting the inventory.
internal sealed class KeepQuestItemPickupProgressPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(LocationLifecycleService), "CheckForAndFixPickupQuestsAfterDeath");

    [PatchPrefix]
    private static bool Prefix() => false;
}
