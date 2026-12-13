#nullable enable
using System;
using System.Collections.Generic;
using System.Reflection;
using Aura.Core.Adventure.Modes;
using Aura.Core.Combat.Careers;
using Aura.Core.Companions;
using Aura.Core.Workshop.Graph;
using XLua;

namespace Aura.Core.Hosting.Modules
{
    internal static class NativeLuaAssemblies
    {
        // Witch 25641160 creates both translators before LoadModWithDependencies. Each keeps
        // its own assembly snapshot for the life of the Lua environment, across module rounds.
        private static readonly Type[] Bridges =
        {
            typeof(CareerScriptBridge), typeof(HolderRoundStatusBridge), typeof(ChapterScripts),
            typeof(CompanionIntentBridge), typeof(Aura.Core.Companions.EntryCardScript), typeof(BlueprintExecution)
        };

        internal static void Bind(Action<string> log)
        {
            Bind(nameof(ScriptExecutor), ScriptExecutor.luaEnv, log);
            Bind(nameof(VisualScriptExecutor), VisualScriptExecutor.luaEnv, log);
        }

        private static void Bind(string source, LuaEnv? environment, Action<string> log)
        {
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var core = typeof(RuntimeHost).Assembly;
            string identity = $"source={source} assembly={core.GetName().Name} mvid={core.ManifestModule.ModuleVersionId:N}";
            string stage = "translator";
            try
            {
                if (environment == null) throw new InvalidOperationException("Native Lua environment is not initialized.");
                var translator = typeof(LuaEnv).GetField("translator", fields)?.GetValue(environment);
                if (translator == null || typeof(ObjectTranslator).GetField("assemblies", fields)?.GetValue(translator)
                    is not IList<Assembly> assemblies)
                    throw new MissingFieldException("XLua.LuaEnv.translator.assemblies");

                bool present = false;
                foreach (var candidate in assemblies)
                {
                    if (ReferenceEquals(candidate, core)) present = true;
                    else if (candidate.GetName().Name == core.GetName().Name)
                        throw new InvalidOperationException("Another Core is already visible to XLua. Restart required.");
                }
                if (!present) assemblies.Add(core);

                // Explicit import also replaces the namespace placeholder cached by a prior failed CS lookup.
                foreach (var bridge in Bridges)
                {
                    stage = bridge.FullName!;
                    var actual = environment.DoString(
                        $"assert(xlua.import_type('{stage}'), 'Missing {stage}'); return typeof(CS.{stage})",
                        "Aura.Core.Bind." + source);
                    if (actual.Length != 1 || !ReferenceEquals(actual[0], bridge))
                        throw new InvalidOperationException($"XLua resolved {stage} to a different type. Restart required.");
                }
                Diag.For(log,"lua.bound")?.Write(("binding",identity),("added",!present),("bridges",Bridges.Length));
            }
            catch (Exception ex)
            {
                Diag.For(log,"lua.bind-failed")?.Write(("binding",identity),("stage",stage),("reason",ex));
                throw;
            }
        }
    }
}
