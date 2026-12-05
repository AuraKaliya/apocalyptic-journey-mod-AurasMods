using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Hosting.Modules;

internal sealed partial class RuntimeDiagnostics
{
    private const string FileKind = "Aura.Core.LocalLog.1";
    private readonly string detailRoot;
    private readonly string startedAt = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
    private long privateSequence;
    private sealed class LogLine
    {
        internal string Path = "", Owner = "", Text = "";
        internal long Number;
        internal int Retained;
        internal bool Measure;
    }
    private sealed class Batch
    {
        internal string Path = "", Owner = "";
        internal byte[] Bytes = Array.Empty<byte>();
        internal long? Offset;
        internal int Retained;
        internal bool Measure;
    }
    private readonly Queue<LogLine> detailQueue = new();
    private readonly Dictionary<string,(long First,long Last,long Count,LogLine Original)> detailGaps = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,Batch> detailRetries = new(StringComparer.OrdinalIgnoreCase);
    private string DetailFile(JournalOptions policy)
    {
        string name = policy.Name.Trim().Replace("{date}", startedAt).Replace("{mod}", "AuraTools");
        if (name.Length < 1 || name.Length > 80 || name != Path.GetFileName(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.EndsWith(".", StringComparison.Ordinal) || name.EndsWith(" ", StringComparison.Ordinal) ||
            new[] { "CON", "AUX", "PRN", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
                "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" }.Contains(name.Split('.')[0], StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("日志文件名无效。");
        if (!name.EndsWith(".log", StringComparison.OrdinalIgnoreCase)) name += ".log";
        return AtomicFileStore.Resolve(detailRoot, AtomicFileStore.Key(policy.Owner).Substring(0, 16) + "/" + name);
    }
    private static string BoundText(string? text, int length) => text == null ? "" : text.Length <= length ? text : text.Substring(0, length);
    private void PrivateEntry(string source, Severity severity, string tag, string text, string stack)
    {
        if (options.PrivateFile.Length == 0) return;
        long number = ++privateSequence;
        detailQueue.Enqueue(new LogLine { Number = number, Path = options.PrivateFile, Owner = options.Owner, Retained = options.Retained,
            Measure = options.Performance && source != "Performance", Text = JsonConvert.SerializeObject(new
            { utc = DateTime.UtcNow, runtime = runtimeId, generation, number, source, level = severity.ToString(),
                tag = BoundText(tag, 256), message = BoundText(text, 16384), stack = BoundText(stack, 4096) }) });
        TrimPrivate();
    }
    private void TrimPrivate()
    {
        while (detailQueue.Count > options.Capacity)
        {
            var line = detailQueue.Dequeue();
            detailGaps.TryGetValue(line.Path, out var previous);
            detailGaps[line.Path] = (previous.Count == 0 ? line.Number : previous.First, line.Number, previous.Count + 1, line);
            journal = "写盘队列已截断";
        }
    }
    private string privateIssue = "", preferenceIssue = "";
    private void SavePrivate()
    {
        if (detailRetries.Count == 0 && detailQueue.Count == 0 && detailGaps.Count == 0) return;
        privateIssue = "";
        var ready = detailQueue.Where(l => !detailRetries.ContainsKey(l.Path)).GroupBy(l => l.Path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        foreach (var p in detailGaps.Keys.Where(p => !detailRetries.ContainsKey(p)))
            if (!ready.ContainsKey(p)) ready.Add(p, new List<LogLine>());
        int held = detailQueue.Count;
        for (int i = 0; i < held; i++) { var line = detailQueue.Dequeue(); if (!ready.ContainsKey(line.Path)) detailQueue.Enqueue(line); }
        foreach (var group in ready)
        {
            detailGaps.TryGetValue(group.Key, out var gap);
            var origin = group.Value.Count == 0 ? gap.Original : group.Value[0];
            var joined = new StringBuilder();
            if (gap.Count > 0)
                joined.AppendLine(JsonConvert.SerializeObject(new { runtime = runtimeId, generation, kind = "journal-gap", from = gap.First, through = gap.Last, count = gap.Count }));
            foreach (var line in group.Value) joined.AppendLine(line.Text);
            detailRetries[group.Key] = new Batch { Path = group.Key, Owner = origin.Owner, Bytes = AtomicFileStore.Utf8(joined.ToString()),
                Retained = origin.Retained, Measure = group.Value.Any(l => l.Measure) };
            detailGaps.Remove(group.Key);
        }
        foreach (var batch in detailRetries.Values.ToArray())
        {
            try
            {
                var watch = Stopwatch.StartNew();
                AppendBatch(batch);
                detailRetries.Remove(batch.Path);
                PruneOwnedFiles(batch);
                if (batch.Measure && options.Performance && options.Owner == batch.Owner && options.PrivateFile == batch.Path && options.Enabled && options.Minimum <= Severity.Info)
                    PrivateEntry("Performance", Severity.Info, "flush", watch.Elapsed.TotalMilliseconds.ToString("0.###", CultureInfo.InvariantCulture) + " ms，" + batch.Bytes.Length + " bytes", "");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            { privateIssue = "本机详细日志写入失败 " + ex.GetType().Name; }
        }
    }

    private static string Header(string owner) => new JObject { ["format"] = FileKind, ["owner"] = owner }.ToString(Formatting.None);
    private static bool Owned(Stream file, string owner)
    {
        file.Position = 0;
        var bytes = AtomicFileStore.Utf8(Header(owner) + "\n");
        for (int i = 0; i < bytes.Length; i++) if (file.ReadByte() != bytes[i]) return false;
        return true;
    }
    private static void CreateLogFile(string path, string owner)
    {
        string staged = Path.Combine(Path.GetDirectoryName(path)!, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var file = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                byte[] header = AtomicFileStore.Utf8(Header(owner) + "\n");
                file.Write(header, 0, header.Length);
                file.Flush(true);
            }
            try { File.Move(staged, path); }
            catch (IOException) when (File.Exists(path)) { } // The winning file is verified before any append.
        }
        finally { if (File.Exists(staged)) File.Delete(staged); }
    }

    private static void AppendBatch(Batch batch)
    {
        string parent = Path.GetDirectoryName(batch.Path)!; Directory.CreateDirectory(parent);
        string name = AtomicFileStore.Resolve(parent, Path.GetFileName(batch.Path));
        if (!File.Exists(name)) CreateLogFile(name, batch.Owner);
        using var file = new FileStream(name, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        if (!Owned(file, batch.Owner)) throw new InvalidDataException("同名文件属于其他来源。");
        long offset = batch.Offset ?? file.Length; batch.Offset = offset;
        if (offset > file.Length) throw new IOException("日志文件在重试前被截断。");
        int present = (int)Math.Min(batch.Bytes.Length, file.Length - offset);
        file.Position = offset;
        var block = new byte[Math.Min(8192, present)];
        for (int n = 0; n < present;)
        {
            int got = file.Read(block, 0, Math.Min(block.Length, present - n)); if (got == 0) throw new EndOfStreamException();
            for (int i = 0; i < got; i++) if (block[i] != batch.Bytes[n + i]) throw new IOException("目标区间已被其他写入更改。");
            n += got;
        }
        if (present < batch.Bytes.Length) file.Write(batch.Bytes, present, batch.Bytes.Length - present);
        file.Flush(true);
    }
    private void PruneOwnedFiles(Batch current)
    {
        string dir = Path.GetDirectoryName(current.Path)!;
        var owned = new List<FileInfo>();
        foreach (string candidate in Directory.EnumerateFiles(dir, "*.log", SearchOption.TopDirectoryOnly))
        {
            string path = AtomicFileStore.Resolve(dir, Path.GetFileName(candidate));
            try { using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (Owned(input, current.Owner)) owned.Add(new FileInfo(path)); }
            catch (IOException) { }
        }
        var removable = owned.Where(f => !string.Equals(f.FullName, current.Path, StringComparison.OrdinalIgnoreCase) &&
            !detailRetries.ContainsKey(f.FullName) && !detailQueue.Any(l => l.Path == f.FullName)).OrderBy(f => f.LastWriteTimeUtc);
        foreach (var file in removable.Take(Math.Max(0, owned.Count - current.Retained))) File.Delete(file.FullName);
    }
}
