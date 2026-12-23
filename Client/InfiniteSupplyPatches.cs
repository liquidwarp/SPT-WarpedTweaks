using System.Reflection;
using EFT.Hideout;
using EFT.UI;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;
using SPTushonka.Reflection.Patching;

namespace Liquidwarp.WarpedTushonka.Client;

internal static class InfiniteSupplies
{
    // FuelSelectionCell also serves other producers. Read the server rate from the relevant consumer only.
    public static bool IsInfinite(FuelSelectionCell cell)
    {
        if (cell._consumer is not Il2CppObjectBase consumer) return false;
        if (consumer.TryCast<GeneratorBehaviour>() is { } generator)
            return generator.ResourceConsumer._consumption == 0f;
        return consumer.TryCast<AirFilteringUnitBehaviour>() is { } filter
            && filter.ResourceConsumer._consumption == 0f;
    }

    // IsOn publishes StateChanged synchronously for zero consumption. Remember the switch
    // without starting production, so SetItems can still start it when a supply is inserted.
    public static bool SwitchOnEmpty(ResourceConsumer consumer)
    {
        if (!StopIfEmpty(consumer)) return false;
        consumer._isOn = true;
        return true;
    }

    // Work also treats zero consumption as powered. Other producers can legitimately run empty.
    public static bool StopIfEmpty(ResourceConsumer consumer)
    {
        if (consumer._consumption != 0f || consumer.TotalResourceCountLeft > 0) return false;
        if (consumer.IsWorking) consumer.IsWorking = false;
        return true;
    }
}

public sealed class InfiniteFuelSwitchPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(GeneratorBehaviour), nameof(GeneratorBehaviour.SetSwitchedStatus));

    [PatchPrefix]
    public static bool Prefix(GeneratorBehaviour __instance, bool isOn)
    {
        if (!isOn || !InfiniteSupplies.SwitchOnEmpty(__instance.ResourceConsumer)) return true;
        __instance.UpdateDetails();
        return false;
    }
}

public sealed class InfiniteAirFilterPowerPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(AirFilteringUnitBehaviour), nameof(AirFilteringUnitBehaviour.EnergyGenerationChanged));

    [PatchPrefix]
    public static bool Prefix(AirFilteringUnitBehaviour __instance, bool isOn) =>
        !isOn || !InfiniteSupplies.SwitchOnEmpty(__instance.ResourceConsumer);
}

public sealed class InfiniteFuelSupplyPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(GeneratorBehaviour), nameof(GeneratorBehaviour.Work));

    [PatchPrefix]
    public static bool Prefix(GeneratorBehaviour __instance, ref bool __result)
    {
        if (!InfiniteSupplies.StopIfEmpty(__instance.ResourceConsumer)) return true;

        __instance.IsWorking = false;
        __result = false;
        return false;
    }
}

public sealed class InfiniteAirFilterSupplyPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(AirFilteringUnitBehaviour), nameof(AirFilteringUnitBehaviour.Update));

    [PatchPrefix]
    public static bool Prefix(AirFilteringUnitBehaviour __instance) =>
        !InfiniteSupplies.StopIfEmpty(__instance.ResourceConsumer);
}

public sealed class InfiniteSupplyTimerPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(FuelSelectionCell), nameof(FuelSelectionCell.UpdateDetails));

    [PatchPrefix]
    public static bool Prefix(FuelSelectionCell __instance)
    {
        if (!InfiniteSupplies.IsInfinite(__instance) || __instance.FuelItem is not { Value: > 0 } resource)
            return true;

        // EFT divides the remaining amount by consumption, then converts the result to integer seconds.
        __instance._details.text = __instance.GetDetailsText(resource);
        if (__instance._noFuelPanel != null) __instance._noFuelPanel.SetActive(false);
        __instance._timePanel.SetActive(__instance._productionState != EProductionState.Error);
        __instance._timeText.text = "∞";
        __instance._resourceCount = resource.Value;
        return false;
    }
}
