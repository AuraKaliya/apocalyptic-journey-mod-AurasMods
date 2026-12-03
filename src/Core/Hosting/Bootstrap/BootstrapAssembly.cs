using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Aura.Core.Hosting.Bootstrap
{
    internal sealed class RestartRequiredException : Exception
    {
        internal RestartRequiredException(string message) : base(message) { }
    }

    // Keep the checked file open through binding. Mono LoadFrom can return a previously
    // loaded assembly even when the caller supplies a different package path.
    internal sealed class BootstrapAssembly : IDisposable
    {
        private readonly FileStream stream;
        private readonly PackageFile file;
        private readonly Guid diskModule;
        internal string Name { get; }
        internal Version Version { get; }

        internal BootstrapAssembly(PackageFile file)
        {
            this.file = file;
            stream = file.OpenVerified();
            try
            {
                using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
                var metadata = pe.GetMetadataReader();
                var assembly = metadata.GetAssemblyDefinition();
                Name = metadata.GetString(assembly.Name);
                Version = assembly.Version;
                diskModule = metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        internal Assembly? FindResident(IDictionary<string, string> knownDigests)
        {
            var matches = AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => string.Equals(a.GetName().Name, Name, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length > 1)
                throw new RestartRequiredException("Multiple in-process identities for " + Name);
            if (matches.Length == 0) return null;
            VerifyBound(matches[0], knownDigests);
            return matches[0];
        }

        internal void VerifyBound(Assembly actual, IDictionary<string, string> knownDigests)
        {
            AssemblyName loaded = actual.GetName();
            if (loaded.Name != Name || loaded.Version != Version || actual.ManifestModule.ModuleVersionId != diskModule)
                throw new RestartRequiredException("In-process assembly differs from disk: " + loaded.FullName + " target=" + Name + "/" + Version);

            if (!knownDigests.TryGetValue(Name, out var observed))
            {
                // A consumer can have loaded this assembly before the first product handshake.
                if (actual.IsDynamic || string.IsNullOrEmpty(actual.Location) || !File.Exists(actual.Location))
                    throw new RestartRequiredException("Cannot verify image of resident " + Name);
                using var resident = File.OpenRead(actual.Location);
                observed = PackageFile.Digest(resident);
            }
            if (!string.Equals(observed, file.Sha256, StringComparison.Ordinal))
                throw new RestartRequiredException("In-process image SHA-256 differs from disk: " + Name);
            knownDigests[Name] = observed;
        }

        internal Assembly Load(IDictionary<string, string> knownDigests)
        {
            var resident = FindResident(knownDigests);
            if (resident != null) return resident;
            var loaded = Assembly.LoadFrom(file.PathOnDisk);
            VerifyBound(loaded, knownDigests);
            return loaded;
        }

        public void Dispose() => stream.Dispose();
    }
}
