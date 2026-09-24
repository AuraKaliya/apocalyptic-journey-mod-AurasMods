using System;
using System.IO;
using System.Reflection;
using AuraSkin.Shared.Infrastructure;
using Witch.Mod;

namespace AuraSkin.Shared.GameApi;

internal static class SkinNativeAdapter
{
    internal static void Install(ModConfig config)
    {
        var path = Path.Combine(config.DirectoryName, "Scripts", "Aura.Skin.Native.dll");
        var assembly = Assembly.LoadFrom(path);
        var install = assembly.GetType("AuraSkin.Native.SkinNativeBackend", true)!.GetMethod("Install", BindingFlags.Public | BindingFlags.Static);
        if (install == null) throw new MissingMethodException("Skin native adapter is missing Install.");
        install.Invoke(null, new object[] { (Action<string>)SkinLog.Info });
    }
}
