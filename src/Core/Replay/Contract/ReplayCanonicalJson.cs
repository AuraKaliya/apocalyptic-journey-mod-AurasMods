using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Replay.Contract;

internal static class ReplayCanonicalJson
{
    [ThreadStatic] private static JsonSerializer? serializer;
    private static JsonSerializer Serializer => serializer ??= JsonSerializer.Create(new JsonSerializerSettings
    {
        Culture = CultureInfo.InvariantCulture,
        DateParseHandling = DateParseHandling.None,
        FloatFormatHandling = FloatFormatHandling.String,
        Formatting = Formatting.None,
        NullValueHandling = NullValueHandling.Include,
        DefaultValueHandling = DefaultValueHandling.Include
    });
    internal static byte[] SerializeUtf8(object value)
    {
        var token = value == null ? JValue.CreateNull() : JToken.FromObject(value, Serializer);
        var normalized = Normalize(token);
        return Encoding.UTF8.GetBytes(normalized.ToString(Formatting.None));
    }

    internal static T Clone<T>(T value) where T : class, new()
    {
        if (value == null) return new T();
        var json = Encoding.UTF8.GetString(SerializeUtf8(value));
        return JsonConvert.DeserializeObject<T>(json) ?? new T();
    }

    internal static string Sha256(object value) => Sha256(SerializeUtf8(value));

    internal static string Sha256(byte[] value)
    {
        using var hash = SHA256.Create();
        return string.Concat(hash.ComputeHash(value ?? Array.Empty<byte>()).Select(item => item.ToString("x2")));
    }

    private static JToken Normalize(JToken token)
    {
        if (token is JObject obj)
        {
            var result = new JObject();
            foreach (var property in obj.Properties().OrderBy(item => item.Name, StringComparer.Ordinal))
            {
                result.Add(property.Name, Normalize(property.Value));
            }
            return result;
        }

        if (token is JArray array)
        {
            return new JArray(array.Select(Normalize));
        }

        return token.DeepClone();
    }
}
