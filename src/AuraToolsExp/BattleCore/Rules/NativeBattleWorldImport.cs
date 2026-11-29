using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Admits a captured stable local-player boundary. Every active native queue slot receives an explicit semantic binding.</summary>
public static class NativeBattleWorldImport
{
    private static readonly string[] Timings = { "Initialization", "LastInitialization", "EarlyUpdate", "LastEarlyUpdate", "FixedUpdate", "LastFixedUpdate", "PreUpdate", "LastPreUpdate", "Update", "LastUpdate", "PreLateUpdate", "LastPreLateUpdate", "PostLateUpdate", "LastPostLateUpdate", "TimeUpdate", "LastTimeUpdate" };
    public static BattleSnapshot Import(BattleSnapshot source, RuleArchiveCandidate rules, JObject inventory, IReadOnlyDictionary<string, string> blobs)
    {
        if ((int?)inventory["Version"] != 4) throw new NotSupportedException("Recapture the world with native async inventory v4.");
        if(!rules.NativeAssemblies.TryGetValue("Witch",out var hostHash)||hostHash!="17f9f212b1dfea9d075e43393b2e83a0da1f1c15f2a54cdb36a432c8a305566b")throw new NotSupportedException("Native world recipes require the reviewed Witch implementation.");
        var selection = source.Frames.Count == 1 && source.Frames[0].Program == NativeSkillSelectionImport.CapturedProgram ? source.Frames[0] : null;
        var handSelection=source.Frames.Count==1&&source.Frames[0].Program==NativeHandSelectionImport.CapturedProgram?source.Frames[0]:null;
        if (source.Frames.Count != 0 && selection == null && handSelection == null) throw new NotSupportedException("The active native operation has no supported continuation adapter.");
        var state = source.Fork(); var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle); var interaction = state.Entities.Values.Single(e => e.Kind == EntityKind.Interaction);
        var outside=battle.Fields.TryGetValue("capture/ordinaryAdventure",out var outsideCapture)&&outsideCapture.AsBoolean();
        if(!outside&&(!battle.Fields.ContainsKey("capture/cardObjects")||!battle.Fields.ContainsKey("dice/check")||!battle.Fields.ContainsKey("presentation/stringScrambleKnown")))throw new NotSupportedException("Recapture the P3 dice and presentation state with diagnostic v21.");
        state.Frames.Clear();
        if (!outside && (battle.Fields["fight/fightType"].AsInt64() != 3 || !battle.Fields["network/playerIsServer"].AsBoolean() || !battle.Fields["network/serverActive"].AsBoolean() || interaction.Fields["ui/InIEn"].AsBoolean() && handSelection==null || selection == null && handSelection==null && !interaction.Fields["card/canUse"].AsBoolean())) throw new NotSupportedException("Import requires a stable local-authority player or owned selection boundary.");
        if (NativeTimedWork.Read(state).Count != 0 || battle.Fields.ContainsKey(NativeFrameSchedule.RootField)) throw new InvalidOperationException("A world cannot acquire two time owners.");
        if ((string?)inventory["AssemblyHash"] != NativePlayerLoop.AssemblyHash) throw new NotSupportedException("Native async assembly differs.");
        foreach (var field in new[] { "eventList", "targetList", "processingEventList", "processingTargetList" })
            if (battle.Fields["pending/" + field + "/count"].AsInt32() != 0) throw new NotSupportedException("Finish the native incoming command boundary before capture.");
        NativeDiceState.Attach(state, blobs);
        state.Rules = new RuleIdentity(rules.UniverseHash, source.Rules.EncodingHash, rules.ScenarioHash);
        var assets = NativeBuffPresentation.ReadAssets(rules);
        void Write(string key, StateValue value) { battle = state.Entities[battle.Id].WithField(key, value); state.Entities[battle.Id] = battle; }
        Write("grave/prefabAvailable", assets["presentation/gravePrefab/available"]);
        Write("grave/enterDuration", StateValue.Float32Bits(assets["presentation/gravePrefab/enterBits"].AsInt32())); Write("grave/reviveDuration", StateValue.Float32Bits(assets["presentation/gravePrefab/reviveBits"].AsInt32()));
        var graph = ((JArray)inventory["Graph"]!["Nodes"]!).Cast<JObject>().ToDictionary(n => (int)n["Id"]!);
        if (graph.Values.Any(n => ((JObject)n["References"]!).Properties().Any(p => (int)p.Value < 0))) throw new NotSupportedException("The native reference graph was truncated; recapture without overflow.");
        var coroutines = ((JArray?)inventory["Coroutines"]?["Entries"] ?? new JArray()).Cast<JObject>().Where(e => (bool)e["Active"]!).ToArray();
        foreach (var entry in coroutines)
        {
            var method = (string)entry["Method"]!;
            if ((string?)entry["State"] != "suspended" || ((JArray?)entry["Handles"])?.Count > 1) throw new NotSupportedException("Native coroutine has an executing or ambiguous handle lifetime.");
            if(handSelection!=null&&((string)entry["Method"]!).Contains("FightUI+<"+NativeHandSelectionImport.Mode(handSelection)+">")&&(int?)entry["Iterator"]==(int?)inventory["SelectionGraphRoots"]?["handIterator"])continue;
            if (!new[] { "FightManager+<DOAllAction>", "FightManager+<DoAction>", "FightPlayer+<DoAction>", "StatusManager+<PlayGraveAnimationState>", "UniTaskExtensions+ToCoroutineEnumerator" }.Any(method.Contains))
                throw new NotSupportedException("Capture after the active native operation finishes: " + method);
        }
        var mapped = new Dictionary<int, long>(); var pools = new Dictionary<string, long>();
        var buckets = (int?)inventory["CancellationBucketCount"] ?? throw new NotSupportedException("Cancellation topology lacks its native bucket count.");
        if (buckets < 1) throw new NotSupportedException("Missing native cancellation bucket count.");
        Write("flow/cancellationBuckets", StateValue.Int32(buckets));
        var mainBucket = (int?)inventory["MainThreadCancellationBucket"] ?? -1;
        if (mainBucket < 0 || mainBucket >= buckets) throw new NotSupportedException("Missing native main-thread cancellation bucket.");
        Write("flow/cancellationBucket", StateValue.Int32(mainBucket));
        long Pool(string type)
        {
            if (!pools.TryGetValue(type, out var id)) { id = NativeTaskPool.Create(state, battle.Id, type, (int)inventory["TaskPoolMaximum"]!); pools.Add(type, id); }
            return id;
        }
        int Reference(JObject row, string suffix) => ((JObject)row["References"]!).Properties().Where(p => p.Name.EndsWith(suffix, StringComparison.Ordinal)).Select(p => (int)p.Value).SingleOrDefault();
        JToken? Field(JObject row, string suffix) => ((JObject)row["Fields"]!).Properties().Where(p => p.Name.EndsWith(suffix, StringComparison.Ordinal)).Select(p => p.Value).SingleOrDefault();
        long Token(int native)
        {
            if (native == 0) return 0;
            if (mapped.TryGetValue(native, out var existing)) return existing;
            var row = graph[native]; if (!((string)row["Type"]!).Contains("CancellationTokenSource")) throw new NotSupportedException("Unbound native cancellation source.");
            var id = NativeCancellationSource.Create(state, battle.Id, buckets); mapped[native] = id;
            var status = (int?)Field(row, "/_state") ?? 1;
            if (status == 2) throw new NotSupportedException("Cancellation is executing in the captured world.");
            state.Entities[id] = state.Entities[id].WithField("requested", StateValue.Boolean(status >= 2)).WithField("state", StateValue.Int32(status)).WithField("disposed", StateValue.Boolean((bool?)Field(row, "/_disposed") ?? false));
            return id;
        }
        var playerWait = ((JArray)inventory["Tasks"]!).Cast<JObject>().FirstOrDefault(t => t["Callbacks"]?["predicate"]?.ToString().Contains("FightPlayer") == true);
        if (outside && playerWait != null) throw new NotSupportedException("Wait for the previous battle player's continuation to drain before importing the adventure boundary.");
        const string tokenSourcePath = "/cancellationToken/System.Threading.CancellationToken/_source";
        var nativeUiToken = playerWait == null ? 0 : Reference(graph[(int)playerWait["GraphRoot"]!], tokenSourcePath);
        var worldToken = nativeUiToken == 0 ? NativeCancellationSource.Create(state, battle.Id, buckets) : Token(nativeUiToken); Write("flow/destroyToken", StateValue.Reference(worldToken));
        var configToken = Token((int?)inventory["ConfigCancellationGraphRoot"] ?? 0); if (configToken == 0) throw new NotSupportedException("The application's cancellation source was not captured.");
        Write("flow/configToken", StateValue.Reference(configToken));
        var selectionContext = selection == null ? 0 : NativeSkillSelectionImport.Prepare(state, selection, configToken);
        var handContext=handSelection==null?0:NativeHandSelectionImport.Prepare(state,handSelection,worldToken);
        if(handContext!=0&&coroutines.Count(c=>(int?)c["Iterator"]==(int?)inventory["SelectionGraphRoots"]?["handIterator"])!=1)throw new NotSupportedException("The native hand selection has no unique coroutine owner.");
        var selectionCancellation = selection == null ? 0 : NativeSkillSelectionImport.CancellationTarget(graph, (int?)inventory["SelectionGraphRoots"]?["completion"] ?? 0);
        if(((JArray)inventory["Pools"]!).Any(pool=>((string)pool["Type"]!).EndsWith("NextFramePromise",StringComparison.Ordinal)))Write("flow/pool/NextFrame",StateValue.Reference(Pool("Delay:NextFrame")));
        Write("flow/pool/Scaled", StateValue.Reference(Pool("Delay:Scaled"))); Write("flow/pool/Unscaled", StateValue.Reference(Pool("Delay:Unscaled"))); Write("flow/pool/Frames", StateValue.Reference(Pool("Delay:Frames"))); Write("flow/pool/AutoReset", StateValue.Reference(Pool("AutoReset")));
        var sourceTasks = ((JArray)inventory["Tasks"]!).Cast<JObject>().ToDictionary(t => (int)t["Id"]!); var tasks = new Dictionary<int, long>(); var taskActors = new Dictionary<int, long>();
        string CompletionKind(JObject task)
        {
            var node = graph[(int)task["GraphRoot"]!]; var queue = new Queue<int>(); var seen = new HashSet<int>();
            var start = Reference(node, "/continuationState"); if (start != 0) queue.Enqueue(start);
            if (start != 0 && ((string)graph[start]["Type"]!).StartsWith("Cysharp.Threading.Tasks.Internal.StateTuple`3[[Cysharp.Threading.Tasks.UniTask+WhenAnyPromise,", StringComparison.Ordinal))
            {
                var any = Reference(graph[start], "/Item1");
                if (any == 0 || (string?)graph[any]["Type"] != "Cysharp.Threading.Tasks.UniTask+WhenAnyPromise" || Reference(graph[start], "/source") != (int)task["GraphRoot"]! ||
                    (int?)Field(graph[start], "/token") != (int?)task["Fields"]?["core/version"]) throw new NotSupportedException("WhenAny loser identity was not captured exactly.");
                if ((int?)graph[any]["Fields"]?["Cysharp.Threading.Tasks.UniTask+WhenAnyPromise/completedCount"] > 0) return "when-any-loser";
                throw new NotSupportedException("A pending WhenAny owner requires both branches to be admitted.");
            }
            if (start == 0 && task["Callbacks"]?["core/continuation"] == null && task["Callbacks"]?["predicate"] == null) return "orphan";
            var types = new List<string>();
            while (queue.Count != 0)
            {
                var id = queue.Dequeue(); if (id <= 0 || !seen.Add(id)) continue; var item = graph[id]; types.Add((string)item["Type"]!);
                var worldEntity = (long?)item["WorldEntity"] ?? 0; if (worldEntity != 0 && state.Entities.TryGetValue(worldEntity, out var entity) && (entity.Kind == EntityKind.Unit||entity.Definition=="native:ShopUI"||entity.Definition=="native:TopBarUI")) taskActors[(int)task["Id"]!] = worldEntity;
                foreach (var callback in (JArray)item["Callbacks"]!) { types.Add((string)callback["Method"]!); var target = (int)callback["Target"]!; if (target > 0) queue.Enqueue(target); }
                foreach (var property in ((JObject)item["References"]!).Properties()) if (!property.Name.Contains("cancellationToken") && !property.Name.EndsWith("/nextNode", StringComparison.Ordinal)) { var target = (int)property.Value; if (target > 0) queue.Enqueue(target); }
            }
            var text = string.Join("\n", types);
            if(text.Contains("FlushBackpackDirtyAsync"))return "shop-backpack";
            if(text.Contains("TopBarUI+<FlushDirtyRefreshAsync>"))return "topbar";
            if (text.Contains("BoredIdleLoop")) return "bored";
            if (text.Contains("ProcessCreateCardQueueAsync")) return "creation";
            if (text.Contains("TimerTaskAsync") && text.Contains("ChatUI")) return "chat";
            if (text.Contains("ShowWaitingUI")) return "waiting-ui";
            if (text.Contains("StatusManager") && text.Contains("Resurrection")) return "resurrection";
            if (text.Contains("TimeStop")) return "restore-time";
            if (text.Contains("GameConfigManager")) return "config";
            var predicate = string.Join("\n", ((JArray?)task["Callbacks"]?["predicate"])?.Values<string>() ?? Array.Empty<string>());
            if (predicate.Contains("FightPlayer") && predicate.Contains("DoAction")) return "round";
            if (predicate.Contains("GameConfigManager")) return "config";
            throw new NotSupportedException("Native continuation is not bound: " + text);
        }
        long Task(int native)
        {
            if (native == 0) return 0;
            if (tasks.TryGetValue(native, out var known)) return known;
            var row = sourceTasks[native]; var type = (string)row["Type"]!; var fields = (JObject)row["Fields"]!; var node = graph[(int)row["GraphRoot"]!]; var kind = CompletionKind(row);
            if ((int?)fields["core/completedCount"] != 0) throw new NotSupportedException("A captured source completion is in flight.");
            var context = CilHeap.Next(state); var actor = taskActors.TryGetValue(native, out var mappedActor) ? mappedActor : battle.Fields["localPlayer"].AsReference();
            state.Entities[context] = new StateEntity(context, EntityKind.PendingEffect, "aura:imported-continuation/v1", actor, StateLifetime.Continuation, new Dictionary<string, StateValue> { ["kind"] = StateValue.Text(kind), ["actor"] = StateValue.Reference(actor), ["token"] = StateValue.Int32((int)fields["core/version"]!) });
            var cancellation = Token(Reference(node, tokenSourcePath)); if (cancellation == 0 && (kind == "creation" || kind == "round")) cancellation = worldToken;
            var contextToken = kind == "config" ? Token((int?)inventory["ConfigCancellationGraphRoot"] ?? throw new NotSupportedException("Missing application token.")) : cancellation == 0 ? worldToken : cancellation;
            state.Entities[context] = state.Entities[context].WithField("flow/destroyToken", StateValue.Reference(contextToken));
            if (kind == "bored") Write("flow/boredToken", StateValue.Reference(contextToken)); if (kind == "chat") Write("flow/chatToken", StateValue.Reference(contextToken));
            long id;
            if (type.EndsWith("WaitUntilPromise", StringComparison.Ordinal))
            {
                var predicate = NativeAmbientPrograms.All.Single(p => p.Id == NativeAmbientPrograms.Prefix + (kind == "round" ? "player-ended" : "config-cancelled"));
                id = NativeWaitPromise.Create(state, context, predicate, cancellation, checked((short)(int)fields["core/version"]!)); NativePromiseLifetime.BindPool(state, id, Pool("WaitUntil"));
            }
            else
            {
                var delay = type.EndsWith("NextFramePromise",StringComparison.Ordinal)?NativeDelayKind.NextFrame:type.EndsWith("DelayFramePromise", StringComparison.Ordinal) ? NativeDelayKind.Frames : type.EndsWith("DelayIgnoreTimeScalePromise", StringComparison.Ordinal) ? NativeDelayKind.Unscaled : type.EndsWith("DelayPromise", StringComparison.Ordinal) ? NativeDelayKind.Scaled : throw new NotSupportedException("Unknown native task body: " + type);
                var durationKey = delay == NativeDelayKind.Scaled ? "delayTimeSpan/f32bits" : "delayFrameTimeSpan/f32bits";
                var seconds = delay == NativeDelayKind.Frames||delay==NativeDelayKind.NextFrame ? 0 : StateValue.Float32Bits((int)fields[durationKey]!).AsFloat32();
                id = NativeDelayPromise.Create(state, context, delay, (int)fields[delay==NativeDelayKind.NextFrame?"frameCount":"initialFrame"]!, seconds, delay == NativeDelayKind.Frames ? (int)fields["delayFrameCount"]! : 0, checked((short)(int)fields["core/version"]!));
                state.Entities[id] = state.Entities[id].WithField("elapsed", StateValue.Float32Bits((int?)fields["elapsed/f32bits"] ?? 0)).WithField("currentFrameCount", StateValue.Int32((int?)fields["currentFrameCount"] ?? 0)).WithField("cancellation", StateValue.Reference(cancellation));
                NativePromiseLifetime.BindPool(state, id, Pool("Delay:" + delay));
            }
            tasks[native] = id; mapped[(int)row["GraphRoot"]!] = id; state.Entities[context] = state.Entities[context].WithField("source", StateValue.Reference(id));
            state.Entities[id] = state.Entities[id].WithField("flow/blocking", StateValue.Boolean(kind == "resurrection"));
            if (kind != "orphan")
            {
                var callback = NativeTaskCompletion.CreateCallback(state, context, NativeAmbientPrograms.All.Single(p => p.Id == NativeAmbientPrograms.Prefix + "complete"));
                NativeTaskCompletion.OnCompleted(state, id, NativeTaskCompletion.Version(state, id), callback);
            }
            if ((bool?)fields["cancelImmediately"] == true && cancellation != 0) state.Entities[id] = state.Entities[id].WithField("cancelImmediately", StateValue.Boolean(true));
            return id;
        }
        var frameBindings = new List<NativeFrameBinding>();
        var yielders = ((JArray)inventory["Yielders"]!).Cast<JObject>().ToDictionary(y => (int)y["Timing"]!);
        foreach (var runner in ((JArray)inventory["Runners"]!).Cast<JObject>().OrderBy(r => (int)r["Timing"]!))
        {
            var timing = (int)runner["Timing"]!; if (timing < 0 || timing >= Timings.Length || (bool)runner["Running"]!) throw new NotSupportedException("Native runner is active or its phase is unknown.");
            if (yielders.TryGetValue(timing, out var yielder))
            {
                var activeYields = ((JArray)yielder["Actions"]!).Values<int>().Take((int)yielder["ActionCount"]!).ToArray();
                bool PureDisplayYield(int taskId)
                {
                    if (taskId == 0 || !sourceTasks.TryGetValue(taskId, out var task) || (string?)task["Type"] != "System.Action") return false;
                    var callback = graph[(int)task["GraphRoot"]!]; var entries = (JArray)callback["Callbacks"]!;
                    if (entries.Count != 1) return false; var entry = entries[0]; var target = (int?)entry["Target"] ?? 0;
                    return target > 0 && graph.TryGetValue(target, out var instance) && NativePresentationRecipes.IsDisplayYield((string)entry["Assembly"]!, (string)entry["Method"]!, (string)instance["Type"]!, entries.Count);
                }
                if (activeYields.Any(id => !PureDisplayYield(id)) || (int)yielder["WaitingCount"]! != 0 || (bool)yielder["Running"]!)
                    throw new NotSupportedException("Capture at a drained Yield boundary before world admission: " + Timings[timing] + "; " +
                        string.Join("; ", ((JArray)yielder["Actions"]!).Values<int>().Concat(((JArray)yielder["Waiting"]!).Values<int>()).Where(id => id > 0).Distinct().Select(id => sourceTasks[id]["Callbacks"]?.ToString(Newtonsoft.Json.Formatting.None))));
                var yield = NativeContinuationQueue.Create(state, battle.Id, Timings[timing]); frameBindings.Add(new NativeFrameBinding(Timings[timing], yield, true));
            }
            var slots = ((JArray)runner["Slots"]!).Values<int>().Select(Task).ToArray(); var id = NativePlayerLoop.Create(state, battle.Id, Timings[timing], slots, (int)runner["Tail"]!);
            state.Entities[id] = state.Entities[id].WithField("queue", StateValue.References(((JArray)runner["WaitQueue"]!).Values<int>().Select(Task)));
            frameBindings.Add(new NativeFrameBinding(Timings[timing], id, false)); if (Timings[timing] == "Update") Write("flow/updateRunner", StateValue.Reference(id));
        }
        foreach (var record in ((JArray?)inventory["Pools"] ?? new JArray()).Cast<JObject>())
        {
            var type = (string)record["Type"]!; var nativePool = graph[(int)record["GraphRoot"]!];
            if ((int?)Field(nativePool, "/gate") != 0) throw new NotSupportedException("Task pool is concurrently mutating.");
            var poolType = type.EndsWith("NextFramePromise",StringComparison.Ordinal)?"Delay:NextFrame":type.EndsWith("DelayPromise", StringComparison.Ordinal) ? "Delay:Scaled" : type.EndsWith("DelayIgnoreTimeScalePromise", StringComparison.Ordinal) ? "Delay:Unscaled" : type.EndsWith("DelayFramePromise", StringComparison.Ordinal) ? "Delay:Frames" : type.EndsWith("WaitUntilPromise", StringComparison.Ordinal) ? "WaitUntil" : "AutoReset";
            var pool = Pool(poolType); var head = Reference(nativePool, "/root"); var chain = new List<int>(); var cursor = head;
            while (cursor != 0)
            {
                if (chain.Contains(cursor)) throw new NotSupportedException("Cyclic native task pool."); chain.Add(cursor); var node = graph[cursor];
                if (!mapped.ContainsKey(cursor))
                {
                    var version = checked((short)((int?)((JObject)node["Fields"]!).Properties().Where(p => p.Name.Contains("/core/") && p.Name.EndsWith("/version", StringComparison.Ordinal)).Select(p => p.Value).SingleOrDefault() ?? 0)); long created;
                    if (poolType.StartsWith("Delay:", StringComparison.Ordinal)) created = NativeDelayPromise.Create(state, battle.Id, (NativeDelayKind)Enum.Parse(typeof(NativeDelayKind), poolType.Substring(6)), (int?)Field(node, "/initialFrame") ?? 0, version: version);
                    else if (poolType == "WaitUntil") created = NativeWaitPromise.Create(state, battle.Id, NativeAmbientPrograms.All.Single(p => p.Id == NativeAmbientPrograms.Prefix + "config-cancelled"), version: version);
                    else { created = CilHeap.Next(state); state.Entities[created] = new StateEntity(created, EntityKind.PendingEffect, NativePromiseLifetime.AutoResetDefinition, battle.Id, StateLifetime.Continuation, new Dictionary<string, StateValue> { ["version"] = StateValue.Int32(version) }); NativeTaskCompletion.Initialize(state, created, StateValue.Int32(0), version); }
                    NativePromiseLifetime.BindPool(state, created, pool); mapped[cursor] = created;
                }
                cursor = Reference(node, "/nextNode");
            }
            for (var i = 0; i < chain.Count; i++) state.Entities[mapped[chain[i]]] = state.Entities[mapped[chain[i]]].WithField("task/poolNext", StateValue.Reference(i + 1 < chain.Count ? mapped[chain[i + 1]] : 0));
            if (chain.Count != (int?)Field(nativePool, "/size")) throw new NotSupportedException("Native pool topology changed while capturing.");
            state.Entities[pool] = state.Entities[pool].WithField("root", StateValue.Reference(head == 0 ? 0 : mapped[head])).WithField("size", StateValue.Int32(chain.Count));
        }
        var registrations = new Dictionary<int, long>(); var restoredSources = new HashSet<int>();
        long CancellationCallback(int native)
        {
            if (native == 0) return 0; var info = graph[native];
            if (Reference(info, "/TargetSyncContext") != 0 || Reference(info, "/TargetExecutionContext") != 0) throw new NotSupportedException("Cancellation context dispatch is outside the captured main-thread profile.");
            var target = Reference(info, "/StateForCallback"); var method = Reference(info, "/Callback");
            var methods = method == 0 ? "" : string.Join("\n", ((JArray)graph[method]["Callbacks"]!).Select(cb => (string)cb["Method"]!));
            if (target != 0 && target == selectionCancellation && methods == "Cysharp.Threading.Tasks.UniTaskExtensions+AttachExternalCancellationSource.CancellationCallback")
            {
                state.Entities[selectionContext] = state.Entities[selectionContext].WithField("native/cancellationInfo", StateValue.Int32(native));
                return NativeTaskCompletion.CreateCallback(state, selectionContext, NativeSkillPrograms.Framework.Single(p => p.Id == NativeSkillPrograms.Prefix + "import-cancel"));
            }
            if (target != 0 && ((string)graph[target]["Type"]!).Contains("CancellationTokenSource") && methods.Contains("System.Threading.CancellationTokenSource+LinkedNCancellationTokenSource") && methods.Contains(".cctor"))
                return NativeTaskCompletion.CreateCallback(state, Token(target), NativeAmbientPrograms.All.Single(p => p.Id == NativeAmbientPrograms.Prefix + "cancel-source"));
            if (target != 0 && mapped.TryGetValue(target, out var promise) && (state.Entities[promise].Definition == NativeDelayPromise.Definition || state.Entities[promise].Definition == NativeWaitPromise.Definition) && methods.Contains("Create"))
                return NativeTaskCompletion.CreateCallback(state, promise, NativeCancellationPrograms.All.Single(p => p.Id == NativeCancellationPrograms.Prefix + "promise"));
            throw new NotSupportedException("Unbound native cancellation callback: " + methods);
        }
        // Token() can discover linked sources while a bucket is being imported.
        while (mapped.Keys.Any(id => ((string)graph[id]["Type"]!).Contains("CancellationTokenSource") && !restoredSources.Contains(id)))
        {
            var native = mapped.Keys.First(id => ((string)graph[id]["Type"]!).Contains("CancellationTokenSource") && !restoredSources.Contains(id)); restoredSources.Add(native);
            var sourceId = mapped[native]; var lists = Reference(graph[native], "/_registeredCallbacksLists"); if (lists == 0) continue;
            if ((int)graph[lists]["Fields"]!["length"]! != buckets) throw new NotSupportedException("Cancellation bucket count changed.");
            for (var bucket = 0; bucket < buckets; bucket++)
            {
                var sparse = (int?)graph[lists]["References"]?["item/" + bucket] ?? 0; if (sparse == 0) continue;
                var fragments = new List<NativeCancellationFragment>(); var nativeSlots = new List<int[]>(); var seen = new HashSet<int>();
                for (var fragment = Reference(graph[sparse], "/_head"); fragment != 0; fragment = Reference(graph[fragment], "/_next"))
                {
                    if (!seen.Add(fragment)) throw new NotSupportedException("Cyclic cancellation fragment list.");
                    var elements = graph[Reference(graph[fragment], "/_elements")]; var length = (int)elements["Fields"]!["length"]!;
                    var slots = Enumerable.Range(0, length).Select(i => (int?)elements["References"]?["item/" + i] ?? 0).ToArray(); nativeSlots.Add(slots);
                    fragments.Add(new NativeCancellationFragment(slots.Select(CancellationCallback), (int)Field(graph[fragment], "/_freeCount")!));
                }
                var restored = NativeCancellationSource.RestoreBucket(state, sourceId, bucket, fragments);
                for (var i = 0; i < nativeSlots.Count; i++) for (var slot = 0; slot < nativeSlots[i].Length; slot++) if (nativeSlots[i][slot] != 0) registrations.Add(nativeSlots[i][slot], restored[i][slot]);
            }
        }
        if (selectionContext != 0)
        {
            var context = state.Entities[selectionContext];
            if (!context.Fields.TryGetValue("native/cancellationInfo", out var info) || !registrations.TryGetValue(info.AsInt32(), out var registration)) throw new NotSupportedException("The native selection has no owned cancellation registration.");
            state.Entities[selectionContext] = context.WithField("native/cancellationRegistration", StateValue.Reference(registration));
        }
        foreach (var task in sourceTasks.Values)
        {
            if (!tasks.TryGetValue((int)task["Id"]!, out var promise) || (bool?)task["Fields"]?["cancelImmediately"] != true) continue;
            var registrationInfo = Reference(graph[(int)task["GraphRoot"]!], "/m_callbackInfo");
            if (registrationInfo == 0 || !registrations.TryGetValue(registrationInfo, out var registration)) throw new NotSupportedException("Immediate cancellation registration is absent from its captured slot.");
            state.Entities[promise] = state.Entities[promise].WithField("cancellationRegistration", StateValue.Reference(registration));
        }
        foreach (var root in ((JArray?)inventory["TweenGraphRoots"] ?? new JArray()).Values<int>())
        {
            var node = graph[root]; var callbacks = new List<string>(); var owner = 0L;
            if ((bool?)Field(node, "/active") == false) continue;
            var targetNode=Reference(node,"/target");var targetEntity=targetNode==0?0:(long?)graph[targetNode]["WorldEntity"]??0;
            if(targetEntity!=0&&state.Entities.TryGetValue(targetEntity,out var targetView)&&targetView.Definition=="native:DiceIconAnchor")
            {
                // DiceIcon's fades, punch and release callbacks only affect its view. Its numeral text steps consume shared Unity RNG.
                var scramble=(int?)Field(node,"/scrambleMode/value")??0;
                if(scramble!=0)
                {
                    if(scramble!=4||(int?)Field(node,"/loops")!=1||(bool?)Field(node,"/isPlaying")!=true||(int?)Field(node,"/updateType/value")!=0||(int?)Field(node,"/easeType/value")!=6)throw new NotSupportedException("Unbound native dice text tween profile.");
                    float Value(string name)=>StateValue.Float32Bits((int)(Field(node,"/"+name+"/f32bits")??throw new NotSupportedException("Missing dice tween clock."))).AsFloat32();
                    if(Value("timeScale")!=1)throw new NotSupportedException("Unbound dice tween time scale.");var end=(string?)Field(node,"/endValue")??throw new NotSupportedException("Missing dice text.");
                    var diceTween=NativeDicePresentation.Add(state,targetEntity,Value("delay"),Value("duration"),end.Length);state.Entities[diceTween]=state.Entities[diceTween].WithField("elapsed",StateValue.Float32(Value("position")+Math.Min(Value("delay"),Value("elapsedDelay"))));
                }
                continue;
            }
            if(((int?)Field(node,"/scrambleMode/value")??0)!=0)throw new NotSupportedException("A non-dice text tween consumes an unbound shared random stream.");
            var unsupportedCallback = ((JObject)node["References"]!).Properties().FirstOrDefault(p => p.Name.Substring(p.Name.LastIndexOf('/') + 1).StartsWith("on", StringComparison.Ordinal) &&
                !p.Name.EndsWith("/onComplete", StringComparison.Ordinal) && !p.Name.EndsWith("/onKill", StringComparison.Ordinal) && (int)p.Value != 0);
            if (unsupportedCallback != null) throw new NotSupportedException("Unbound native tween callback: " + unsupportedCallback.Name);
            foreach (var callbackReference in ((JObject)node["References"]!).Properties().Where(p => p.Name.EndsWith("/onComplete", StringComparison.Ordinal) || p.Name.EndsWith("/onKill", StringComparison.Ordinal)))
            {
                var callbackId = (int)callbackReference.Value; if (callbackId == 0) continue; var queue = new Queue<int>(); var seen = new HashSet<int>(); queue.Enqueue(callbackId);
                while (queue.Count > 0)
                {
                    var id = queue.Dequeue(); if (id == 0 || !seen.Add(id)) continue; var current = graph[id];
                    var entity = (long?)current["WorldEntity"] ?? 0; if (entity != 0 && state.Entities.ContainsKey(entity)) { owner = entity; continue; }
                    foreach (var cb in (JArray)current["Callbacks"]!)
                    {
                        var methodName = (string)cb["Method"]!;
                        // In the pinned host this closure only clears TMP text and CanvasGroup.alpha.
                        // Do not follow its visual anchors or exempt other callbacks on the same tween.
                        if((string?)cb["Assembly"]=="Witch"&&methodName=="Witch.UI.Window.CaptionUI+<>c__DisplayClass5_0.<ShowCaption>b__0")continue;
                        if ((string)cb["Assembly"]! != "Witch" || !new[] { "DeadEffect", "EffectOfThrowCard", "EffectOfBurnCard", "DrawEffect", "CardAnimationController", "ShuffleCardItems" }.Any(methodName.Contains))
                            throw new NotSupportedException("Unbound native tween delegate: " + methodName);
                        callbacks.Add(methodName); if ((int)cb["Target"]! > 0) queue.Enqueue((int)cb["Target"]!);
                    }
                    foreach (var reference in ((JObject)current["References"]!).Properties()) if ((int)reference.Value > 0) queue.Enqueue((int)reference.Value);
                }
            }
            if (callbacks.Count == 0) continue; // Pure visual interpolation has no callback edge in this mechanical projection.
            var methods = string.Join("\n", callbacks); string? program = null; var recipe = "imported-presentation";
            if (methods.Contains("DeadEffect") && owner != 0 && state.Entities[owner].Kind == EntityKind.Unit) { program = NativeEnemyDeathPrograms.Prefix + "destroy"; recipe = "enemy-death"; }
            else if (owner != 0 && state.Entities[owner].Kind == EntityKind.Card)
            {
                if (methods.Contains("EffectOfThrowCard") || methods.Contains("EffectOfBurnCard")) { program = NativeTurnCardPrograms.Prefix + "card-destroy"; recipe = "card-exit"; }
                else if (methods.Contains("DrawEffect") || methods.Contains("CardAnimationController")) { program = NativeTurnCardPrograms.Prefix + "draw-finish"; recipe = "draw-card"; }
            }
            else if (methods.Contains("ShuffleCardItems")) { owner = battle.Id; program = NativeTurnCardPrograms.Prefix + "shuffle-finish"; recipe = "shuffle"; }
            if (program == null) throw new NotSupportedException("Unbound native tween completion: " + methods);
            float Number(string suffix) => StateValue.Float32Bits((int)(Field(node, suffix + "/f32bits") ?? throw new NotSupportedException("Missing native tween timing: " + suffix))).AsFloat32();
            if ((int?)Field(node, "/loops") != 1 || (bool?)Field(node, "/isPlaying") != true || Number("/timeScale") != 1 || (int?)Field(node, "/updateType/value") != 0)
                throw new NotSupportedException("Mechanical tween import requires the declared single-pass normal-update recipe.");
            var remaining = Math.Max(0, Number("/duration") - Number("/position")) + Math.Max(0, Number("/delay") - Number("/elapsedDelay"));
            if (state.Entities[owner].Kind == EntityKind.Card) owner = NativeCardViewLifetime.Capture(state, owner, worldToken);
            var tween = NativePresentationTimeline.Request(state, owner, recipe, remaining, program, (bool?)Field(node, "/isIndependentUpdate") ?? false);
            if (recipe == "enemy-death") state.Entities[tween] = state.Entities[tween].WithField("killProgram", StateValue.Text(program));
        }
        foreach (var unit in state.Entities.Values.Where(e => e.Kind == EntityKind.Unit && e.Fields.TryGetValue("grave/entering", out var entering) && (entering.AsBoolean() || e.Fields["grave/reviving"].AsBoolean())).ToArray())
        {
            if (unit.Fields["grave/transition"].AsBoolean() || unit.Fields["grave/updateMode"].AsInt32() != 0) throw new NotSupportedException("The captured grave animator is outside its normal, non-transitioning state.");
            var iterator = coroutines.Where(c => ((string)c["Method"]!).Contains("StatusManager+<PlayGraveAnimationState>"))
                .Select(c => graph[(int)c["Iterator"]!]).SingleOrDefault(n => ((JObject)n["References"]!).Properties().Any(p => p.Name.Contains("__this") && (int)p.Value > 0 && (long?)graph[(int)p.Value]["WorldEntity"] == unit.Id))
                ?? throw new NotSupportedException("The active grave iterator and its timeout were not observed.");
            var timeoutBits = ((JObject)iterator["Fields"]!).Properties().Single(p => p.Name.Contains("timeoutAt") && p.Name.EndsWith("/f32bits", StringComparison.Ordinal));
            var timeoutAt = StateValue.Float32Bits((int)timeoutBits.Value).AsFloat32();
            var expectedState = (int?)Field(iterator, "/stateHash") ?? throw new NotSupportedException("The grave animation state identity is absent.");
            var revive = unit.Fields["grave/reviving"].AsBoolean(); var remaining = Math.Max(0, (1 - unit.Fields["grave/normalizedTime"].AsFloat32()) * unit.Fields["grave/length"].AsFloat32());
            var speed = unit.Fields["grave/speed"].AsFloat32(); if (speed > 0) remaining /= speed; else remaining = float.MaxValue;
            if (unit.Fields["grave/stateHash"].AsInt32() != expectedState) remaining = float.MaxValue;
            var grave = NativePresentationTimeline.Request(state, unit.Id, revive ? "grave-revive" : "grave-enter", remaining, NativeTurnCardPrograms.Prefix + (revive ? "grave-revive-finish" : "grave-enter-finish"));
            var timeout = timeoutAt == 0 ? 5f : Math.Max(0, timeoutAt - battle.Fields["clock/unscaledTime"].AsFloat32());
            state.Entities[grave] = state.Entities[grave].WithField("timeout", StateValue.Float32(timeout)).WithField("timeoutEnabled", StateValue.Boolean(true));
        }
        var clock = new NativeFrameClock((int)inventory["Frame"]!, StateValue.Float32Bits((int)inventory["DeltaTimeBits"]!).AsFloat32(), StateValue.Float32Bits((int)inventory["UnscaledDeltaTimeBits"]!).AsFloat32());
        NativeFrameSchedule.Create(state, battle.Id, clock, frameBindings);
        if(outside){Write("flow/admitted",StateValue.Boolean(true));if(selectionContext!=0){var outsideInput=state.Build();return new NativeBattleEnvironment(outsideInput,rules,new Dictionary<string,NativeDamageType>()).AdmitSelection(outsideInput,selectionContext,selection!.Prompt!);}return state.Build();}
        const string roundMethod = "FightManager+<DOAllAction>d__88";
        const string actionMethod = "FightManager+<DoAction>d__101";
        var rounds = coroutines.Where(entry => (string?)entry["Method"] == roundMethod).ToDictionary(entry => (long)entry["Id"]!);
        var roots = rounds.Values.Where(entry => !rounds.ContainsKey((long)entry["Parent"]!)).ToArray();
        if (roots.Length != 1)
            throw new NotSupportedException("The native frozen action round has no unique observed root.");
        var round = roots[0];
        var visited = new HashSet<long>();
        var localPlayer = battle.Fields["localPlayer"].AsReference();
        JObject roundNode;
        while (true)
        {
            var roundId = (long)round["Id"]!;
            roundNode = graph[(int)round["Iterator"]!];
            var host = Reference(roundNode, "/<>4__this");
            var yielded = Reference(roundNode, "/<>2__current");
            if (!visited.Add(roundId) || host == 0 || (long?)graph[host]["WorldEntity"] != battle.Id ||
                (int?)round["Owner"] != host || yielded == 0 || (int?)round["Yielded"] != yielded)
                throw new NotSupportedException("The native action round lost its observed host or yielded continuation.");
            var children = coroutines.Where(entry => (long)entry["Parent"]! == roundId).ToArray();
            if (children.Length != 1 || (int?)children[0]["Iterator"] != yielded || (int?)children[0]["Owner"] != host ||
                ((JArray)children[0]["Handles"]!).Count != 0)
                throw new NotSupportedException("The native action round has no unique inline continuation.");
            var child = children[0];
            var iteratorState = (int?)Field(roundNode, "/<>1__state");
            // The reviewed host yields the next round as its final operation.
            if (iteratorState == 7 && rounds.TryGetValue((long)child["Id"]!, out var next))
            {
                round = next;
                continue;
            }
            var actor = Reference(graph[yielded], "/fightObject");
            if (iteratorState != 3 || (string?)child["Method"] != actionMethod || visited.Count != rounds.Count ||
                actor == 0 || (long?)graph[actor]["WorldEntity"] != localPlayer)
                throw new NotSupportedException("The native action round does not uniquely yield the local player's action.");
            break;
        }
        var listRoot = ((JObject)roundNode["References"]!).Properties().Where(p => p.Name.Contains("tempList")).Select(p => (int)p.Value).Single();
        var order = new List<long>();
        void Traverse(int id, HashSet<int> path)
        {
            if (id == 0) return; if (!path.Add(id)) throw new NotSupportedException("Cyclic native action queue."); var node = graph[id];
            var root = Reference(node, "/_root"); if (root != 0) Traverse(root, path);
            else { Traverse(Reference(node, "/_left"), path); var key = Reference(node, "/_key"); if (key != 0) { var target = (long?)graph[key]["WorldEntity"] ?? 0; if (target == 0) throw new NotSupportedException("Unbound actor in native frozen round."); order.Add(target); } Traverse(Reference(node, "/_right"), path); }
            path.Remove(id);
        }
        Traverse(listRoot, new HashSet<int>());
        var currentIndex = ((JObject)roundNode["Fields"]!).Properties().Where(p => p.Name.Contains("<i>")).Select(p => (int)p.Value).Single();
        if (currentIndex < 0 || currentIndex >= order.Count || order[currentIndex] != localPlayer) throw new NotSupportedException("Native round cursor does not own the player boundary.");
        Write("flow/admitted", StateValue.Boolean(true)); Write("turn/resumeOrder", StateValue.References(order)); Write("turn/resumeIndex", StateValue.Int32(currentIndex));
        state.Boundary = NativeBattleBoundary.Read(state);
        if(handContext!=0){var handInput=state.Build();return new NativeBattleEnvironment(handInput,rules,new Dictionary<string,NativeDamageType>()).AdmitHandSelection(handInput,handContext,handSelection!.Prompt!);}
        if (selectionContext == 0) return state.Build();
        var input = state.Build(); return new NativeBattleEnvironment(input, rules, new Dictionary<string, NativeDamageType>()).AdmitSelection(input, selectionContext, selection!.Prompt!);
    }
}
