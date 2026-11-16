using System;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;

internal static class BindingSourceIdentity
{
    internal static JObject Describe(MethodInfo method)
    {
        using var hash = SHA256.Create();
        return new JObject { ["assembly"] = method.Module.Assembly.GetName().Name, ["type"] = method.DeclaringType!.FullName,
            ["method"] = method.Name, ["token"] = method.MetadataToken,
            ["ilHash"] = BitConverter.ToString(hash.ComputeHash(method.GetMethodBody()?.GetILAsByteArray() ?? Array.Empty<byte>())).Replace("-", "").ToLowerInvariant(),
            ["targetType"] = null, ["invocationCount"] = 1 };
    }
    internal static bool LuaWrapperMatches(JToken? captured, Assembly assembly)
    {
        if (captured is not JObject source || (string?)source["assembly"] != "Witch" || source["token"]?.Type != JTokenType.Integer) return false;
        MethodInfo? method;
        try { method = assembly.ManifestModule.ResolveMethod((int)source["token"]!) as MethodInfo; }
        catch (ArgumentException) { return false; }
        if (method == null || method.IsStatic || method.DeclaringType?.DeclaringType?.FullName != "VisualScriptExecutor") return false;
        var actual = Describe(method); actual["targetType"] = method.DeclaringType.FullName;
        if (!Matches(source, actual)) return false;
        var il = method.GetMethodBody()?.GetILAsByteArray();
        if (il == null || il.Length != 14 || il[0] != 0x03 || il[1] != 0x02 || il[2] != 0x7b || (il[7] != 0x28 && il[7] != 0x6f) || il[12] != 0x26 || il[13] != 0x2a) return false;
        var field = method.Module.ResolveField(BitConverter.ToInt32(il, 3)); var call = method.Module.ResolveMethod(BitConverter.ToInt32(il, 8));
        return field?.FieldType.FullName == "XLua.LuaFunction" && call?.DeclaringType?.FullName == "VisualScriptExecutor" && call.Name == "CallLuaFunc";
    }
    internal static bool Matches(JToken? captured, JObject actual)
        => captured is JObject source && new[] { "assembly", "type", "method", "token", "ilHash", "targetType", "invocationCount" }
            .All(key => source.ContainsKey(key) && JToken.DeepEquals(source[key], actual[key]));
}
