using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json;

namespace Aura.Core.Presentation.Media
{
    internal sealed partial class MediaService
    {
        private static bool Id(string? value)=>Name(value,100)&&value!.All(c=>char.IsLetterOrDigit(c)||c=='_'||c=='-'||c=='.');
        private Result<string> Save(SessionAccess actor,PresentationDefinition spec,string? replacement)
        {
            var guard=actor.CheckControl();if(!guard.IsSuccess)return Result<string>.Failure(guard.Error);
            if(spec!=null&&!actor.CanDeclare(spec))
                return Fail<string>(CoreErrorCode.NotAuthorized,actor.Provider+"/"+actor.Module+" 无权登记表现 "+spec.LocalId);
            if(spec==null||!Id(spec.LocalId)||!Name(spec.Title,160)||!Subject(spec.Subject)||!Address(spec.Resource)||!ValidScenery(spec,actor.Provider.Value)||!ValidIconFrames(spec)||!ValidRoleAnimations(spec,actor.Provider.Value)||!ValidCardFrame(spec)||!ValidCardMaterial(spec)||
                spec.ReducedMotionResource is {} reduced&&(spec.Slot!=PresentationSlot.SkillScene||!ResourceId.TryParse(reduced,out _)||
                    !ResourceId.TryParse(spec.Resource,out _)||spec.AlternativeResources.Any(r=>!ResourceId.TryParse(r,out _))||
                    !spec.OrderedFallbacks||spec.AlternativeResources.Count!=1||reduced==spec.Resource||spec.AlternativeResources.Contains(reduced))||
                spec.AlternativeResources.Count>7||spec.AlternativeResources.Any(v=>!Address(v)||v==spec.Resource)||
                spec.AlternativeResources.Distinct(StringComparer.Ordinal).Count()!=spec.AlternativeResources.Count||
                !Enum.IsDefined(typeof(PresentationSlot),spec.Slot)||!Enum.IsDefined(typeof(PresentationSyncPolicy),spec.SyncPolicy)||
                double.IsNaN(spec.Seconds)||spec.Seconds<=0||spec.Seconds>300)
                return Fail<string>(CoreErrorCode.InvalidInput,"演出声明需要有效的身份、题目、素材及持续时间。");
            if(spec.Slot==PresentationSlot.RouteStory&&!HasRouteStorySubject(spec.Subject))
                return Fail<string>(CoreErrorCode.InvalidInput,"请先为该对象登记模式剧情。");
            string id=actor.Provider.Value+"/"+spec.LocalId;var next=new Declaration(id,spec);
            definitions.TryGetValue(id,out var prior);
            if(replacement!=null&&(id!=replacement||prior==null||!prior.Holders.Contains(actor)))
                return Fail<string>(CoreErrorCode.NotAuthorized,"本模块没有持有这项声明。");
            if(prior!=null&&prior.Signature!=next.Signature&&replacement==null)return Fail<string>(CoreErrorCode.Conflict,"已有同名的不同声明。");
            var affected=MediaChanges.For(spec.Slot);
            if(prior!=null)affected|=MediaChanges.For(prior.Spec.Slot);
            declaredSubjects=null;
            if(prior==null)definitions.Add(id,prior=next);
            else if(prior.Signature!=next.Signature){foreach(var holder in prior.Holders)next.Holders.Add(holder);definitions[id]=prior=next;}
            if(prior.Holders.Add(actor))actor.OnClose(()=>Remove(actor,id));
            if((affected&MediaRefresh.Field)!=0)fieldRevision++;
            if(spec.Slot==PresentationSlot.GuiEntryIcon||replacement!=null)GuiIconsChanged();
            optionsCache.Clear();dirty=true;signals?.RefreshBindings(affected);return Result<string>.Success(id);
        }
        private void Remove(SessionAccess actor,string id)
        {
            if(!definitions.TryGetValue(id,out var row)||!row.Holders.Remove(actor)||row.Holders.Count!=0)return;
            if(row.Spec.Slot==PresentationSlot.BattlefieldBackdrop)fieldRevision++;
            definitions.Remove(id);declaredSubjects=null;if(row.Spec.Slot==PresentationSlot.GuiEntryIcon)GuiIconsChanged();
            optionsCache.Clear();dirty=true;signals?.RefreshBindings(MediaChanges.For(row.Spec.Slot));
        }
        private sealed partial class Api:IPresentationApi,IVisualPreferences,IRegisteredPresentationSubjects,IRouteStoryPresentation,ICardMaterialApi,IPresentationSyncApi
        {
            private readonly MediaService world;private readonly SessionAccess actor;
            internal Api(MediaService world,SessionAccess actor){this.world=world;this.actor=actor;}
            private Result<T> RegisterTheme<T>(Func<Result<T>> register)
            {
                var ready=actor.CheckContentControl();
                return ready.IsSuccess?register():Result<T>.Failure(ready.Error);
            }
            public Result<Unit> RegisterRouteStory(string modeLocalId,string nativeEvent)=>RegisterTheme(()=>world.RegisterRouteStory(actor,modeLocalId,nativeEvent));
            public Result<PresentationSyncState> GetSyncState(ScopeRef scope,PresentationSlot slot)
            {
                var ok=actor.CheckRead(scope);if(!ok.IsSuccess)return Result<PresentationSyncState>.Failure(ok.Error);
                if(!Enum.IsDefined(typeof(PresentationSlot),slot)||slot==PresentationSlot.RouteStory)
                    return Fail<PresentationSyncState>(CoreErrorCode.InvalidInput,"仅支持可配置的个人演出。");
                var policy=world.ResolveSlotSyncPolicy(scope,slot,out _,out var syncKey);
                return Result<PresentationSyncState>.Success(new PresentationSyncState(slot,syncKey,policy,world.PersonalSlotEnabled(scope,slot),
                    !IsFixedLocalSyncSlot(CanonicalSyncSlot(slot))));
            }
            public Result<bool> CanShare(ScopeRef scope,PresentationSlot slot,string? optionId=null)
            {
                var ok=actor.CheckRead(scope);if(!ok.IsSuccess)return Result<bool>.Failure(ok.Error);
                if(!Enum.IsDefined(typeof(PresentationSlot),slot)||slot==PresentationSlot.RouteStory)
                    return Fail<bool>(CoreErrorCode.InvalidInput,"仅支持可配置的个人演出。");
                return Result<bool>.Success(world.CanShareOption(scope,slot,optionId,allowWildcardWhenNull:true));
            }
            public Result<IReadOnlyDictionary<string,string>> ReadOverrides(ScopeRef scope,PresentationSlot slot)
            {
                var guard=actor.CheckRead(scope);
                if(!guard.IsSuccess)return Result<IReadOnlyDictionary<string,string>>.Failure(guard.Error);
                if(!actor.HasLocalPlayer||!(IsCardLayer(slot)||slot==PresentationSlot.RoleSkin))
                    return Fail<IReadOnlyDictionary<string,string>>(CoreErrorCode.NotAuthorized,"当前没有可用的个人外观。");
                var local=world.preferences.GetEffectiveSetting(world.fields[(slot,"")],scope);
                if(!local.IsSuccess)return Result<IReadOnlyDictionary<string,string>>.Failure(local.Error);
                var rows=SubjectSelections(local.Value.PlayerJson);
                if(!rows.IsSuccess)return Result<IReadOnlyDictionary<string,string>>.Failure(rows.Error);
                var result=rows.Value.Properties().ToDictionary(p=>p.Name,p=>(string)p.Value!,StringComparer.Ordinal);
                var global=world.preferences.GetEffectiveSetting(world.fields[(slot,"*")],scope);
                if(!global.IsSuccess)return Result<IReadOnlyDictionary<string,string>>.Failure(global.Error);
                if(global.Value.PlayerJson is string raw&&JsonConvert.DeserializeObject<string>(raw) is {Length:>0} key)result["*"]=key;
                return Result<IReadOnlyDictionary<string,string>>.Success(result);
            }
            public Result<IReadOnlyDictionary<string,string>> ListSubjects(ScopeRef scope,PresentationSlot slot,string? language=null)
            {
                var ok=actor.CheckRead(scope);if(!ok.IsSuccess)return Result<IReadOnlyDictionary<string,string>>.Failure(ok.Error);
                if(!Enum.IsDefined(typeof(PresentationSlot),slot)||slot==PresentationSlot.RouteStory)return Fail<IReadOnlyDictionary<string,string>>(CoreErrorCode.InvalidInput,"此槽位无法管理个人偏好。");
                var map=world.definitions.Values.Where(d=>d.Spec.Slot==slot&&d.Spec.Subject!="*").OrderByDescending(d=>d.Spec.IsDefault)
                    .ThenByDescending(d=>d.Spec.Priority).ThenBy(d=>d.Id,StringComparer.Ordinal).GroupBy(d=>d.Spec.Subject,StringComparer.Ordinal)
                    .ToDictionary(g=>g.Key,g=>g.First().Spec.Atmosphere?.Status?.Title.Resolve(language)??g.First().Spec.Title,StringComparer.Ordinal);
                if(slot is PresentationSlot.CardFrame or PresentationSlot.CardMaterial)world.signals?.AddVisibleCardSubjects(map);
                if(slot!=PresentationSlot.CardMaterial)
                    foreach(var pair in world.content.ResourceStore.Subjects(ResourceTarget.UseFor(slot)))
                        if(!map.ContainsKey(pair.Subject))map.Add(pair.Subject,GuiControls.ResourceTitle(pair.Resource,language));
                if(slot is PresentationSlot.CardSound or PresentationSlot.CardScene or PresentationSlot.Voice)
                {
                    var catalog=world.content.Bind(actor);
                    foreach(var subject in map.Keys.ToArray())
                    {
                        string target=subject,suffix="";
                        if(slot==PresentationSlot.Voice)
                        {
                            if(!PresentationSubjects.TryVoiceEvent(subject,language,out target,out suffix))continue;
                        }
                        var row=catalog.ResolveNative(slot==PresentationSlot.Voice?ContentKind.Career:ContentKind.Card,target,scope,language);
                        if(row.IsSuccess&&row.Value.IsAvailable&&row.Value.IsVisible!=false&&!string.IsNullOrWhiteSpace(row.Value.Name))
                            map[subject]=row.Value.Name+suffix;
                    }
                }
                // Multiple roles may intentionally share one picture. The subject name belongs to the role.
                if(slot is PresentationSlot.MealScene or PresentationSlot.RoleSkin or PresentationSlot.LowHealthScene)
                {
                    var catalog=world.content.Bind(actor);
                    foreach(var subject in map.Keys.ToArray())
                    {
                        string? career=PresentationSubjects.CareerFor(slot,subject);
                        if(career==null)continue;
                        var row=catalog.ResolveNative(ContentKind.Career,career,scope,language);
                        if(row.IsSuccess&&row.Value.IsAvailable&&!string.IsNullOrWhiteSpace(row.Value.Name))
                            map[subject]=row.Value.Name;
                    }
                }
                // Keep a way back to a personal override even after its provider leaves the room.
                var prior=world.preferences.GetEffectiveSetting(world.fields[(slot,"")],scope);
                if(prior.IsSuccess)
                {
                    var rows=SubjectSelections(prior.Value.PlayerJson);
                    if(rows.IsSuccess)foreach(var row in rows.Value.Properties())
                        if(!map.ContainsKey(row.Name))map.Add(row.Name,"已保存的选择");
                }
                return Result<IReadOnlyDictionary<string,string>>.Success(new System.Collections.ObjectModel.ReadOnlyDictionary<string,string>(map));
            }
            public Result<string> RegisterPresentation(PresentationDefinition definition)=>world.Save(actor,definition,null);
            public Result<Unit> UpdatePresentation(string qualifiedId,PresentationDefinition replacement)
            {if(!Name(qualifiedId))return Fail<Unit>(CoreErrorCode.InvalidInput,"需要原声明身份。");var saved=world.Save(actor,replacement,qualifiedId);return saved.IsSuccess?Ok():Result<Unit>.Failure(saved.Error);}
            public Result<Unit> WithdrawPresentation(string qualifiedId)
            {
                var h=actor.CheckControl();if(!h.IsSuccess)return h;
                if(!Name(qualifiedId)||!world.definitions.TryGetValue(qualifiedId,out var row)||!row.Holders.Contains(actor))return Fail<Unit>(CoreErrorCode.NotAuthorized,"当前模块未持有这项演出声明。");
                world.Remove(actor,qualifiedId);return Ok();
            }
            public Result<PresentationChoices> GetPresentationChoices(ScopeRef scope,PresentationSlot slot,string subject,string? nativeResource=null)
            {
                if(slot==PresentationSlot.RouteStory)return Fail<PresentationChoices>(CoreErrorCode.InvalidInput,"模式剧情只由原剧情页面触发。");
                var h=actor.CheckRead(scope);world.optionsCache.Remove((scope,slot,AssetSubject(slot,subject)));return h.IsSuccess&&actor.HasLocalPlayer?world.Choices(scope,slot,subject,nativeResource):
                h.IsSuccess?Fail<PresentationChoices>(CoreErrorCode.NotAuthorized,"当前没有本机玩家视角。"):Result<PresentationChoices>.Failure(h.Error);
            }
            public Result<StepId> SetPreference(IStagingContext transaction,PresentationChoices original,string? option)
            {
                if(transaction==null||original==null||!transaction.Scope.Equals(original.Scope)||!actor.HasLocalPlayer||original.Player!=actor.LocalPlayer.Id)
                    return Fail<StepId>(CoreErrorCode.InvalidInput,"个人设置必须使用同一玩家、范围和原预览。");
                var health=world.operations.ValidateStaging(actor,transaction);if(!health.IsSuccess)return Result<StepId>.Failure(health.Error);
                world.optionsCache.Remove((transaction.Scope,original.Slot,AssetSubject(original.Slot,original.Subject)));
                var now=world.Choices(transaction.Scope,original.Slot,original.Subject,null);
                if(!now.IsSuccess)return Result<StepId>.Failure(now.Error);
                if(now.Value.Setting!=original.Setting||now.Value.Revision.Value!=original.Revision.Value||now.Value.DefaultRevision!=original.DefaultRevision)
                    return Fail<StepId>(CoreErrorCode.StaleRevision,"个人设置在预览后已变化。");
                if(option!=null)
                {
                    var before=original.Options.FirstOrDefault(o=>o.Id==option&&o.Available);
                    var current=now.Value.Options.FirstOrDefault(o=>o.Id==option&&o.Available);
                    if(current==null||before==null)return Fail<StepId>(CoreErrorCode.SourceUnavailable,"该选项的原件已不可用。");
                    if(!current.MatchesSource(before))
                        return Fail<StepId>(CoreErrorCode.StaleRevision,"素材已更新，请重新预览。");
                }
                var settings=world.settings.Bind(actor);
                if(original.Subject!="*")
                {
                    var staged=settings.GetEffectiveSetting(original.Setting,transaction.Scope,transaction);
                    if(!staged.IsSuccess)return Result<StepId>.Failure(staged.Error);
                    var rows=SubjectSelections(staged.Value.PlayerJson);if(!rows.IsSuccess)return Result<StepId>.Failure(rows.Error);
                    if(option==null)rows.Value.Remove(original.Subject);else rows.Value[original.Subject]=option;
                    option=rows.Value.Count==0?null:rows.Value.ToString(Formatting.None);
                }
                return option==null?settings.ClearPlayerOverride(transaction,original.Setting,original.Revision):
                    settings.SetPlayerOverride(transaction,original.Setting,original.Revision,JsonConvert.SerializeObject(option));
            }
            public Result<PresentationReceipt> RequestPresentation(PresentationRequest request)=>world.Begin(actor,request);
            public Result<PresentationContinuation> ContinueStoryWith<TPayload>(string playbackId,ActionRequest<TPayload> action)=>world.EnqueueStory(actor,playbackId,action);
            public Result<PresentationContinuation> GetStoryContinuation(string continuationId)
            {
                var health=actor.CheckRead(actor.Runtime);if(!health.IsSuccess)return Result<PresentationContinuation>.Failure(health.Error);
                return actor.HasLocalPlayer&&world.continuations.TryGetValue(continuationId??"",out var row)&&ReferenceEquals(row.Owner,actor)&&row.Playback.Player==actor.LocalPlayer.Id?
                    Result<PresentationContinuation>.Success(row.Read()):Fail<PresentationContinuation>(CoreErrorCode.SourceUnavailable,"没有属于当前模块和玩家的剧情续步。");
            }
            public Result<StepId> StagePresentation(IStagingContext child,PresentationRequest request)
            {
                if(child==null||request==null||!child.Scope.Equals(request.Scope)||!Name(request.Operation)||!Name(request.Step))
                    return Fail<StepId>(CoreErrorCode.InvalidInput,"演出续步应使用原操作的具名子事务和同一作用域。");
                string target="media/"+Key(request.Operation,request.Step);
                return world.operations.StageMemory(actor,child,target,()=>actor.CheckRead(request.Scope),()=>{},()=>{
                    var result=world.Begin(actor,request,true);
                    if(!result.IsSuccess)Diag.For(world.log, "presentation.child-unavailable")?.Write(("operation", request.Operation), ("reason", result.Error.Message));});
            }
            public Result<IDisposable> ObservePlayback(string playbackId,Action<PresentationReceipt> listener)
            {
                var previous=GetPlayback(playbackId);if(!previous.IsSuccess)return Result<IDisposable>.Failure(previous.Error);
                if(listener==null)return Fail<IDisposable>(CoreErrorCode.InvalidInput,"需要有效的状态接收者。");
                var watch=new Watch(world,actor,world.jobs[playbackId],listener);world.watchers.Add(watch);actor.OnClose(watch.Dispose);watch.Update();
                return Result<IDisposable>.Success(watch);
            }
            public Result<PresentationReceipt> StopPresentation(string playbackId)
            {
                var h=actor.CheckControl();if(!h.IsSuccess)return Result<PresentationReceipt>.Failure(h.Error);
                if(!world.jobs.TryGetValue(playbackId??"",out var job)||!actor.HasLocalPlayer||job.Player!=actor.LocalPlayer.Id||!actor.CheckRead(job.Scope).IsSuccess)return Fail<PresentationReceipt>(CoreErrorCode.SourceUnavailable,"当前没有该演出。");
                world.SkipLocal(job);return Result<PresentationReceipt>.Success(job.Read());
            }
            public Result<PresentationReceipt> GetPlayback(string playbackId)
            {
                var h=actor.CheckRead(actor.Runtime);if(!h.IsSuccess)return Result<PresentationReceipt>.Failure(h.Error);
                return world.jobs.TryGetValue(playbackId??"",out var job)&&actor.HasLocalPlayer&&job.Player==actor.LocalPlayer.Id&&actor.CheckRead(job.Scope).IsSuccess?
                    Result<PresentationReceipt>.Success(job.Read()):Fail<PresentationReceipt>(CoreErrorCode.SourceUnavailable,"当前没有该演出的回执。");
            }
            public Result<IReadOnlyList<PresentationReceipt>> GetRecent(ScopeRef scope)
            {
                var h=actor.CheckRead(scope);return h.IsSuccess?Result<IReadOnlyList<PresentationReceipt>>.Success(Array.AsReadOnly(world.jobs.Values.Where(j=>actor.HasLocalPlayer&&j.Player==actor.LocalPlayer.Id&&j.Scope.Equals(scope)).OrderByDescending(j=>j.Order).Take(32).Select(j=>j.Read()).ToArray())):Result<IReadOnlyList<PresentationReceipt>>.Failure(h.Error);
            }
            public Result<IDisposable> ObserveRecent(ScopeRef scope,Action<IReadOnlyList<PresentationReceipt>> listener)
            {
                var first=GetRecent(scope);if(!first.IsSuccess)return Result<IDisposable>.Failure(first.Error);
                if(listener==null||!actor.HasLocalPlayer)return Fail<IDisposable>(CoreErrorCode.InvalidInput,"需要本机玩家及有效接收者。");
                var watch=new RecentWatch(this,world,actor,scope,listener);world.recentWatchers.Add(watch);actor.OnClose(watch.Dispose);
                watch.Notify();return Result<IDisposable>.Success(watch);
            }
        }
    }
}
