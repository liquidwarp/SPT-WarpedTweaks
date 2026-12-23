using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using NUnit.Framework;

namespace Liquidwarp.WarpedTushonka.Tests;

[TestFixture]
public class ClientPatchTests
{
    [Test]
    public void InfiniteSupplyPrefixesBindToInstalledClient()
    {
        // NUnit already has server Harmony loaded. Resolve the client version separately.
        var bep = Path.Combine(Environment.GetEnvironmentVariable("WARPEDTUSHONKA_TEST_SPT_PATH")!, "BepInEx");
        var context = new AssemblyLoadContext("WarpedTushonka client", isCollectible: true);
        context.Resolving += (loader, name) =>
        {
            foreach (var directory in new[] { "core", "interop", "plugins/sptushonka" })
            {
                var path = Path.Combine(bep, directory, name.Name + ".dll");
                if (File.Exists(path)) return loader.LoadFromAssemblyPath(path);
            }
            return null;
        };
        try
        {
            context.LoadFromAssemblyPath(Path.Combine(bep, "core/0Harmony.dll"));
            var plugin = context.LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, "Liquidwarp-WarpedTushonka.Client.dll"));
            var interop = context.LoadFromAssemblyPath(Path.Combine(bep, "core/Il2CppInterop.Common.dll"));
            var pointer = interop.GetType("Il2CppInterop.Common.Il2CppInteropUtils", true)!
                .GetMethod("GetIl2CppMethodInfoPointerFieldForGeneratedMethod")!;
            var targets = new List<string>();
            foreach (var patch in plugin.GetTypes().Where(t => t.BaseType?.FullName == "SPTushonka.Reflection.Patching.ModulePatch"))
            {
                var resolve = patch.GetMethod("GetTargetMethod", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var target = (MethodInfo)resolve.Invoke(RuntimeHelpers.GetUninitializedObject(patch), null)!;
                Assert.That(pointer.Invoke(null, [target]), Is.Not.Null, patch.Name);
                var prefix = patch.GetMethod("Prefix", BindingFlags.Public | BindingFlags.Static)!;
                Assert.That(prefix.CustomAttributes.Select(a => a.AttributeType.Name), Does.Contain("PatchPrefixAttribute"));
                Assert.That(prefix.ReturnType, Is.EqualTo(typeof(bool)));
                var args = prefix.GetParameters();
                Assert.That(args[0].Name, Is.EqualTo("__instance"));
                Assert.That(args[0].ParameterType, Is.EqualTo(target.DeclaringType));
                if (target.ReturnType == typeof(bool))
                {
                    Assert.That(args[1].Name, Is.EqualTo("__result"));
                    Assert.That(args[1].ParameterType, Is.EqualTo(typeof(bool).MakeByRefType()));
                }
                else if (target.GetParameters() is [var power] && power.ParameterType == typeof(bool))
                {
                    Assert.That(args[1].Name, Is.EqualTo(power.Name));
                    Assert.That(args[1].ParameterType, Is.EqualTo(power.ParameterType));
                }
                var parameters = string.Join(", ", target.GetParameters().Select(p => p.ParameterType.Name));
                targets.Add($"{target.DeclaringType!.FullName}.{target.Name}({parameters})");
            }
            Assert.That(targets, Is.EquivalentTo(new[]
            {
                "EFT.UI.FuelSelectionCell.UpdateDetails()",
                "EFT.Hideout.GeneratorBehaviour.SetSwitchedStatus(Boolean)",
                "EFT.Hideout.AirFilteringUnitBehaviour.EnergyGenerationChanged(Boolean)",
                "EFT.Hideout.GeneratorBehaviour.Work(Single)", "EFT.Hideout.AirFilteringUnitBehaviour.Update(Single)"
            }));
        }
        finally { context.Unload(); }
    }
}
