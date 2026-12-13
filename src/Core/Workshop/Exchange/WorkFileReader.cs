using System.IO;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop;

// Portable drafts, releases and clipboard fragments share the same JSON limits.
internal static class WorkFileReader
{
    private sealed class Reader : JsonTextReader
    {
        private int remaining = 300_000;

        internal Reader(TextReader input) : base(input)
        {
            MaxDepth = 80;
            DateParseHandling = DateParseHandling.None;
        }

        public override bool Read()
        {
            if (!base.Read()) return false;
            if (--remaining < 0) throw new InvalidDataException("作品内容超过结构容量。");
            return true;
        }
    }

    internal static JObject Read(Stream source)
    {
        if (source.Length is < 1 or > WorkshopExchangeFiles.SingleLimit)
            throw new InvalidDataException("作品文件为空或超过 12 MiB。");
        source.Position = 0;
        var bytes = new byte[(int)source.Length];
        int filled = 0;
        while (filled < bytes.Length)
        {
            int n = source.Read(bytes, filled, bytes.Length - filled);
            if (n == 0) throw new EndOfStreamException("作品文件在读取时提前结束。");
            filled += n;
        }
        return Parse(AtomicFileStore.ReadUtf8(bytes));
    }

    internal static JObject Parse(string text)
    {
        using var input = new StringReader(text);
        using var reader = new Reader(input);
        var result = JObject.Load(reader, new JsonLoadSettings
        {
            DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
        });
        if (reader.Read()) throw new InvalidDataException("作品末尾还有其他内容。");
        return result;
    }
}
