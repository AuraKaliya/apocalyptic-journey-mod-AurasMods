using System;
using System.Linq;
using System.Reflection;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

namespace AuraToolsExp.Dll.Features.BattleCapture;

internal sealed partial class NativeCapturePass
{
    private void CaptureCompilerStatics()
    {
        var assembly = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "AllScripts");
        // A captured singleton target proves this generated type is already live.
        // Do not enumerate/read arbitrary game static fields or execute their initializers.
        foreach (var name in entities.Values.Where(e => e.Definition == "native:Closure").Select(e => e.Fields["type"].AsText()).Distinct().ToArray())
        {
            var type = assembly.GetType(name); if (type == null || !CilClosureBindings.IsStatelessSingleton(type)) continue;
            var prefix = CilStaticCells.FieldPrefix + type.Module.ModuleVersionId.ToString("N") + "/" + type.MetadataToken + "/";
            foreach (var field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (field.Name != "<>9" && !typeof(Delegate).IsAssignableFrom(field.FieldType)) continue;
                var value = field.GetValue(null); adventure[prefix + field.Name] = StateValue.Reference(value == null ? 0 : CapturedObject(value, 1, 0));
            }
        }
    }
}
