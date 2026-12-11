#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace Aura.Core.Hosting.Modules
{
    /// <summary>BCL-only handoff from the package entry assemblies after the host has completed a load round.</summary>
    public static class RuntimeHost
    {
        private static readonly object Gate = new object();
        private static readonly Queue<Action> Pending = new Queue<Action>();
        private static readonly ModuleAssemblyStore Assemblies = new ModuleAssemblyStore();
        private static bool draining;
        private static string? processRuntime;
        private static int lastGeneration = -1;
        private static ModuleRound? current;

        public static void Activate(string runtimeId, int generation, string[] successfulRoots, Action<string> log)
            => ActivateWithDiagnostics(runtimeId,generation,successfulRoots,log,Array.Empty<string[]>());

        public static void ObserveBootstrap(string runtimeId,int generation,string[] entry)
        {
            if (current?.RuntimeId == runtimeId && current.Generation == generation) current.ObserveBootstrap(entry);
        }

        public static void ActivateWithDiagnostics(string runtimeId, int generation, string[] successfulRoots, Action<string> log, string[][] startup)
        {
            if (successfulRoots == null) throw new ArgumentNullException(nameof(successfulRoots));
            var roots = (string[])successfulRoots.Clone();
            Schedule(runtimeId, generation, log, write =>
            {
                if (!AcceptRuntime(runtimeId, generation, write)) return;
                if (generation <= lastGeneration)
                {
                    write("event=runtime.ignored reason=DuplicateOrStaleGeneration");
                    return;
                }
                if (current != null) current.Stop(RoundLog(log, runtimeId, current.Generation));
                lastGeneration = generation;
                current = new ModuleRound(runtimeId, generation, Assemblies);
                try
                {
                    current.Start(roots, write, startup:startup);
                }
                catch
                {
                    current.Stop(write);
                    current = null;
                    throw;
                }
            });
        }

        public static void Deactivate(string runtimeId, int generation, Action<string> log)
        {
            Schedule(runtimeId, generation, log, write =>
            {
                if (!AcceptRuntime(runtimeId, generation, write)) return;
                if (generation < lastGeneration)
                {
                    write("event=runtime.ignored reason=StaleRelease");
                    return;
                }
                lastGeneration = generation;
                if (current == null) return;
                current.Stop(RoundLog(log, runtimeId, current.Generation));
                current = null;
            });
        }

        private static bool AcceptRuntime(string runtimeId, int generation, Action<string> log)
        {
            if (string.IsNullOrWhiteSpace(runtimeId) || generation < 0)
            {
                log("event=runtime.rejected reason=InvalidRuntimeIdentity");
                return false;
            }
            if (processRuntime == null) processRuntime = runtimeId;
            if (string.Equals(processRuntime, runtimeId, StringComparison.Ordinal)) return true;
            log("event=runtime.ignored reason=DifferentRuntimeId");
            return false;
        }

        private static Action<string> RoundLog(Action<string> log, string runtimeId, int generation)
        {
            string suffix = " runtime=" + runtimeId + " generation=" + generation.ToString(CultureInfo.InvariantCulture);
            return message =>
            {
                string line = (message + suffix).Replace("\r", "\\r").Replace("\n", "\\n");
                try { log(line); }
                catch (Exception ex) { Trace.WriteLine(line + " logFailure=" + ex.Message); }
            };
        }

        private static void Schedule(string runtimeId, int generation, Action<string> log, Action<Action<string>> action)
        {
            if (log == null) throw new ArgumentNullException(nameof(log));
            var write = RoundLog(log, runtimeId, generation);
            lock (Gate)
            {
                Pending.Enqueue(() =>
                {
                    try { action(write); }
                    catch (Exception ex)
                    {
                        write($"event=runtime.failed reason={ex.GetBaseException().Message} exception={ex}");
                    }
                });
                if (draining) return;
                draining = true;
            }

            // Product code may re-enter host loading. Queue that transition, and never call a product under Gate.
            while (true)
            {
                Action next;
                lock (Gate)
                {
                    if (Pending.Count == 0)
                    {
                        draining = false;
                        return;
                    }
                    next = Pending.Dequeue();
                }
                next();
            }
        }
    }
}
