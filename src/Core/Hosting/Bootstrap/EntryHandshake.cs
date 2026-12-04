using System;
using System.Collections.Generic;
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

            AppDomain domain = AppDomain.CurrentDomain;
            Action<string, string, Assembly> register;
            lock (domain)
            {
                object current = domain.GetData(RegisterKey);
                if (current == null)
                {
                    var cycle = new HostLoadCycle(message => Debug.Log(message));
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
            // A 0.1.1/0.1.2 entry may own the original handshake when the game loads it first.
            var parent=Directory.GetParent(Path.GetFullPath(mod.DirectoryName));
            if(parent!=null && parent.Name.Equals("Mods",StringComparison.OrdinalIgnoreCase) && parent.Parent!=null &&
                Directory.Exists(Path.Combine(parent.Parent.FullName,"Managed")))
                Witch.Core.ModHookRegistry.AddAfter("GameConfigManager.PreCompileScripts",PresentPendingChoice);
        }

        private static void PresentPendingChoice(Witch.Core.ModHookContext context)
        {
            if(!(AppDomain.CurrentDomain.GetData(UseInstalledKey) is Action decision) ||
                GameObject.Find("Aura.Core.StartupVersions")!=null || !(context.Target is GameConfigManager host))return;
            var packages=new List<WorkshopStartupWindow.Install>();
            foreach(var config in host.modConfigs)
            {
                if(!config.Enabled||!File.Exists(Path.Combine(config.DirectoryName,BootstrapPackage.ManifestName)))continue;
                try{packages.Add(new WorkshopStartupWindow.Install(new BootstrapPackage(config.DirectoryName),config.WorkshopPublishedFileId));}
                catch(Exception ex){Debug.Log("[Aura.Core] event=workshop.unverified reason="+ex.GetBaseException().Message);}
            }
            if(packages.Count>0)
                WorkshopStartupWindow.Show(packages,()=>ReferenceEquals(AppDomain.CurrentDomain.GetData(UseInstalledKey),decision),
                    decision,message=>Debug.Log("[Aura.Core] "+message));
        }
    }
}
