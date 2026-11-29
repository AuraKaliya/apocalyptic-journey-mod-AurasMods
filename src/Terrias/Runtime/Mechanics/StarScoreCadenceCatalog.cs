using Terrias.Dll.Infrastructure;
using TextCatalog = Terrias.Dll.Infrastructure.TerriasTextCatalog;
using System.Collections.Generic;
using System.Linq;

namespace Terrias.Dll.Mechanics;

public sealed class StarScoreCadenceInfo
{
    public StarScoreCadenceInfo(string pattern, string combination, string title, string effect, bool isDefault = false)
    {
        Pattern = pattern ?? "";
        titleSource = title ?? "";
        effectSource = effect ?? "";
        IsDefault = isDefault;
    }

    public string Pattern { get; }

    private readonly string titleSource;
    private readonly string effectSource;

    public string Combination => StarScoreCadenceCatalog.CombinationForPattern(Pattern)
        + (IsDefault && Pattern.Length < 3 ? TextCatalog.Text("其它") : "");

    public string Title => TextCatalog.Text(titleSource);

    public string Effect => TextCatalog.Text(effectSource);

    public bool IsDefault { get; }

    public string DisplayText => Combination + "\uff1a" + Title + "\u3002" + Effect;
}

public static class StarScoreCadenceCatalog
{
    private static readonly StarScoreNote[] NoteOrder =
    {
        StarScoreNote.Opening,
        StarScoreNote.Sustain,
        StarScoreNote.Turn,
        StarScoreNote.Close
    };

    private static readonly Dictionary<string, StarScoreCadenceInfo> NamedCadences = new()
    {
        [StarScoreNoteCodes.Opening + StarScoreNoteCodes.Opening + StarScoreNoteCodes.Opening] =
            Create("SSS", TextCatalog.Text("急板"), TextCatalog.Text("友方全体余音+1；友方全体抽2张牌")),
        [StarScoreNoteCodes.Sustain + StarScoreNoteCodes.Sustain + StarScoreNoteCodes.Sustain] =
            Create("UUU", TextCatalog.Text("长音"), TextCatalog.Text("友方全体护盾翻倍；友方全体正面Buff层数+2")),
        [StarScoreNoteCodes.Turn + StarScoreNoteCodes.Turn + StarScoreNoteCodes.Turn] =
            Create("TTT", TextCatalog.Text("失调"), TextCatalog.Text("敌方全体所有负面Buff层数翻倍")),
        [StarScoreNoteCodes.Close + StarScoreNoteCodes.Close + StarScoreNoteCodes.Close] =
            Create("CCC", TextCatalog.Text("终止式"), TextCatalog.Text("对敌方全体造成1+友方全体Buff种类总数*敌方全体Buff种类总数伤害")),
        [StarScoreNoteCodes.Opening + StarScoreNoteCodes.Sustain + StarScoreNoteCodes.Turn] =
            Create("SUT", TextCatalog.Text("调律"), TextCatalog.Text("自身余音+1；友方全体余音+1")),
        [StarScoreNoteCodes.Sustain + StarScoreNoteCodes.Turn + StarScoreNoteCodes.Close] =
            Create("UTC", TextCatalog.Text("合奏"), TextCatalog.Text("自身获得友方全体Buff种类总数层超凡")),
        [StarScoreNoteCodes.Turn + StarScoreNoteCodes.Sustain + StarScoreNoteCodes.Opening] =
            Create("TUS", TextCatalog.Text("回时"), TextCatalog.Text("友方全体获得30层重生"))
    };

    public static IReadOnlyList<StarScoreCadenceInfo> CandidatesForPrefix(IReadOnlyList<StarScoreNote> notes)
    {
        var prefix = NormalizePrefix(notes);
        if (prefix.Count >= 3)
        {
            return new[] { Resolve(prefix) };
        }

        if (prefix.Count == 2)
        {
            return NoteOrder
                .Select(note => Resolve(prefix.Concat(new[] { note }).ToList()))
                .ToList();
        }

        if (prefix.Count == 1)
        {
            var prefixPattern = StarScoreNoteCodes.PatternFromNotes(prefix);
            var named = NamedCadences.Values
                .Where(cadence => cadence.Pattern.StartsWith(prefixPattern, System.StringComparison.Ordinal))
                .OrderBy(cadence => cadence.Pattern, System.StringComparer.Ordinal)
                .ToList();
            named.Add(DefaultForPrefix(prefix));
            return named;
        }

        var all = NamedCadences.Values
            .OrderBy(cadence => cadence.Pattern, System.StringComparer.Ordinal)
            .ToList();
        all.Add(DefaultForPrefix(prefix));
        return all;
    }

    public static StarScoreCadenceInfo Resolve(IReadOnlyList<StarScoreNote> notes)
    {
        var normalized = NormalizePrefix(notes);
        var pattern = StarScoreNoteCodes.PatternFromNotes(normalized);
        return NamedCadences.TryGetValue(pattern, out var cadence)
            ? cadence
            : DefaultForPattern(pattern);
    }

    public static string CurrentStateText(IReadOnlyList<StarScoreNote> notes)
    {
        var normalized = NormalizePrefix(notes);
        if (normalized.Count == 0)
        {
            return TextCatalog.Text("无");
        }

        return string.Join("", normalized.Select(DisplayName));
    }

    public static string DisplayName(StarScoreNote note)
    {
        return note switch
        {
            StarScoreNote.Opening => TextCatalog.Text("启"),
            StarScoreNote.Sustain => TextCatalog.Text("承"),
            StarScoreNote.Turn => TextCatalog.Text("转"),
            StarScoreNote.Close => TextCatalog.Text("合"),
            _ => ""
        };
    }

    private static StarScoreCadenceInfo Create(string pattern, string title, string effect)
    {
        return new StarScoreCadenceInfo(pattern, CombinationForPattern(pattern), title, effect);
    }

    private static StarScoreCadenceInfo DefaultForPattern(string pattern)
    {
        return new StarScoreCadenceInfo(
            pattern,
            string.IsNullOrWhiteSpace(pattern) ? TextCatalog.Text("其它") : CombinationForPattern(pattern),
            TextCatalog.Text("三声和弦"),
            TextCatalog.Text("友方全体抽1张牌"),
            isDefault: true);
    }

    private static StarScoreCadenceInfo DefaultForPrefix(IReadOnlyList<StarScoreNote> prefix)
    {
        var pattern = StarScoreNoteCodes.PatternFromNotes(prefix);
        var combination = string.IsNullOrWhiteSpace(pattern)
            ? TextCatalog.Text("其它")
            : TextCatalog.Text("{0}其它", CombinationForPattern(pattern));
        return new StarScoreCadenceInfo(
            pattern,
            combination,
            TextCatalog.Text("三声和弦"),
            TextCatalog.Text("友方全体抽1张牌"),
            isDefault: true);
    }

    internal static string CombinationForPattern(string pattern)
    {
        return string.Join("", (pattern ?? "").Select(NoteNameForCode));
    }

    private static string NoteNameForCode(char code)
    {
        return code switch
        {
            'S' => TextCatalog.Text("启"),
            'U' => TextCatalog.Text("承"),
            'T' => TextCatalog.Text("转"),
            'C' => TextCatalog.Text("合"),
            _ => ""
        };
    }

    private static List<StarScoreNote> NormalizePrefix(IReadOnlyList<StarScoreNote>? notes)
    {
        return notes == null
            ? new List<StarScoreNote>()
            : notes.Take(3).ToList();
    }
}
