#nullable enable
using System;
using System.IO;
using System.Security.Cryptography;

namespace Aura.Foundation.Storage
{
    public static class FileFingerprint
    {
        public static string Sha256(Stream input)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            using (var hash = SHA256.Create())
            {
                return BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
            }
        }
    }
}
