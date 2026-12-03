using Aura.Core.Hosting.Bootstrap;
using Witch.Mod;

namespace AuraTools.Entry
{
    internal static class EntryPoint
    {
        [ModInitialize]
        public static void Initialize(ModConfig mod)
        {
            EntryHandshake.Initialize("AuraTools", mod, typeof(EntryPoint).Assembly);
        }
    }
}
