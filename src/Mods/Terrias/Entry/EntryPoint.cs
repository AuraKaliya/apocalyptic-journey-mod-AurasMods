using Aura.Core.Hosting.Bootstrap;
using Witch.Mod;

namespace Terrias.Entry
{
    internal static class EntryPoint
    {
        [ModInitialize]
        public static void Initialize(ModConfig mod)
        {
            EntryHandshake.Initialize("Terrias", mod, typeof(EntryPoint).Assembly);
        }
    }
}
