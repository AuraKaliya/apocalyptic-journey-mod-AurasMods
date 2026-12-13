using Aura.Core.Hosting.Bootstrap;
using Witch.Mod;

namespace RuntimeReference.Native
{
    internal static class EntryPoint
    {
        [ModInitialize]
        public static void Initialize(ModConfig mod)
        {
            var entry = typeof(EntryPoint).Assembly;
            string name = entry.GetName().Name!;
            EntryHandshake.Initialize(name.Substring(0, name.Length - ".Entry".Length), mod, entry);
        }
    }
}
