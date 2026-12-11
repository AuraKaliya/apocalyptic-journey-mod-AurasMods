using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Aura.Foundation.Storage;

namespace Aura.Foundation.Logging;

/// <summary>Single-writer journal. Never adopts unmarked files or traverses links.</summary>
public sealed class SessionLog
{
    private readonly string root, session;
    private readonly Dictionary<string,int> parts = new(StringComparer.Ordinal);
    private readonly HashSet<string> active = new(StringComparer.OrdinalIgnoreCase);
    private readonly long segmentBytes;
    private long nextSweep;
    private bool opened;
    private static readonly object Rotation = new();
    private static readonly HashSet<string> Live = new(StringComparer.OrdinalIgnoreCase);
    public SessionLog(string root, long segmentBytes = 8L << 20)
    {
        this.root = root;
        this.segmentBytes = segmentBytes;
        session = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture)
            + "-" + Guid.NewGuid().ToString("N").Substring(0, 12);
    }

    private static string Marker(string session) => "{\"format\":\"Aura.Diagnostics.1\",\"session\":\"" + session + "\"}";
    private string FileName(string name) => AtomicFileStore.Resolve(root, session + "/" + name);

    public void Open(string environment)
    {
        if (opened) return;
        lock (Rotation)
        {
            string dir = AtomicFileStore.Resolve(root, session);
            Directory.CreateDirectory(dir);
            string marker = FileName("Session.json");
            using var file = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            byte[] bytes = AtomicFileStore.Utf8("{\"owner\":" + Marker(session) + ",\"environment\":" + environment + "}\n");
            file.Write(bytes, 0, bytes.Length);
            Live.Add(dir);
            opened = true;
        }
    }

    public void Append(string channel, string lines)
    {
        if (!opened) throw new InvalidOperationException("No session metadata.");
        if (channel != "Runtime" && channel != "Trace" && channel != "Performance")
            throw new ArgumentException("Unknown log channel.");
        byte[] data = AtomicFileStore.Utf8(lines);
        parts.TryGetValue(channel, out int index);
        string Part() => FileName(channel + (index == 0 ? "" : "." + index.ToString("D6")) + ".jsonl");
        string path = Part();
        if (active.Contains(path) && new FileInfo(path).Length + data.Length > segmentBytes)
        {
            active.Remove(path);
            parts[channel] = ++index;
            path = Part();
            nextSweep = 0;
        }
        if (!active.Contains(path))
        {
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            var header = AtomicFileStore.Utf8(Marker(session) + "\n");
            file.Write(header, 0, header.Length);
            active.Add(path);
        }
        long? offset = null;
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
                if (!StartsWith(file, Marker(session) + "\n")) throw new InvalidDataException("Foreign journal.");
                offset ??= file.Length;
                if (file.Length < offset || file.Length > offset + data.Length) throw new InvalidDataException("Journal changed.");
                file.Position = offset.Value;
                int written = checked((int)(file.Length - offset.Value));
                for (int i = 0; i < written; i++)
                    if (file.ReadByte() != data[i]) throw new InvalidDataException("Foreign journal tail.");
                file.Write(data, written, data.Length - written);
                file.Flush();
                return;
            }
            catch (IOException) when (attempt < 2) { Thread.Sleep(25 << attempt); }
            catch { active.Remove(path); parts[channel] = index + 1; throw; }
        }
    }

    private static bool StartsWith(Stream file, string marker)
    {
        foreach (byte b in Encoding.UTF8.GetBytes(marker)) if (file.ReadByte() != b) return false;
        return true;
    }
    private static bool Owned(string path, string prefix)
    {
        using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return StartsWith(file, prefix);
    }

    public void Sweep(int retained, long regularLimit, long traceLimit)
    {
        long now = DateTime.UtcNow.Ticks;
        if (now < nextSweep) return;
        nextSweep = now + TimeSpan.TicksPerMinute;
        lock (Rotation)
        {
            long regular = 0, trace = 0;
            int count = 0;
            foreach (string dir in Directory.EnumerateDirectories(root).OrderByDescending(x => x, StringComparer.Ordinal))
            {
                try
                {
                    string id = Path.GetFileName(dir);
                    if (id.Length != 32 || id.Any(c => !char.IsLetterOrDigit(c) && c != '-')) continue;
                    string marker = AtomicFileStore.Resolve(root, id + "/Session.json");
                    if (!File.Exists(marker) || !Owned(marker, "{\"owner\":" + Marker(id) + ",\"environment\":")) continue;
                    bool expire = ++count > retained;
                    if (Live.Contains(dir) && id != session) continue;
                    foreach (string path in Directory.EnumerateFiles(dir, "*.jsonl").OrderByDescending(File.GetLastWriteTimeUtc))
                    {
                        string name = Path.GetFileName(path);
                        string resolved = AtomicFileStore.Resolve(root, id + "/" + name);
                        if (!Owned(resolved, Marker(id) + "\n")) continue;
                        bool detail = name.StartsWith("Trace.", StringComparison.Ordinal);
                        long size = new FileInfo(path).Length;
                        if (!active.Contains(path) && (expire || (detail ? trace + size > traceLimit : regular + size > regularLimit)))
                            File.Delete(resolved);
                        else if (detail) trace += size;
                        else regular += size;
                    }
                    if (expire && !Live.Contains(dir) && Directory.EnumerateFileSystemEntries(dir).All(p => p == marker))
                    { File.Delete(marker); Directory.Delete(dir, false); }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { }
            }
        }
    }
    public void Close() { lock (Rotation) Live.Remove(Path.Combine(root, session)); }
}
