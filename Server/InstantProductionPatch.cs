using System.Reflection;
using HarmonyLib;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Callbacks;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Eft.HttpResponse;
using SPTarkov.Server.Core.Models.Spt.Servers;

namespace Liquidwarp.WarpedTushonka.Server;

internal sealed class InstantProductionPatch : AbstractPatch
{
    private static readonly HashSet<MongoId> InstantRecipes = [];

    public static void EnableFor(HideoutProductionData production)
    {
        InstantRecipes.Clear();
        foreach (var recipe in production.Recipes)
            if (!recipe.Continuous) InstantRecipes.Add(recipe.Id);
        foreach (var recipe in production.ScavRecipes)
            InstantRecipes.Add(recipe.Id);

        new InstantProductionPatch().Enable();
        new InstantRecipeTimesPatch().Enable();
    }

    internal static bool IsInstant(MongoId recipeId) => InstantRecipes.Contains(recipeId);

    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(HideoutHelper), nameof(HideoutHelper.InitProduction));

    [PatchPostfix]
    private static void Postfix(Production __result)
    {
        if (!IsInstant(__result.RecipeId)) return;

        // EFT reloads jobs as Progress / ProductionTime.
        // One elapsed second out of one leaves zero time and keeps the normal collection path intact.
        __result.ProductionTime = 1;
        __result.Progress = 1;
        __result.StartTimestamp -= 1;
    }
}

internal sealed class InstantRecipeTimesPatch : AbstractPatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(DataCallbacks), nameof(DataCallbacks.GetHideoutProduction));

    [PatchPostfix]
    private static async ValueTask<StreamedJsonBody> Postfix(ValueTask<StreamedJsonBody> result)
    {
        var body = await result;
        if (body.Payload is not GetBodyResponseData<HideoutProductionData> { Data: { } production } response)
            return body;

        // EFT starts a local timer with a positive divisor. SPT needs the original recipe
        // durations to award Crafting progress when collecting new and existing jobs.
        const double oneMillisecond = 0.001;
        response.Data = production with
        {
            Recipes = production.Recipes.ConvertAll(r => InstantProductionPatch.IsInstant(r.Id)
                ? r with { ProductionTime = oneMillisecond } : r),
            ScavRecipes = production.ScavRecipes.ConvertAll(r => InstantProductionPatch.IsInstant(r.Id)
                ? r with { ProductionTime = oneMillisecond } : r)
        };
        return body;
    }
}
