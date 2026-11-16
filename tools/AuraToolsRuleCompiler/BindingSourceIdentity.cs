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
    internal static bool Matches(JToken? captured, JObject actual)
        => captured is JObject source && new[] { "assembly", "type", "method", "token", "ilHash", "targetType", "invocationCount" }
            .All(key => source.ContainsKey(key) && JToken.DeepEquals(source[key], actual[key]));
}
