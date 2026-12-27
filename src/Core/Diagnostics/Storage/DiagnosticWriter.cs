using System;
using Aura.Foundation.Logging;
using System.Threading;
using Aura.Core.Api.Diagnostics;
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
    private readonly SessionLog files;
    private LogDispatcher<PendingLine>? writer;
    private readonly struct PendingLine
    {
        internal readonly JournalOptions Options;
        internal readonly string Channel;
        internal readonly object Body;
        internal PendingLine(JournalOptions options, string channel, object body)
        { Options = options; Channel = channel; Body = body; }
    }
    private sealed class Batch
    {
        internal string Path = "", Owner = "";
        internal byte[] Bytes = Array.Empty<byte>();
        internal long? Offset;
        internal int Retained;
    }
    private string DetailFile(JournalOptions policy)
    {
        string name = policy.Name.Trim().Replace("{date}", startedAt).Replace("{mod}", diagnosticOwner?.Provider.Value ?? "Core");
        if (name.Length < 1 || name.Length > 80 || name != Path.GetFileName(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.EndsWith(".", StringComparison.Ordinal) || name.EndsWith(" ", StringComparison.Ordinal) ||
            new[] { "CON", "AUX", "PRN", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
                "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" }.Contains(name.Split('.')[0], StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("日志文件名无效。");
        if (!name.EndsWith(".log", StringComparison.OrdinalIgnoreCase)) name += ".log";
        return AtomicFileStore.Resolve(detailRoot, AtomicFileStore.Key(policy.Owner).Substring(0, 16) + "/" + name);
    }
    private void PrivateEntry(string source, Severity severity, string tag, string text, string stack)
    {
        if (closed || options.PrivateFile.Length == 0) return;
        long id = Interlocked.Increment(ref sequence);
        Enqueue(id, severity, "Personal", new { utc = DateTime.UtcNow, generation, sequence = id,
            source, level = severity.ToString(), tag = SafeTag(tag), message = Clean(text, 2048), stack = Clean(stack, 4096) });
    }
    private void Enqueue(long id, Severity level, string channel, object body)
    {
        if (!options.Enabled || closed) return;
        lock (gate)
        {
            if (closed) return;
            writer ??= new LogDispatcher<PendingLine>(Save, WriterFault, files.Close);
        }
        writer.Offer(id, level >= Severity.Error ? 2 : level >= Severity.Info ? 1 : 0,
            new PendingLine(options, channel, body), options.Capacity, options.Interval);
    }
    private int failures;
    private string lastFailure = "";
    private void WriterFault(Exception e)
    {
        lastFailure = e.GetType().Name;
        journal = "本机日志写入失败 " + lastFailure;
        Interlocked.Increment(ref failures);
    }
    private long nextReport;
    private void DrainWarnings()
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp() / Math.Max(1, System.Diagnostics.Stopwatch.Frequency / 1000);
        if (!closed && now < nextReport || Volatile.Read(ref failures) == 0) return;
        nextReport = now + 10000;
        int count = Interlocked.Exchange(ref failures, 0);
        Game("[警告] 本机诊断写入异常 " + lastFailure + "，受影响批次 " + count);
    }

    // All JSON conversion, disk access, partial-append checks and retention run on this worker.
    private void Save(PendingLine[] lines, LogLoss loss)
    {
        var last = lines[lines.Length - 1].Options;
        var timer = Stopwatch.StartNew();
        files.Open(JsonConvert.SerializeObject(new { schema = 1, runtime = Token(runtimeId), generation,
            core = typeof(RuntimeDiagnostics).Assembly.GetName().Version?.ToString(), startedAt }));
        if (loss.Count > 0)
        {
            files.Append("Runtime", JsonConvert.SerializeObject(new { kind = "journal-gap", from = loss.First,
                through = loss.Last, count = loss.Count }) + "\n");
            journal = "写盘队列截断 " + loss.Count;
        }
        int before = Volatile.Read(ref failures);
        foreach (var group in lines.GroupBy(x => x.Channel == "Personal" ? x.Options.PrivateFile : x.Channel))
        {
            try
            {
                var buffer = new StringBuilder();
                foreach (var line in group)
                {
                    try { buffer.Append(JsonConvert.SerializeObject(line.Body)).Append('\n'); }
                    catch (Exception ex) { WriterFault(ex); }
                }
                if (group.First().Channel == "Personal")
                {
                    var policy = group.First().Options;
                    var batch = new Batch { Owner = Token(policy.Owner), Path = group.Key, Retained = policy.Retained,
                        Bytes = AtomicFileStore.Utf8(buffer.ToString()) };
                    for (int pass = 0; ; pass++)
                    {
                        try { AppendBatch(batch); break; }
                        catch (IOException) when (pass < 2) { Thread.Sleep(25 << pass); }
                    }
                    PruneOwnedFiles(batch);
                }
                else files.Append(group.Key, buffer.ToString());
            }
            catch (Exception ex) { WriterFault(ex); }
        }
        files.Sweep(last.Retained, (long)last.RegularMiB << 20, (long)last.TraceMiB << 20);
        if (last.Performance || last.Metrics)
            files.Append("Performance", JsonConvert.SerializeObject(new { kind = "diagnostics.flush",
                count = lines.Length, elapsedMs = timer.Elapsed.TotalMilliseconds, utc = DateTime.UtcNow }) + "\n");
        if (loss.Count == 0 && before == Volatile.Read(ref failures)) journal = "已写入本机日志";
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
            f.LastWriteTimeUtc < DateTime.UtcNow.AddMinutes(-1)).OrderBy(f => f.LastWriteTimeUtc);
        foreach (var file in removable.Take(Math.Max(0, owned.Count - current.Retained))) File.Delete(file.FullName);
    }
}
