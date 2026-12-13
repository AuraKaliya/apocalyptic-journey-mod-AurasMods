using System;
using System.IO;
using System.Reflection;
using UnityEngine;
using Witch.Mod;

namespace Aura.Core.Hosting.Bootstrap
{
    internal static class EntryHandshake
    {
        // Only BCL types cross the boundary between separately compiled Entry.dll files.
        private const string RegisterKey = "AuraMods.Bootstrap.Register.v1";
        internal const string UseInstalledKey = "AuraMods.Bootstrap.UseInstalled.v1";

        internal static void Initialize(string product, ModConfig mod, Assembly entry)
        {
            if (mod == null || string.IsNullOrWhiteSpace(mod.DirectoryName))
                throw new ArgumentException("Missing host package directory.", nameof(mod));

            var parent=Directory.GetParent(Path.GetFullPath(mod.DirectoryName));
            bool player=parent!=null && parent.Name.Equals("Mods",StringComparison.OrdinalIgnoreCase) && parent.Parent!=null &&
                Directory.Exists(Path.Combine(parent.Parent.FullName,"Managed"));
            AppDomain domain = AppDomain.CurrentDomain;
            Action<string, string, Assembly> register;
            lock (domain)
            {
                object current = domain.GetData(RegisterKey);
                if (current == null)
                {
                    var cycle = player ? HostLoadCycle.ForPlayer(Output)
                        : new HostLoadCycle(message => Debug.Log(message));
                    register = cycle.Register;
                    domain.SetData(RegisterKey, register);
                }
                else
                {
                    register = current as Action<string, string, Assembly>
                        ?? throw new InvalidOperationException("Incompatible Aura bootstrap protocol.");
                }
            }

            register(product, mod.DirectoryName, entry);
        }

        private static void Output(string message)
        {
            if(message.Contains("[错误]") || message.Contains("[Error]") || message.Contains("[Critical]"))Debug.LogError(message);
            else if(message.Contains("[警告]") || message.Contains("[Warning]"))Debug.LogWarning(message);
            else Debug.Log(message);
        }
    }
}
