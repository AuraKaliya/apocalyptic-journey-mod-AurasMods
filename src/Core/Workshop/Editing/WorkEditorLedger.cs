using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop;

// One private document owns the stacks and their immutable content. Files for releases never reference it.
internal sealed class WorkEditorLedger
{
    internal const int Limit = 40;
    private const int CompressedLimit = 16 * 1024 * 1024;
    private readonly WorkKind kind;
    private readonly JObject values;
    internal readonly JObject Data;
    internal WorkEditorLedger(WorkKind kind,JObject data)
    {
        this.kind = kind; Data = data;
        values = data["values"] as JObject ?? new JObject();
        if (data["values"] == null) data["values"] = values;
        if (data["values"] is not JObject || data["undo"] is not JArray || data["redo"] is not JArray)
            throw new InvalidDataException("个人编辑历史的正文或撤销栈损坏。");
    }
    internal static JObject Empty(WorkDraft draft) => new()
    {
        ["version"] = 1, ["resource"] = draft.Resource.ToString(), ["kind"] = draft.Kind.ToString(), ["local"] = draft.LocalId,
        ["savedRevision"] = draft.Revision.Value, ["active"] = true, ["values"] = new JObject(), ["undo"] = new JArray(), ["redo"] = new JArray()
    };
    internal string Current { get => WorkFormat.RequiredText(Data,"current"); set => Data["current"] = value; }
    internal string Baseline { get => WorkFormat.RequiredText(Data,"baseline"); set => Data["baseline"] = value; }
    internal JArray Undo => (JArray)Data["undo"]!;
    internal JArray Redo => (JArray)Data["redo"]!;
    internal long SavedRevision => (long)Data["savedRevision"]!;
    internal string Add(WorkContent content)
    {
        var encoded = WorkFormat.WriteContent(content);
        byte[] bytes = WorkFormat.Encode(encoded);
        WorkFormat.ReadContent(encoded, kind);
        string key = AtomicFileStore.Digest(bytes);
        if (values[key] != null) return key;
        using var output = new MemoryStream();
        using (var zip = new GZipStream(output, CompressionLevel.Fastest, true)) zip.Write(bytes, 0, bytes.Length);
        values[key] = Convert.ToBase64String(output.ToArray());
        return key;
    }
    internal WorkContent Get(string key)
    {
        if (key.Length != 64 || values[key]?.Type != JTokenType.String) throw new InvalidDataException("编辑历史缺少指定原稿。");
        string encoded = (string)values[key]!;
        if (encoded.Length > (WorkFormat.MaxBytes + 65536) * 4L / 3 + 4) throw new InvalidDataException("编辑历史原稿过大。");
        using var bytes = new MemoryStream(Convert.FromBase64String(encoded), false);
        using var zip = new GZipStream(bytes, CompressionMode.Decompress);
        using var content = new MemoryStream();
        var block = new byte[8192]; int n;
        while ((n = zip.Read(block, 0, block.Length)) > 0)
        {
            if (content.Length + n > WorkFormat.MaxBytes) throw new InvalidDataException("编辑历史原稿解压后过大。");
            content.Write(block, 0, n);
        }
        var raw = content.ToArray();
        if (AtomicFileStore.Digest(raw) != key) throw new InvalidDataException("编辑历史原稿摘要不符。");
        return WorkFormat.ReadContent(WorkFormat.Decode(raw), kind);
    }
    internal void Check(WorkDraft source)
    {
        if ((int?)Data["version"] != 1 || (string?)Data["local"] != source.LocalId ||
            (string?)Data["resource"] != source.Resource.ToString() || (string?)Data["kind"] != kind.ToString() ||
            Data["savedRevision"]?.Type != JTokenType.Integer || SavedRevision < 0 || Data["active"]?.Type != JTokenType.Boolean ||
            Undo.Count > Limit || Redo.Count > Limit || Undo.Concat(Redo).Any(v => v.Type != JTokenType.String))
            throw new InvalidDataException("工作区的版本、作品身份、基准修订或历史栈不匹配。");
        string[] keys = Keys();
        if (keys.Any(k => k.Length != 64 || values[k]?.Type != JTokenType.String))
            throw new InvalidDataException("工作区包含失效的撤销记录。");
        CheckSize();
    }
    private string[] Keys() => new[]{Current,Baseline}.Concat(Undo.Concat(Redo).Select(k => (string)k!)).Distinct(StringComparer.Ordinal).ToArray();
    internal void Compact()
    {
        var retained = Keys().ToHashSet(StringComparer.Ordinal);
        foreach (var value in values.Properties().Where(v => !retained.Contains(v.Name)).ToArray()) value.Remove();
        CheckSize();
    }
    private void CheckSize()
    {
        if (values.Count > Limit * 2 + 2 || values.Properties().Sum(p => (long)(((string?)p.Value)?.Length ?? 0)) > (CompressedLimit + 2L) / 3 * 4)
            throw new InvalidDataException("编辑历史超出 16 MiB 容量，未写入这次修改。");
    }
    internal void Push(JArray stack,string id)
    {
        if (stack.Count == Limit) stack.RemoveAt(0);
        stack.Add(id);
    }
    internal static JObject ViewData(WorkEditorView view)
    {
        if (view == null || view.Page == null || view.Page.Length > 64 || view.Selected == null || view.Selected.Count > 1024 ||
            view.Selected.Any(s => s == null || s.Length > 128) || view.Fields == null || view.Fields.Count > 4352 ||
            view.Fields.Any(p => p.Key.Length > 320 || p.Value == null || p.Value.Length > 8192))
            throw new InvalidDataException("编辑器视图或待输入字段超出范围。");
        return new JObject { ["page"] = view.Page, ["selected"] = new JArray(view.Selected),
            ["fields"] = new JObject(view.Fields.OrderBy(p => p.Key,StringComparer.Ordinal).Select(p => new JProperty(p.Key,p.Value))) };
    }
    internal static string Stamp(JObject data) => AtomicFileStore.Key(data.ToString(Formatting.None));
    internal bool MatchesSaved(WorkDraft actual) => actual.Revision.Value == SavedRevision && (SavedRevision == 0 ||
        AtomicFileStore.Digest(WorkFormat.Encode(WorkFormat.WriteContent(actual.Content))) == Baseline);

    internal WorkEditSession State(WorkDraft id,Revision generation)
    {
        var view = Data["view"] as JObject ?? throw new InvalidDataException("缺少编辑器视图。");
        var fields = view["fields"] as JObject ?? throw new InvalidDataException("编辑器视图字段损坏。");
        var ui = new WorkEditorView { Page = WorkFormat.RequiredText(view,"page"), Selected = WorkFormat.Array(view,"selected").Select(x =>
            x.Type == JTokenType.String ? (string)x! : throw new InvalidDataException("编辑器选区损坏。")).ToList(),
            Fields = fields.Properties().ToDictionary(p => p.Name,p => WorkFormat.RequiredText(fields,p.Name),StringComparer.Ordinal) };
        ViewData(ui);
        var draft = new WorkDraft(kind,id.LocalId,id.Resource,new Revision(SavedRevision),Get(Current),id.HasImportOriginal||Data["incoming"] is JObject);
        return new WorkEditSession(draft,ui,generation,Stamp(Data),SavedRevision == 0 || Current != Baseline,Undo.Count > 0,Redo.Count > 0,!MatchesSaved(id));
    }
}
