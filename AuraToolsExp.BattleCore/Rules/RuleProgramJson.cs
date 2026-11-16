using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public static class RuleProgramJson
{
    public const int MaximumRecordBytes = 4 * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    public static byte[] Encode(RuleProgram program)
    {
        var instructions = new JArray();
        foreach (var op in program.Instructions)
            instructions.Add(new JObject
            {
                ["code"] = op.Code.ToString(), ["output"] = op.Output, ["input"] = op.Input, ["other"] = op.Other,
                ["key"] = op.Key, ["target"] = op.Target, ["value"] = op.Value == null ? JValue.CreateNull() : EncodeValue(op.Value),
                ["zone"] = op.Zone.ToString(), ["minimum"] = op.Minimum, ["maximum"] = op.Maximum,
                ["ordered"] = op.Ordered, ["canCancel"] = op.CanCancel, ["arguments"] = new JArray(op.Arguments)
            });
        var result = new JObject
        {
            ["schema"] = "aura.rule-program.v" + program.SchemaVersion, ["id"] = program.Id, ["fingerprint"] = program.Fingerprint,
            ["parameters"] = new JArray(program.Parameters), ["instructions"] = instructions,
            ["calls"] = new JArray(Dependencies(program, RuleCode.Call)), ["primitives"] = new JArray(Dependencies(program, RuleCode.Invoke))
        };
        var bytes = Utf8.GetBytes(result.ToString(Formatting.None));
        if (bytes.Length > MaximumRecordBytes) throw new InvalidDataException("Rule program exceeds its transport limit.");
        return bytes;
    }
    public static RuleProgram Decode(byte[] bytes)
    {
        var root = StrictObject(bytes, MaximumRecordBytes);
        Keys(root, "schema", "id", "fingerprint", "parameters", "instructions", "calls", "primitives");
        var schema = Text(root, "schema");
        if (schema != "aura.rule-program.v1" && schema != "aura.rule-program.v2" && schema != "aura.rule-program.v3" && schema != "aura.rule-program.v4" && schema != "aura.rule-program.v5" && schema != "aura.rule-program.v6" && schema != "aura.rule-program.v7" && schema != "aura.rule-program.v8" && schema != "aura.rule-program.v9" && schema != "aura.rule-program.v10") throw new InvalidDataException("Unsupported rule program schema.");
        var code = Array(root, "instructions");
        if (code.Count > 65536) throw new InvalidDataException("Too many rule instructions.");
        var instructions = new List<RuleInstruction>();
        foreach (var token in code)
        {
            var op = token as JObject ?? throw new InvalidDataException("Instruction must be an object.");
            Keys(op, "code", "output", "input", "other", "key", "target", "value", "zone", "minimum", "maximum", "ordered", "canCancel", "arguments");
            instructions.Add(new RuleInstruction(EnumValue<RuleCode>(op, "code"), Text(op, "output"), Text(op, "input"), Text(op, "other"),
                Text(op, "key"), Int32(op, "target"), op["value"]!.Type == JTokenType.Null ? null : DecodeValue(op["value"] as JObject ?? throw new InvalidDataException("Invalid literal.")),
                EnumValue<CardZoneKind>(op, "zone"), Int32(op, "minimum"), Int32(op, "maximum"), Boolean(op, "ordered"), Boolean(op, "canCancel"), Strings(op, "arguments")));
        }
        var program = new RuleProgram(Text(root, "id"), Strings(root, "parameters"), instructions);
        if (schema != "aura.rule-program.v" + program.SchemaVersion) throw new InvalidDataException("Instruction set differs from its declared schema.");
        if (Text(root, "fingerprint") != program.Fingerprint || !Strings(root, "calls").SequenceEqual(Dependencies(program, RuleCode.Call)) ||
            !Strings(root, "primitives").SequenceEqual(Dependencies(program, RuleCode.Invoke))) throw new InvalidDataException("Program content or dependency declarations differ.");
        return program;
    }
    private static string[] Dependencies(RuleProgram program, RuleCode code) => program.Instructions.Where(x => x.Code == code || code == RuleCode.Call && (x.Code == RuleCode.BindDelegate || x.Code == RuleCode.TryCall && x.Input.Length == 0) || code == RuleCode.Invoke && x.Code == RuleCode.DeferInvoke).Select(x => x.Key).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray();
    internal static JObject StrictObject(byte[] bytes, int maximumBytes)
    {
        if (bytes == null || bytes.Length == 0 || bytes.Length > maximumBytes) throw new InvalidDataException("Invalid JSON record length.");
        string text;
        try { text = Utf8.GetString(bytes); } catch (DecoderFallbackException error) { throw new InvalidDataException("Invalid UTF-8.", error); }
        try
        {
            using (var scan = new JsonTextReader(new StringReader(text)) { DateParseHandling = DateParseHandling.None, MaxDepth = 64, SupportMultipleContent = true })
                while (scan.Read()) if (scan.TokenType == JsonToken.Comment || scan.TokenType == JsonToken.Undefined || scan.TokenType == JsonToken.StartConstructor ||
                    (scan.TokenType == JsonToken.String || scan.TokenType == JsonToken.PropertyName) && scan.QuoteChar != '"')
                    throw new InvalidDataException("Non-JSON syntax is not allowed in rule data.");
            using var reader = new JsonTextReader(new StringReader(text)) { DateParseHandling = DateParseHandling.None, FloatParseHandling = FloatParseHandling.Decimal, MaxDepth = 64 };
            var value = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            if (reader.Read()) throw new InvalidDataException("Trailing JSON content.");
            return value;
        }
        catch (JsonException error) { throw new InvalidDataException("Invalid rule JSON.", error); }
    }
    internal static void Keys(JObject value, params string[] expected)
    {
        if (!new HashSet<string>(value.Properties().Select(x => x.Name), StringComparer.Ordinal).SetEquals(expected)) throw new InvalidDataException("Unexpected or missing JSON fields.");
    }
    internal static string Text(JObject value, string key)
    {
        var token = value[key];
        if (token?.Type != JTokenType.String) throw new InvalidDataException("Expected string: " + key);
        var text = (string)token!;
        if (text.Length > 65536) throw new InvalidDataException("String exceeds rule limit.");
        return text;
    }
    internal static long Integer(JObject value, string key)
    {
        if (value[key]?.Type != JTokenType.Integer) throw new InvalidDataException("Expected exact integer: " + key);
        try { return (long)value[key]!; } catch (Exception error) when (error is OverflowException || error is InvalidCastException) { throw new InvalidDataException("Integer exceeds signed 64-bit range.", error); }
    }
    internal static int Int32(JObject value, string key)
    { var number = Integer(value, key); if (number < int.MinValue || number > int.MaxValue) throw new InvalidDataException("Integer exceeds signed 32-bit range."); return (int)number; }
    private static bool Boolean(JObject value, string key)
    { if (value[key]?.Type != JTokenType.Boolean) throw new InvalidDataException("Expected boolean: " + key); return (bool)value[key]!; }
    internal static JArray Array(JObject value, string key) => value[key] as JArray ?? throw new InvalidDataException("Expected array: " + key);
    private static string[] Strings(JObject value, string key)
    {
        var array = Array(value, key);
        if (array.Count > 65536 || array.Any(x => x.Type != JTokenType.String)) throw new InvalidDataException("Invalid string array.");
        return array.Select(x => (string)x!).ToArray();
    }
    private static T EnumValue<T>(JObject value, string key) where T : struct, Enum
    {
        var name = Text(value, key);
        if (!Enum.TryParse<T>(name, out var result) || !Enum.IsDefined(typeof(T), result) || result.ToString() != name) throw new InvalidDataException("Unknown enum value: " + key);
        return result;
    }
    internal static JObject EncodeValue(StateValue value)
    {
        var result = new JObject { ["kind"] = value.Kind.ToString() };
        result["data"] = value.Kind switch
        {
            StateValueKind.Boolean => new JValue(value.AsBoolean()), StateValueKind.Int32 => new JValue(value.AsInt32()), StateValueKind.Int64 => new JValue(value.AsInt64()),
            StateValueKind.Float32 => new JValue(value.AsFloat32Bits().ToString("X8", CultureInfo.InvariantCulture)),
            StateValueKind.Float64=>new JValue(value.AsFloat64Bits().ToString("X16",CultureInfo.InvariantCulture)),
            StateValueKind.Text or StateValueKind.Symbol => new JValue(value.AsText()), StateValueKind.EntityReference => new JValue(value.AsReference()),
            StateValueKind.ReferenceList => new JArray(value.AsReferences()), _ => throw new InvalidDataException("Unsupported state literal.")
        };
        return result;
    }
    internal static StateValue DecodeValue(JObject value)
    {
        Keys(value, "kind", "data"); var kind = EnumValue<StateValueKind>(value, "kind");
        switch (kind)
        {
            case StateValueKind.Boolean: return StateValue.Boolean(Boolean(value, "data"));
            case StateValueKind.Int32: return StateValue.Int32(Int32(value, "data"));
            case StateValueKind.Int64: return StateValue.Int64(Integer(value, "data"));
            case StateValueKind.Float32:
                var hex = Text(value, "data");
                if (hex.Length != 8 || !uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var bits)) throw new InvalidDataException("Invalid float32 bit pattern.");
                return StateValue.Float32Bits(unchecked((int)bits));
            case StateValueKind.Float64:
                var wide=Text(value,"data");if(wide.Length!=16||!ulong.TryParse(wide,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out var doubleBits)||wide!=doubleBits.ToString("X16",CultureInfo.InvariantCulture))throw new InvalidDataException("Invalid Float64 bit pattern.");return StateValue.Float64Bits(unchecked((long)doubleBits));
            case StateValueKind.Text: return StateValue.Text(Text(value, "data"));
            case StateValueKind.Symbol: return StateValue.Symbol(Text(value, "data"));
            case StateValueKind.EntityReference: return StateValue.Reference(Integer(value, "data"));
            case StateValueKind.ReferenceList:
                var values = Array(value, "data");
                if (values.Count > 65536 || values.Any(x => x.Type != JTokenType.Integer)) throw new InvalidDataException("Invalid reference list.");
                return StateValue.References(values.Select(x => (long)x));
            default: throw new InvalidDataException("Unsupported state literal.");
        }
    }
}
