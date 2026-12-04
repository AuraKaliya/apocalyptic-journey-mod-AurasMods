using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Aura.Foundation.Storage
{
    public static class AtomicFileStore
    {
        public static byte[] Utf8(string value) => new UTF8Encoding(false, true).GetBytes(value);
        public static string ReadUtf8(byte[] value) => new UTF8Encoding(false, true).GetString(value).TrimStart('\uFEFF');

        public static string Digest(byte[] bytes)
        {
            using var stream = new MemoryStream(bytes, false);
            return FileFingerprint.Sha256(stream);
        }

        // Logical identifiers never form a path component. This also handles device names and case-only IDs on Windows.
        public static string Key(string value) => Digest(Utf8(value));

        public static string Resolve(string root, string relative)
        {
            if (string.IsNullOrEmpty(relative) || Path.IsPathRooted(relative) || relative.IndexOfAny(new[] { ':', '\\' }) >= 0)
                throw new InvalidDataException("Expected a relative storage path.");
            string current = Path.GetFullPath(root);
            CheckLink(current);
            foreach (string part in relative.Split('/'))
            {
                if (part.Length == 0 || part.EndsWith(".", StringComparison.Ordinal) || part.EndsWith(" ", StringComparison.Ordinal)
                    || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    throw new InvalidDataException("Invalid storage path: " + relative);
                current = Path.Combine(current, part);
                CheckLink(current);
            }
            return current;
        }

        private static void CheckLink(string path)
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Storage path contains a reparse point: " + path);
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }

        public static string Fingerprint(string path)
        {
            try
            {
                using var stream = File.OpenRead(path);
                return FileFingerprint.Sha256(stream);
            }
            catch (FileNotFoundException) { return string.Empty; }
            catch (DirectoryNotFoundException) { return string.Empty; }
        }

        public static void Write(string path, byte[] bytes)
        {
            string directory = Path.GetDirectoryName(path) ?? throw new InvalidDataException("Missing destination directory.");
            Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory, "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (!string.Equals(Fingerprint(temporary), Digest(bytes), StringComparison.Ordinal))
                    throw new IOException("Temporary file differs from the bytes staged for " + path);
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }
}
