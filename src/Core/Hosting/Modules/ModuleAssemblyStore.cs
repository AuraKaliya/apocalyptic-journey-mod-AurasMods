#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Aura.Core.Hosting.Modules
{
    internal sealed class ModuleAssemblyStore
    {
        // Mono keeps images resident after a MOD is disabled. Keep their original fingerprints across generations.
        private readonly Dictionary<string, (Assembly Assembly, string Digest)> loaded =
            new Dictionary<string, (Assembly, string)>(StringComparer.OrdinalIgnoreCase);

        internal Assembly Load(PublishedFile file)
        {
            using (var contents = File.OpenRead(file.FullPath))
            {
                file.Verify(contents);
                contents.Position = 0;
                var name = AssemblyName.GetAssemblyName(file.FullPath);
                if (loaded.TryGetValue(name.Name!, out var previous))
                {
                    if (string.Equals(previous.Digest, file.Digest, StringComparison.OrdinalIgnoreCase)) return previous.Assembly;
                    throw new InvalidDataException("RestartRequired: a different " + name.Name + " image is already resident.");
                }
                using (var pe = new PEReader(contents, PEStreamOptions.LeaveOpen))
                {
                    var metadata = pe.GetMetadataReader();
                    Guid expectedId = metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
                    var assembly = Assembly.LoadFrom(file.FullPath);
                    if (assembly.FullName != name.FullName || assembly.ManifestModule.ModuleVersionId != expectedId)
                        throw new InvalidDataException("RestartRequired: loaded image differs from " + file.FullPath);
                    loaded.Add(name.Name!, (assembly, file.Digest));
                    return assembly;
                }
            }
        }
    }
}
