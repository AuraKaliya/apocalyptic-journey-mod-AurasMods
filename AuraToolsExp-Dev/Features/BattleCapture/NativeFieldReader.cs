using System;
using System.Reflection;

namespace AuraToolsExp.Dll.Features.BattleCapture;

/// <summary>Never invokes native getters: several are modifiable hooks or lazy initializers.</summary>
internal static class NativeFieldReader
{
    public static bool IsFrameworkCollection(object value)
    {
        var assembly = value.GetType().Assembly;
        return value is Array || assembly == typeof(System.Collections.Generic.List<>).Assembly ||
            assembly == typeof(System.Collections.Generic.HashSet<>).Assembly ||
            assembly == typeof(System.Collections.ObjectModel.ObservableCollection<>).Assembly;
    }
    public static bool TryRead(object source, string name, out object? value)
    {
        var staticType = source as Type;
        for (var type = staticType ?? source.GetType(); type != null; type = type.BaseType)
        {
            var flags = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic |
                (staticType != null ? BindingFlags.Static : BindingFlags.Instance);
            var field = type.GetField(name, flags) ?? type.GetField("<" + name + ">k__BackingField", flags);
            if (field == null) continue;
            value = field.GetValue(staticType == null ? source : null);
            return true;
        }
        value = null;
        return false;
    }
}
