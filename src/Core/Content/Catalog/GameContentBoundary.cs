#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Presentation.Media;
using Witch.Core;
using XLua;

namespace Aura.Core.Content.Catalog
{
    internal sealed partial class GameContentBoundary : INativeContentBoundary
    {
        private static readonly (ContentKind Kind,DataType Table,string Folder)[] Tables =
        {
            (ContentKind.Card,DataType.Card,"Card"), (ContentKind.Role,DataType.RoleData,"RoleData"),
            (ContentKind.Career,DataType.Career,"Career"), (ContentKind.Partner,DataType.Partner,"Partner"),
            (ContentKind.BattlePartner,DataType.FightParent,"FightPartner"),
            (ContentKind.CardPack,DataType.CardPack,"CardPack"), (ContentKind.Buff,DataType.Buff,"Buff"),
            (ContentKind.Relic,DataType.Relic,"Relic"), (ContentKind.Blessing,DataType.Bless,"Blessing"),
            (ContentKind.Difficulty,DataType.Hard,"Hard"), (ContentKind.Enemy,DataType.Enemy,"Enemy"),
            (ContentKind.EnemyIntent,DataType.EnemyCard,"EnemyCard"), (ContentKind.Map,DataType.Map,"Map"),
            (ContentKind.Event,DataType.Event,"EventList"), (ContentKind.Keyword,DataType.KeyWords,"KeyWordsDic"),
            (ContentKind.Enchantment,DataType.EnchTag,"EnchTag")
        };
        private static GameContentBoundary? current;
        private static HashSet<string>? gameIds;
        internal static bool IsGameDefinition(string id)=>gameIds?.Contains(id)==true;
        private readonly GameConfigManager game = Singleton<GameConfigManager>.Instance;
        private readonly Action<string> log;
        private readonly Action changed;
        private readonly NativeCardViews views;
        internal IReadOnlyList<Api.Hosting.ViewInspection> Inspect(Api.Hosting.ScopeKind scope,long revision)=>views.Inspect(scope,revision);
        private readonly Dictionary<string,(IReadOnlyDictionary<string,string>? Baseline,IReadOnlyDictionary<string,string>? Effective)> modified =
            new Dictionary<string,(IReadOnlyDictionary<string,string>?,IReadOnlyDictionary<string,string>?)>(StringComparer.Ordinal);
        private bool compiled;
        public string Locale => Globals.Language ?? "zh-CN";

        internal GameContentBoundary(Action<string> log, Action changed,Func<string,string?> source,MediaResourcePool resources)
        {
            this.log = log; this.changed = changed;
            views = new NativeCardViews(source,log,resources,historicalCards.Contains);
            current = this;
            // The game's registry clears on the next load. Static callbacks consult only the current runtime.
            ModHookRegistry.AddAfter("GameConfigManager.PreCompileScripts",AfterCompile);
            // A card can have numeric placeholders only on its reverse. The native placeholder
            // callback is then never called, but the host still prepares its keyword preview.
            previewHook.Patch(AccessTools.Method(typeof(GameConfigManager),"CreateKeywordPreviewDataConfig",
                new[]{typeof(IDictionary<string,string>)}),postfix:new HarmonyMethod(typeof(GameContentBoundary),nameof(RememberNativePreview)));
            ModHookRegistry.AddAfter("GameRuntimeData.Init",AvailabilityChanged);
            ModHookRegistry.AddAfter("DictItem.Init",Bound);
            ModHookRegistry.AddAfter("DictionaryShowItem.Init",Bound);
            ModHookRegistry.AddAfter("ShopItem.Init",Bound);
            ModHookRegistry.AddAfter("CardItem.Init",Bound);
            ModHookRegistry.AddAfter("DictionaryUI.OnEnable",DictionaryOpened);
            ModHookRegistry.AddBefore("DictionaryUI.CreateData",FilterDictionary);
            views.AttachExisting();
        }

        public IEnumerable<NativeDefinition> Read(IEnumerable<ContentPackage> packages)
        {
            var sources = new Dictionary<(ContentKind,string),string?>();
            foreach (var pkg in packages)
                foreach (var file in pkg.Files)
                {
                    string[] parts = file.Key.Split('/');
                    if (file.Value.Role != "resource" || parts.Length != 3 ||
                        !(parts[0].Equals("Data",StringComparison.OrdinalIgnoreCase) || parts[0].Equals("Text",StringComparison.OrdinalIgnoreCase))) continue;
                    var mapped = Tables.FirstOrDefault(t=>t.Folder.Equals(parts[1],StringComparison.OrdinalIgnoreCase));
                    if (mapped.Folder == null) continue;
                    string extension = Path.GetExtension(parts[2]);
                    if (extension != ".csv" && extension != ".xlsx") continue;
                    try
                    {
                        var reader = Singleton<ExcelTableReader>.Instance;
                        using var data = extension == ".csv" ? reader.ReadCsvWindows(file.Value.FullPath) : reader.ReadExcel(file.Value.FullPath);
                        if (data.Rows.Count < 3) continue;
                        int idColumn = Array.IndexOf(data.Rows[0].ItemArray.Select(x=>Convert.ToString(x,CultureInfo.InvariantCulture)).ToArray(),"Id");
                        if (idColumn < 0) continue;
                        string prefix = pkg.Folder + "_" + Path.GetFileNameWithoutExtension(parts[2]) + "_";
                        for (int row=2; row<data.Rows.Count; row++)
                        {
                            string id = Convert.ToString(data.Rows[row][idColumn],CultureInfo.InvariantCulture) ?? "";
                            if (id.Length == 0) continue;
                            var key = (mapped.Kind,prefix + id.Replace("*",""));
                            if (sources.TryGetValue(key,out var earlier) && earlier != pkg.Provider) sources[key] = null;
                            else sources[key] = pkg.Provider;
                        }
                    }
                    catch (Exception ex) { Diag.For(log, "content.origin-unavailable")?.Write(("provider", pkg.Provider), ("file", file.Key), ("reason", ex.GetBaseException())); }
                }
            // AddNativeIds runs before installing mods on the first load. A later Init can retain old table rows.
            gameIds ??= new HashSet<string>(game.NativeIds,StringComparer.Ordinal);
            var dlc=game.Dlc??throw new InvalidOperationException("Native entitlement data is not ready.");
            foreach (var table in Tables)
            {
                var raw = game.GetTable(table.Table);
                if (raw?.dataDic == null) continue;
                foreach (var row in raw.dataDic)
                {
                    if(!HostContentAccess.Allows(dlc,row.Key,row.Value))continue;
                    bool knownPackage = sources.TryGetValue((table.Kind,row.Key),out var provider);
                    bool knownGame = !knownPackage && gameIds.Contains(row.Key);
                    var source = knownPackage && provider != null ? ContentSource.Package : knownGame ? ContentSource.Game : ContentSource.Unknown;
                    provider ??= knownGame ? "Game" : "Unknown";
                    yield return new NativeDefinition(table.Kind,row.Key,source,provider,row.Value);
                }
            }
            compiled = game.DataConfigCache.Count != 0;
        }

        public bool Cached(ContentKind kind, string id)
        {
            var spec = Tables.FirstOrDefault(t=>t.Kind == kind);
            if (spec.Folder == null) return false;
            var row = game.AllowedRow(spec.Table,id);
            return row != null && game.DataConfigCache.TryGetValue(id,out var cache) && cache.Type == spec.Table &&
                !cache.isCompiling && cache.data.Count == row.Count && row.All(x=>cache.data.TryGetValue(x.Key,out var value) && value == x.Value);
        }
        public (bool?,bool?) Admission(ContentKind kind, string id, IReadOnlyDictionary<string,string> fields)=>
            Admission(kind,id,fields,null);
        // Use the game's own pack filter once per list. Do not retain results
        // across queries: lobby membership and enabled packs may have changed.
        internal HashSet<string> EligibleCards(IEnumerable<string> ids)
        {
            var table=game.GetTable(DataType.Card);
            var candidates=new List<Dictionary<string,string>>();
            if(table!=null&&Singleton<GameRuntimeData>.Instance?.UseCardPack!=null)
                foreach(string id in ids)
                    if(!historicalCards.Contains(id)&&game.AllowedRow(DataType.Card,id) is {} row)candidates.Add(row);
            var accepted=new HashSet<string>(StringComparer.Ordinal);
            if(candidates.Count!=0)
                foreach(var row in game.CardPackCheck(candidates))
                    if(row.TryGetValue("Id",out string id))accepted.Add(id);
            return accepted;
        }
        internal (bool?,bool?) Admission(ContentKind kind,string id,IReadOnlyDictionary<string,string> fields,HashSet<string>? eligible)
        {
            if (!HostContentAccess.Allows(game.Dlc,id,fields)||kind == ContentKind.Card && historicalCards.Contains(id)) return (false,false);
            var profile = Singleton<GameRuntimeData>.Instance;
            if (profile?.UnLockDataConfigs == null) return (null,null);
            bool visible = !profile.IsLocked(id);
            if (kind != ContentKind.Card || profile.UseCardPack == null) return (visible,null);
            bool rarity = fields.TryGetValue("Rarity",out var r) && (r == "1" || r == "2" || r == "3" || r == "4");
            if (!visible || !rarity || !fields.TryGetValue("Type",out var t) || t == "诅咒") return (visible,false);
            if(eligible!=null)return (visible,eligible.Contains(id));
            var row = game.AllowedRow(DataType.Card,id);
            return (visible,row != null && game.CardPackCheck(new List<Dictionary<string,string>> { row }).Count != 0);
        }

        public Result<Unit> Apply(ContentKind kind,string id,IReadOnlyDictionary<string,string>? original,
            IReadOnlyDictionary<string,string>? before,IReadOnlyDictionary<string,string>? after)
        {
            var spec = Tables.FirstOrDefault(t=>t.Kind == kind);
            if(after!=null&&!HostContentAccess.Allows(game.Dlc,id,after))
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Unavailable native content.");
            var table = spec.Folder == null ? null : game.GetTable(spec.Table);
            if (table == null) return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Native table is unavailable: " + kind);
            table.dataDic.TryGetValue(id,out var oldRow);
            game.DataConfigCache.TryGetValue(id,out var cache);
            if (cache != null && cache.Type != spec.Table)
                return Result<Unit>.Failure(CoreErrorCode.Conflict,"Another native table owns the untyped instance cache key: " + id);
            if (before == null && (oldRow != null || cache != null))
                return Result<Unit>.Failure(CoreErrorCode.Conflict,"Native ID is already in use: " + id);
            if (before != null && oldRow == null)
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Native row disappeared: " + id);
            var changedFields = ChangedFields(before,after);
            bool newPrototype = cache == null || changedFields.Any(IsBehaviorField);
            var oldFields = oldRow == null ? null : new Dictionary<string,string>(oldRow,StringComparer.Ordinal);
            var oldCacheData = cache?.data;
            var keywords = kind == ContentKind.Card && compiled ? game.GetTable(DataType.KeyWords) : null;
            string keywordId = "CardKeyword_" + id;
            var oldKeyword = keywords?.GetOneById(keywordId);
            var oldKeywordFields = oldKeyword == null ? null : new Dictionary<string,string>(oldKeyword,StringComparer.Ordinal);
            game.DataConfigCache.TryGetValue(keywordId,out var oldKeywordCache);
            var oldKeywordCacheData = oldKeywordCache?.data;
            try
            {
                if (after == null)
                {
                    table.dataDic.Remove(id);
                    game.DataConfigCache.TryRemove(id,out _);
                }
                else
                {
                    var replacement = after.ToDictionary(x=>x.Key,x=>x.Value,StringComparer.Ordinal);
                    IDataConfig? prototype = null;
                    if (newPrototype) prototype = BuildPrototype(spec.Table,id,replacement,original);
                    if (oldRow != null) CopyFields(oldRow,replacement,changedFields.Where(f=>!IsBehaviorField(f)));
                    if (newPrototype)
                    {
                        table.dataDic[id] = replacement;
                        game.DataConfigCache[id] = prototype!;
                    }
                    // DataConfig wraps even its own table in a ReadOnlyDictionary. Only its setter can rebind it.
                    else if (cache != null) cache.data = oldRow!;
                }
                if (keywords != null) SynchronizeKeyword(id,original,after,changedFields);
            }
            catch (Exception ex)
            {
                try
                {
                    RestoreRow(table,id,oldRow,oldFields,cache,oldCacheData);
                    if (keywords != null) RestoreRow(keywords,keywordId,oldKeyword,oldKeywordFields,oldKeywordCache,oldKeywordCacheData);
                }
                catch (Exception undo)
                { return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,"Could not restore " + id + ": " + undo.GetBaseException().Message); }
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Native publication failed for " + id + ": " + ex.GetBaseException().Message);
            }
            if (kind == ContentKind.Card)
            {
                modified[id] = (original,after);
                if (compiled)
                {
                    if (after == null) views.UpdateMembership(id,false);
                    else if (before == null && !historicalCards.Contains(id)) views.UpdateMembership(id,true);
                    views.Refresh(id,changedFields,after);
                }
            }
            Diag.For(log, "content.native-applied")?.Write(
                ("id", id), ("fields", string.Join(",",changedFields)), ("cache", (after == null ? "removed" : Cached(kind,id).ToString())));
            return Result<Unit>.Success(Unit.Value);
        }

        private void RestoreRow(GameConfigData table,string id,Dictionary<string,string>? original,Dictionary<string,string>? saved,
            IDataConfig? cached,IDictionary<string,string>? previousCacheData)
        {
            if (original == null) table.dataDic.Remove(id);
            else
            {
                if (saved != null) { original.Clear(); foreach (var field in saved) original.Add(field.Key,field.Value); }
                table.dataDic[id]=original;
            }
            if (cached == null) game.DataConfigCache.TryRemove(id,out _);
            else { if (previousCacheData != null) cached.data=previousCacheData; game.DataConfigCache[id]=cached; }
        }

        private DataConfig BuildPrototype(DataType type,string id,Dictionary<string,string> values,IReadOnlyDictionary<string,string>? original)
        {
            var prototype = new DataConfig(values,new Dictionary<string,string>(),false,type);
            if (prototype.Type != type) throw new InvalidOperationException("A different native table already uses " + id);
            foreach (var field in values.Where(x=>x.Key.EndsWith("Script",StringComparison.Ordinal)))
            {
                bool fromHost = original != null && original.TryGetValue(field.Key,out var baseline) && baseline == field.Value;
                if (fromHost) { prototype.scriptExecutor.PreCompileScripts(field.Key); }
                else if (field.Value.Length != 0)
                {
                    if (!(prototype.scriptExecutor is ScriptExecutor) || ScriptExecutor.luaEnv == null)
                        throw new InvalidOperationException("The host Lua executor is unavailable for " + field.Key);
                    var fn = ScriptExecutor.luaEnv.LoadString(field.Value,id + "." + field.Key);
                    if (fn == null) throw new InvalidOperationException("Could not compile " + field.Key);
                    prototype.scriptExecutor.ScriptDict[field.Key] = (Action<ScriptExecutor>)(target => InvokeLua(target,fn));
                }
                // A deliberately empty override must suppress fallback to AllScripts' same-named built-in delegate.
                else prototype.scriptExecutor.ScriptDict[field.Key] = (Action<ScriptExecutor>)(_ => { });
                if (field.Value.Length != 0 && !prototype.scriptExecutor.ScriptDict.ContainsKey(field.Key))
                    throw new InvalidOperationException("The host produced no delegate for " + field.Key);
            }
            return prototype;
        }
        private static readonly Func<ScriptExecutor,LuaFunction,object[]> InvokeLua =
            (Func<ScriptExecutor,LuaFunction,object[]>)typeof(ScriptExecutor).GetMethod("CallLuaFunc",BindingFlags.Instance | BindingFlags.NonPublic)!
                .CreateDelegate(typeof(Func<ScriptExecutor,LuaFunction,object[]>));
        private static bool IsBehaviorField(string field) => field == "Tag" || field.EndsWith("Script",StringComparison.Ordinal);
        private static string[] ChangedFields(IReadOnlyDictionary<string,string>? before,IReadOnlyDictionary<string,string>? after)
        {
            var keys = (before?.Keys ?? Array.Empty<string>()).Concat(after?.Keys ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal);
            return keys.Where(k=>before == null || after == null || !before.TryGetValue(k,out var b) || !after.TryGetValue(k,out var a) || b != a)
                .OrderBy(k=>k,StringComparer.Ordinal).ToArray();
        }
        private static void CopyFields(IDictionary<string,string> destination,IReadOnlyDictionary<string,string> source,IEnumerable<string> names)
        { foreach (var field in names) { if (source.TryGetValue(field,out var value)) destination[field]=value; else destination.Remove(field); } }

        private void SynchronizeKeyword(string id,IReadOnlyDictionary<string,string>? baseline,IReadOnlyDictionary<string,string>? after,IEnumerable<string> fields)
        {
            var table = game.GetTable(DataType.KeyWords);
            if (table == null) return;
            string key = "CardKeyword_" + id;
            if (after == null) { table.dataDic.Remove(key); game.DataConfigCache.TryRemove(key,out _); return; }
            var keyword = table.GetOneById(key);
            if (keyword == null)
            {
                keyword = new Dictionary<string,string>(StringComparer.Ordinal) { ["Id"]=key, ["Type"]="Card" };
                table.dataDic[key] = keyword;
            }
            game.DataConfigCache.TryGetValue(id,out var card);
            keywordPreviews.TryGetValue(id,out var preview);
            string? script=after.TryGetValue("InitScript",out var init)?init:null;
            foreach (string f in fields)
            {
                string target;
                if (f.StartsWith("Name",StringComparison.Ordinal)) target = "Keywords" + f.Substring(4);
                else if (f.StartsWith("Description",StringComparison.Ordinal) || f == "Icon") target=f;
                else continue;
                if (!after.TryGetValue(f,out var value)) { keyword.Remove(target); continue; }
                // Native already formatted unchanged original placeholders when it built this row.
                if (target.StartsWith("Description",StringComparison.Ordinal))
                {
                    if (baseline!=null && baseline.TryGetValue(f,out var previous) && previous==value &&
                        savedKeyword.TryGetValue((key,target),out var saved)) value=saved;
                    else
                    {
                        if (baseline!=null && keyword.TryGetValue(target,out var was) && !savedKeyword.ContainsKey((key,target)))
                            savedKeyword.Add((key,target),was);
                        value=FormatKeywordDescription(value,card?.Vars,preview.Script==script?preview.Values:null);
                    }
                }
                keyword[target] = value;
            }
            if (game.DataConfigCache.TryGetValue(key,out var cachedKeyword)) cachedKeyword.data = keyword;
            else if (compiled) game.DataConfigCache[key] = new DataConfig(keyword,new Dictionary<string,string>(),false,DataType.KeyWords);
        }
        private readonly Dictionary<(string,string),string> savedKeyword = new Dictionary<(string,string),string>();
        private readonly Dictionary<string,(string? Script,IDictionary<string,string> Values)> keywordPreviews =
            new Dictionary<string,(string?,IDictionary<string,string>)>(StringComparer.Ordinal);
        private const string PreviewPatch="Aura.Core.Content.KeywordPreview";
        private readonly Harmony previewHook=new(PreviewPatch);
        private static void RememberNativePreview(DataConfig? __result,IDictionary<string,string> __0)
        {
            var boundary=current;
            if(boundary==null||__0==null||!__0.TryGetValue("Id",out var id)||string.IsNullOrEmpty(id))return;
            if(__result?.Vars==null){boundary.keywordPreviews.Remove(id);return;}
            boundary.keywordPreviews[id]=(__0.TryGetValue("InitScript",out var script)?script:null,
                new Dictionary<string,string>(__result.Vars,StringComparer.Ordinal));
        }
        internal static IDictionary<string,string>? PreviewValues(GameConfigManager host,string id,string? script)
        {
            var boundary=current;
            if(boundary==null||!ReferenceEquals(boundary.game,host)||!boundary.keywordPreviews.TryGetValue(id,out var preview)||
                preview.Script!=script||!HostContentAccess.Allows(host.Dlc,id))return null;
            return preview.Values;
        }
        private static readonly Regex OptionalKeywordValue=new Regex(@"\(\{.*?\}\)");
        private static readonly Regex KeywordValue=new Regex(@"\{(.*?)\}");
        internal static string FormatKeywordDescription(string text,IDictionary<string,string>? cache,IDictionary<string,string>? preview)
        {
            return KeywordValue.Replace(OptionalKeywordValue.Replace(text,""),match=>
            {
                string key=match.Groups[1].Value;
                if (int.TryParse(key,out var index)) key="DesVal"+(index+1).ToString(CultureInfo.InvariantCulture);
                if (cache!=null && cache.TryGetValue(key,out var cached) && !string.IsNullOrEmpty(cached)) return cached;
                if (preview!=null && preview.TryGetValue(key,out var observed) && !string.IsNullOrEmpty(observed)) return observed;
                return match.Value;
            });
        }

        private static void AfterCompile(ModHookContext context)
        {
            var instance = current;
            if (instance == null || !ReferenceEquals(context.Target,instance.game)) return;
            instance.compiled = true;
            foreach (var row in instance.modified)
                instance.SynchronizeKeyword(row.Key,row.Value.Baseline,row.Value.Effective,ChangedFields(row.Value.Baseline,row.Value.Effective));
            instance.changed();
        }
        private static void Bound(ModHookContext context) => current?.views.Bind(context.Target);
        private static void DictionaryOpened(ModHookContext context)
        {
            if (context.Target is Witch.UI.Window.DictionaryUI window) current?.views.DictionaryOpened(window);
        }
        private readonly HashSet<string> historicalCards = new HashSet<string>(StringComparer.Ordinal);
        private Harmony? packFilter;
        internal void SetHistorical(string id, bool historical)
        {
            if (!historical) { historicalCards.Remove(id); return; }
            if (packFilter == null)
            {
                var patch = new Harmony("Aura.Core.Workshop.CardAdmission");
                patch.Patch(AccessTools.Method(typeof(GameConfigManager), "CardPackCheck"), postfix: new HarmonyMethod(typeof(GameContentBoundary), nameof(FilterPack)));
                packFilter = patch;
            }
            historicalCards.Add(id);
        }
        internal void RefreshWorkListing(string id, bool admitted)
        { if (compiled) views.UpdateMembership(id, admitted); }
        private static void FilterPack(List<Dictionary<string,string>> __result)
        {
            var owner = current;
            if (owner != null && owner.historicalCards.Count > 0)
                __result.RemoveAll(row => row.TryGetValue("Id", out var id) && owner.historicalCards.Contains(id));
        }
        private static void FilterDictionary(ModHookContext context)
        {
            var owner = current;
            if (owner == null || owner.historicalCards.Count == 0 || context.Arguments.Length < 2 ||
                (string?)context.Arguments[1] != "Card" || context.Arguments[0] is not List<Dictionary<string,string>> candidates) return;
            // CreateData receives its own Getlines() list before building or paging the directory.
            candidates.RemoveAll(row => row.TryGetValue("Id", out var id) && owner.historicalCards.Contains(id));
        }
        private static void AvailabilityChanged(ModHookContext context) => current?.changed();
        public void Close()
        {
            if(ReferenceEquals(current,this))current=null;
            previewHook.UnpatchAll(PreviewPatch);
            keywordPreviews.Clear();
            packFilter?.UnpatchAll("Aura.Core.Workshop.CardAdmission");
            views.Close();
        }
    }
}
