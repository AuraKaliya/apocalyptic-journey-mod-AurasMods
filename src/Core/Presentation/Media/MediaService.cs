using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Adventure.Events;
using Aura.Core.Combat.Cards;
using Aura.Core.Combat.Careers;
using Aura.Core.Combat.Effects;
using Aura.Core.Content.Catalog;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.Settings;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Presentation.Media
{
    internal sealed partial class MediaService
    {
        private sealed class Declaration
        {
            internal readonly string Id,Signature;internal readonly PresentationDefinition Spec;
            internal readonly HashSet<SessionAccess> Holders=new HashSet<SessionAccess>();
            internal Declaration(string id,PresentationDefinition spec){Id=id;Spec=spec;Signature=JsonConvert.SerializeObject(spec);}
        }
        internal sealed class Asset
        {
            public string Id="",Resource="",Version="",Digest="",Kind="";
            public double Seconds;
            [JsonIgnore] internal string Path="";
            internal string Identity=>Key(Resource,Version,Digest,Kind);
        }
        private sealed class Playback
        {
            internal readonly string Id,Owner,Signature;internal readonly PresentationRequest Request;
            internal readonly ScopeRef Scope;
            internal readonly Asset[] Candidates;
            internal readonly Dictionary<string,bool[]> Votes=new Dictionary<string,bool[]>(StringComparer.Ordinal);
            internal readonly HashSet<string> Members=new HashSet<string>(StringComparer.Ordinal),Finished=new HashSet<string>(StringComparer.Ordinal);
            internal readonly HashSet<string> Skipped=new HashSet<string>(StringComparer.Ordinal);
            internal readonly Dictionary<string,long> AliveUntil=new Dictionary<string,long>(StringComparer.Ordinal);
            internal readonly Dictionary<string,double> LastPosition=new Dictionary<string,double>(StringComparer.Ordinal);
            internal PresentationStatus Status=PresentationStatus.Checking;
            internal int Selected=-1;
            internal bool Released,LocalFinished,Chosen,Running,Replica,Persistent;
            internal readonly HashSet<string> TerminalAcks=new HashSet<string>(StringComparer.Ordinal);
            internal string Reason="",Room="",Player="",LocalResult="";internal long Deadline,RoomGeneration,NextPulse,Order;internal string Coordinator="";
            internal DateTime? LocalStartedUtc,ReleasedUtc;
            internal Playback(string id,string owner,PresentationRequest input,Asset[] options,string signature)
            {Id=id;Owner=owner;Request=input;Scope=input.Scope;Candidates=options;Signature=signature;Released=input.Release==StoryRelease.Immediate;}
            internal PresentationReceipt Read()
            {
                var selected=Selected>=0&&Selected<Candidates.Length?Candidates[Selected]:null;
                return new PresentationReceipt(Id,Request.Operation,Request.Step,Request.Slot,Request.Subject,Request.Audience,Status,
                    selected?.Id,selected?.Resource,selected?.Version,string.IsNullOrEmpty(selected?.Digest)?null:selected!.Digest,LocalStartedUtc,ReleasedUtc,Released,Reason);
            }
        }
        private readonly ScopeCatalog scopes;
        private readonly SessionAccess owner;
        private readonly SettingsService settings;
        private readonly ISettingsApi preferences;
        private readonly ContentCatalog content;
        private readonly NetworkActionService network;
        private readonly CombatCardService cards;
        private readonly CombatEffectsService effects;private readonly CareerRuleService careers;
        private readonly AdventureEventService events;
        private readonly OperationCoordinator operations;
        private readonly Action<string> log;
        private readonly Dictionary<string,Declaration> definitions=new Dictionary<string,Declaration>(StringComparer.Ordinal);
        private readonly Dictionary<(PresentationSlot Slot,string Subject),string> fields=new Dictionary<(PresentationSlot,string),string>();
        private readonly Dictionary<string,Playback> jobs=new Dictionary<string,Playback>(StringComparer.Ordinal);
        private readonly Dictionary<(PresentationSlot,string),string> lastDefault=new Dictionary<(PresentationSlot,string),string>();
        private readonly Dictionary<(ScopeRef,PresentationSlot,string,string),string> lastActual=new Dictionary<(ScopeRef,PresentationSlot,string,string),string>();
        private readonly Dictionary<(ScopeRef Scope,PresentationSlot Slot,string Subject),IReadOnlyList<PresentationOption>> optionsCache=new Dictionary<(ScopeRef,PresentationSlot,string),IReadOnlyList<PresentationOption>>();
        private long optionsRevision=-1,nextPlayback;
        private readonly IDisposable projection;
        private NativeMediaPlayer? player;
        private NativeMediaSignals? signals;
        private bool dirty,closed;
        private static long Now=>(long)(System.Diagnostics.Stopwatch.GetTimestamp()*(TimeSpan.TicksPerSecond/(double)System.Diagnostics.Stopwatch.Frequency));
        private static string Key(params string[] parts)=>AtomicFileStore.Key(new JArray(parts).ToString(Formatting.None));
        // Material declarations can be validated before Unity creates a renderer.
        // Keep named HTML colors on the host's own palette.
        private static bool ValidTint(string? value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            if (value![0] != '#') return UnityEngine.ColorUtility.TryParseHtmlString(value, out _);
            return value.Length is 4 or 5 or 7 or 9 && value.Skip(1).All(Uri.IsHexDigit);
        }

        private static bool Name(string? s,int max=200)=>!string.IsNullOrWhiteSpace(s)&&s!.Length<=max&&s==s.Trim()&&!s.Any(char.IsControl);
        private static Result<T> Fail<T>(CoreErrorCode code,string why)=>Result<T>.Failure(code,why);
        private static Result<Unit> Ok()=>Result<Unit>.Success(Unit.Value);
        internal MediaService(ScopeCatalog scopes,ContentCatalog content,SettingsService settings,NetworkActionService network,CombatCardService cards,CombatEffectsService effects,
            CareerRuleService careers,AdventureEventService events,OperationCoordinator operations,Action<string> log)
        {
            this.scopes=scopes;this.content=content;this.settings=settings;this.network=network;this.cards=cards;this.effects=effects;this.careers=careers;this.events=events;this.operations=operations;this.log=log;
            owner=new SessionAccess(scopes,"Core","PresentationSignals",log);preferences=settings.Bind(owner);
            foreach(PresentationSlot slot in Enum.GetValues(typeof(PresentationSlot))){EnsureField(slot,"*");EnsureField(slot,"");}
            RegisterScenerySettings();RegisterIconSettings();RegisterAudioSwitches();RegisterMaterialSettings();
            projection=network.RegisterMemberProjection("Presentation.Signals",Project,Accept);
            network.PresentationReceived+=Receive;network.MembershipChanged+=Membership;network.Ticked+=Tick;scopes.Released+=CloseScope;
        }
        internal IPresentationApi Bind(SessionAccess access)=>new Api(this,access);
        internal void OriginalMeal(ScopeRef scope,OwnerRef actor,string operation,string food)=>signals?.OriginalMeal(scope,actor,operation,food);
        internal void AttachNative(GUI.ModeCards modeCards)
        {
            if(player!=null||closed)return;
            player=NativeMediaPlayer.Create(log);signals=new NativeMediaSignals(this,player,cards,effects,careers,events,preferences,owner,scopes,log,modeCards);
        }
        internal void Close()
        {
            if(closed)return;closed=true;
            signals?.Dispose();signals=null;
            foreach(var job in jobs.Values.ToArray())Stop(job,"运行时结束。");
            foreach(var watch in watchers.ToArray())watch.Dispose();
            foreach(var watch in recentWatchers.ToArray())watch.Dispose();
            player?.Dispose();player=null;projection.Dispose();network.PresentationReceived-=Receive;network.MembershipChanged-=Membership;network.Ticked-=Tick;scopes.Released-=CloseScope;
            routes.Clear();openRoutes.Clear();owner.Close();jobs.Clear();definitions.Clear();declaredSubjects=null;fields.Clear();
        }
        private void CloseScope(ScopeRef scope)
        {
            CloseRoutes(scope);
            foreach(var job in jobs.Values.Where(j=>j.Scope.Equals(scope)).ToArray()){Stop(job,"原演出作用域已结束。");jobs.Remove(job.Id);}
            foreach(var watch in watchers.Where(w=>w.InScope(scope)).ToArray())watch.Dispose();
            foreach(var watch in recentWatchers.Where(w=>w.Scope.Equals(scope)).ToArray())watch.Dispose();
            foreach(var key in lastActual.Keys.Where(k=>k.Item1.Equals(scope)).ToArray())lastActual.Remove(key);
            foreach(var key in optionsCache.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())optionsCache.Remove(key);
            foreach(var key in continuations.Where(p=>p.Value.Playback.Scope.Equals(scope)).Select(p=>p.Key).ToArray())continuations.Remove(key);
        }
        internal void Actual(ScopeRef scope,PresentationSlot slot,string subject,string value)
        {if(owner.HasLocalPlayer)lastActual[(scope,slot,subject,owner.LocalPlayer.Id)]=value;}
        internal void ProfileChanged(){GuiIconsChanged();lastActual.Clear();lastDefault.Clear();optionsCache.Clear();}
        internal Asset[] PersonalAssets(ScopeRef scope,PresentationSlot slot,string subject)
        {
            if(!owner.HasLocalPlayer||closed||!scopes.IsLive(scope)||!PersonalSlotEnabled(scope,slot))return Array.Empty<Asset>();
            var choice=Choices(scope,slot,subject,null,runtimeOnly:true);if(!choice.IsSuccess)return Array.Empty<Asset>();
            if(choice.Value.Selection==OriginalCardStyle)return Array.Empty<Asset>();
            var options=choice.Value.Options.Where(o=>o.Available).ToDictionary(o=>o.Id,StringComparer.Ordinal);
            var ids=new List<string>();if(choice.Value.Selection!=null&&options.ContainsKey(choice.Value.Selection))ids.Add(choice.Value.Selection);
            ids.AddRange(DefaultIds(slot,subject,options.Keys));
            var list=new List<Asset>();
            foreach(string id in ids.Distinct(StringComparer.Ordinal))
            {
                if(definitions.TryGetValue(id,out var declaration))
                {
                    foreach(var resource in Takes(declaration.Spec,options[id],true))
                    {
                        var option=Resolve(slot,id,resource,declaration.Spec.Seconds,scope);
                        if(option.IsSuccess)list.Add(option.Value);
                    }
                }
                else
                {
                    var item=Resolve(slot,id,options[id].Resource,3,scope);
                    if(item.IsSuccess)list.Add(item.Value);
                }
            }
            return list.ToArray();
        }
        internal long GuiIconRevision {get;private set;}
        internal void GuiIconsChanged()=>GuiIconRevision++;
        internal string? GuiEntryArtwork(ScopeRef scope,string entry)
        {
            const PresentationSlot slot=PresentationSlot.GuiEntryIcon;
            if(!Entries(slot,entry).Any())return null;
            return Preferred(scope,slot,entry)?.Path;
        }
        internal Asset? Preferred(ScopeRef scope,PresentationSlot slot,string subject)
            =>PersonalAssets(scope,slot,subject).FirstOrDefault();
        private HashSet<(PresentationSlot Slot,string Subject)>? declaredSubjects;
        internal bool DeclaredSubject(PresentationSlot slot,string subject)
        {
            declaredSubjects??=new HashSet<(PresentationSlot,string)>(definitions.Values.Select(d=>(d.Spec.Slot,d.Spec.Subject)));
            return declaredSubjects.Contains((slot,subject));
        }
        // A personal published resource may be selected even without a MOD default.
        // Read the two settings only once for each active scope and slot.
        private readonly Dictionary<(ScopeRef,PresentationSlot),HashSet<string>> selectedIcons=new();
        internal void ForgetIconSelections()=>selectedIcons.Clear();
        internal bool CanOverrideIcon(PresentationSlot slot,string subject)
        {
            if(DeclaredSubject(slot,subject)||DeclaredSubject(slot,"*"))return true;
            if(!owner.HasLocalPlayer||closed)return false;
            var scope=NativeScope();
            if(!selectedIcons.TryGetValue((scope,slot),out var names))
            {
                var local=preferences.GetEffectiveSetting(fields[(slot,"")],scope);
                var global=preferences.GetEffectiveSetting(fields[(slot,"*")],scope);
                if(!local.IsSuccess||!global.IsSuccess)return true;
                var rows=SubjectSelections(local.Value.PlayerJson);
                if(!rows.IsSuccess)return true;
                names=new HashSet<string>(rows.Value.Properties().Select(p=>p.Name),StringComparer.Ordinal);
                if(!string.IsNullOrEmpty(global.Value.PlayerJson)&&global.Value.PlayerJson!="null")names.Add("*");
                selectedIcons[(scope,slot)]=names;
            }
            return names.Contains("*")||names.Contains(subject);
        }
        internal string? NativeSignal(ScopeRef scope,PresentationSlot slot,string subject,string operation,string step)
        {
            if(!owner.HasLocalPlayer||Preferred(scope,slot,subject)==null)return null;
            var input=new PresentationRequest(scope,slot,subject,operation,step);
            var result=Begin(owner,input,true,slot==PresentationSlot.BattleMusic);return result.IsSuccess?result.Value.Id:null;
        }
        internal void EndSignal(string id){if(jobs.TryGetValue(id,out var previous))Stop(previous,"原生播放身份已切换。");}
        private string EnsureField(PresentationSlot slot,string subject)
        {
            if(fields.TryGetValue((slot,subject),out var key))return key;
            bool perSubject=subject.Length==0;string local=perSubject?"Media.Subjects."+slot:"Media."+slot;
            var added=preferences.RegisterSetting(new SettingSpec(local,Title(slot)+(perSubject?" · 指定对象":""),SettingValueKind.Text,JsonConvert.SerializeObject(perSubject?"{}":"")));
            if(!added.IsSuccess)throw new InvalidOperationException(added.Error.Message);
            if(perSubject)settings.BindTextValidator(owner,added.Value,json=>SubjectSelections(json).IsSuccess);
            fields[(slot,subject)]=added.Value;return added.Value;
        }
        private static Result<JObject> SubjectSelections(string? stored)
        {
            if(stored==null)return Result<JObject>.Success(new JObject());
            try
            {
                if(JToken.Parse(stored) is JValue value&&value.Type==JTokenType.String&&JToken.Parse((string)value!) is JObject rows&&
                    rows.Properties().All(p=>Name(p.Name)&&p.Value.Type==JTokenType.String&&Name((string?)p.Value)))
                    return Result<JObject>.Success(rows);
            }
            catch(JsonException){}
            return Fail<JObject>(CoreErrorCode.InvalidInput,"指定对象的音画偏好格式损坏，保留原值。");
        }
        internal static string Title(PresentationSlot slot)=>slot switch{
            PresentationSlot.RoleSkin=>"角色皮肤",PresentationSlot.CardArtwork=>"卡面",PresentationSlot.CardFrame=>"卡框",PresentationSlot.BattleMusic=>"战斗背景音乐",
            PresentationSlot.CardSound=>"出牌音效",PresentationSlot.Voice=>"角色语音",PresentationSlot.SkillScene=>"技能 CG",PresentationSlot.CardScene=>"出牌 CG",
            PresentationSlot.MealScene=>"美餐 CG",PresentationSlot.ModeCover=>"模式封面",PresentationSlot.ModeHighlight=>"模式选中封面",
            PresentationSlot.BattlefieldBackdrop=>"战斗场地",PresentationSlot.MapNodeArtwork=>"地图节点图",PresentationSlot.BlessingIcon=>"祝福图标",
            PresentationSlot.BuffIcon=>"状态图标",PresentationSlot.EnemyDictionaryIcon=>"敌人图鉴头像",PresentationSlot.CardMaterial=>"卡牌动态材质",PresentationSlot.GuiEntryIcon=>"工具栏图标",_=>"事件 CG"};
        private static bool IsAudio(PresentationSlot slot)=>slot==PresentationSlot.BattleMusic||slot==PresentationSlot.CardSound||slot==PresentationSlot.Voice;
        private static bool IsScene(PresentationSlot slot)=>slot>=PresentationSlot.SkillScene&&slot<=PresentationSlot.EventScene;
        private static bool Matches(PresentationSlot slot,ResourceKind kind)=>IsAudio(slot)?kind==ResourceKind.Audio:
            kind==ResourceKind.Image||slot==PresentationSlot.RoleSkin&&kind==ResourceKind.Skin||IsScene(slot)&&kind==ResourceKind.Video;
        private static bool Address(string? key)=>key!=null&&(GameMedia.TryResolveAddress(key,out _,out _)||NativeMediaPlayer.MusicKey(key,out _,out _)||ResourceId.TryParse(key,out _));
        private Result<Asset> Resolve(PresentationSlot slot,string id,string resource,double seconds,ScopeRef scope)
        {
            if(NativeMediaPlayer.MusicKey(resource,out var path,out int index))
                return slot==PresentationSlot.BattleMusic&&NativeMediaPlayer.MusicClip(path,index)!=null?
                    Result<Asset>.Success(new Asset{Id=id,Resource=resource,Path=resource,Kind=nameof(ResourceKind.Audio),Seconds=seconds,Version=typeof(ResourceLoader).Module.ModuleVersionId.ToString("N")}):
                    Fail<Asset>(CoreErrorCode.SourceUnavailable,"此原生曲目在当前游戏版本不可用。");
            if(GameMedia.TryResolveAddress(resource,out var kind,out var key))
            {
                if(!Matches(slot,kind)||!NativeMediaPlayer.Canonical(key)||!content.GetNativeResourceKind(owner,resource,scope).HasValue)
                    return Fail<Asset>(CoreErrorCode.SourceUnavailable,"游戏中没有可用于此信号的原生素材。");
                return Result<Asset>.Success(new Asset{Id=id,Resource=resource,Kind=kind.ToString(),Version=typeof(ResourceLoader).Module.ModuleVersionId.ToString("N"),
                    Path=resource,Seconds=seconds});
            }
            var item=content.GetPublishedResource(owner,resource,scope);
            if(item==null||!Matches(slot,item.Descriptor.Kind))return Fail<Asset>(CoreErrorCode.SourceUnavailable,"当前没有类型匹配的已发布原件。");
            var file=content.ResourceStore.PresentationFile(item);if(!file.IsSuccess)return Result<Asset>.Failure(file.Error);
            return Result<Asset>.Success(new Asset{Id=id,Resource=resource,Version=item.Identity.Version.ToString(),Digest=item.Identity.Sha256,Kind=item.Descriptor.Kind.ToString(),Seconds=seconds,Path=file.Value});
        }
        // Only the explicitly bound local voice changes. Unified requests still freeze the published take.
        private static IEnumerable<string> Takes(PresentationDefinition spec,PresentationOption option,bool personal)
        {
            if(personal&&spec.PersonalVoiceSetting!=null&&option.Resource!=spec.Resource)yield return option.Resource;
            yield return spec.Resource;
            foreach(var alternate in spec.AlternativeResources)yield return alternate;
        }
        private IReadOnlyList<PresentationOption> PersonalVoices(ScopeRef scope,IReadOnlyList<PresentationOption> original,Declaration[] declared)
        {
            PresentationOption[]? changed=null;
            foreach(var source in declared)
            {
                if(source.Spec.PersonalVoiceSetting is not {} local)continue;
                var key=source.Id.Substring(0,source.Id.IndexOf('/')+1)+local;
                var field=preferences.GetEffectiveSetting(key,scope);
                if(!field.IsSuccess||field.Value.Kind!=SettingValueKind.Resource||field.Value.Writer!=SettingWriter.Personal||
                    field.Value.EffectiveResourceKind!=ResourceKind.Audio||field.Value.EffectiveJson is not {} json||
                    (string?)JToken.Parse(json) is not {} address||address==source.Spec.Resource)continue;
                var found=Resolve(PresentationSlot.Voice,source.Id,address,source.Spec.Seconds,scope);
                if(!found.IsSuccess)continue;
                for(int index=0;index<original.Count;index++)
                {
                    if(original[index].Id!=source.Id)continue;
                    var asset=found.Value;
                    (changed??=original.ToArray())[index]=new PresentationOption(source.Id,source.Spec.Title,address,
                        asset.Version,asset.Digest.Length==0?null:asset.Digest,true,"");
                    break;
                }
            }
            return changed??original;
        }
        private IEnumerable<Declaration> Entries(PresentationSlot slot,string subject)=>definitions.Values.Where(d=>d.Spec.Slot==slot&&(d.Spec.Subject=="*"||d.Spec.Subject==subject));
        private IEnumerable<string> DefaultIds(PresentationSlot slot,string subject,IEnumerable<string> available)
        {
            var ids=new HashSet<string>(available,StringComparer.Ordinal);
            var eligible=Entries(slot,subject).Where(d=>SuggestedFor(d,subject)&&ids.Contains(d.Id)).OrderByDescending(d=>d.Spec.Subject==subject)
                .ThenByDescending(d=>d.Spec.Priority).ToArray();
            foreach(var group in eligible.GroupBy(d=>(d.Spec.Subject==subject,d.Spec.Priority)))
            {
                var candidates=group.ToArray();
                if(candidates.Length==1){yield return candidates[0].Id;continue;}
                if(lastDefault.TryGetValue((slot,subject),out var old)&&eligible.Any(d=>d.Id==old))yield return old;
                yield break;
            }
        }
        private Result<PresentationChoices> Choices(ScopeRef scope,PresentationSlot slot,string subject,string? native,bool runtimeOnly=false,bool personal=true)
        {
            if(!Enum.IsDefined(typeof(PresentationSlot),slot)||!Name(subject)||native!=null&&!Address(native))return Fail<PresentationChoices>(CoreErrorCode.InvalidInput,"无效的信号、对象或宿主素材。");
            string globalField=fields[(slot,"*")],field=fields[(slot,subject=="*"?"*":"")];
            var pref=preferences.GetEffectiveSetting(field,scope);
            if(!pref.IsSuccess)return Result<PresentationChoices>.Failure(pref.Error);
            string? selected=null;bool inherited=false;long? defaultRevision=null;
            if(field==globalField)selected=pref.Value.PlayerJson==null?null:(string?)JToken.Parse(pref.Value.PlayerJson);
            else
            {
                var rows=SubjectSelections(pref.Value.PlayerJson);if(!rows.IsSuccess)return Result<PresentationChoices>.Failure(rows.Error);
                selected=(string?)rows.Value[subject];
                if(selected==null)
                {
                    var global=preferences.GetEffectiveSetting(globalField,scope);
                    if(!global.IsSuccess)return Result<PresentationChoices>.Failure(global.Error);
                    defaultRevision=global.Value.Revision.Value;
                    if(global.Value.PlayerJson!=null){selected=(string?)JToken.Parse(global.Value.PlayerJson);inherited=!string.IsNullOrEmpty(selected);}
                }
            }
            var declared=Entries(slot,subject).OrderByDescending(d=>d.Spec.Subject==subject).ThenByDescending(d=>d.Spec.Priority).ThenBy(d=>d.Id,StringComparer.Ordinal).ToArray();
            if(optionsRevision!=content.ResourceRevision.Value){optionsCache.Clear();optionsRevision=content.ResourceRevision.Value;}
            if(!optionsCache.TryGetValue((scope,slot,subject),out var options))
            {
                var prepared=new List<PresentationOption>();
                if(slot is PresentationSlot.CardFrame or PresentationSlot.CardMaterial)prepared.Add(new PresentationOption(OriginalCardStyle,"原生外观",OriginalCardStyle,null,null,true,""));
                // A live view needs its selected source and applicable defaults only.
                // Keep the complete, independently selectable catalogue for the settings page.
                foreach(var d in declared)
                {
                    if(runtimeOnly&&d.Id!=selected&&!SuggestedFor(d,subject))continue;
                    var found=Resolve(slot,d.Id,d.Spec.Resource,d.Spec.Seconds,scope);
                    if(found.IsSuccess&&d.Spec.CardMaterial!=null)
                    {
                        var bundle=CardMaterialFile(scope,found.Value,d.Spec.CardMaterial);
                        if(!bundle.IsSuccess)found=Result<Asset>.Failure(bundle.Error);
                    }
                    if(found.IsSuccess&&d.Spec.CardFrame!=null)
                    {
                        var layers=FrameBackground(scope,found.Value);
                        if(!layers.IsSuccess)found=Result<Asset>.Failure(layers.Error);
                    }
                    if(found.IsSuccess&&d.Spec.FollowingFrames.Count>0)
                    {
                        var sequence=IconFrames(scope,slot,found.Value);
                        if(!sequence.IsSuccess)found=Result<Asset>.Failure(sequence.Error);
                    }
                    foreach(var alternate in d.Spec.AlternativeResources)
                    {
                        if(found.IsSuccess)break;
                        found=Resolve(slot,d.Id,alternate,d.Spec.Seconds,scope);
                    }
                    prepared.Add(new PresentationOption(d.Id,d.Spec.Title,found.IsSuccess?found.Value.Resource:d.Spec.Resource,found.IsSuccess?found.Value.Version:null,
                        found.IsSuccess&&found.Value.Digest.Length>0?found.Value.Digest:null,found.IsSuccess,found.IsSuccess?"":found.Error.Message));
                }
                if(!runtimeOnly||selected?.StartsWith("resource:",StringComparison.Ordinal)==true)
                foreach(var published in content.ResourceStore.MediaRoots().Where(r=>slot!=PresentationSlot.CardMaterial&&Matches(slot,r.Descriptor.Kind)&&
                    (!runtimeOnly||"resource:"+r.Identity.Id==selected)).OrderBy(r=>r.Identity.Id.ToString(),StringComparer.Ordinal))
                {
                    string resource=published.Identity.Id.ToString(),id="resource:"+resource;
                    var actual=Resolve(slot,id,resource,3,scope);
                    prepared.Add(new PresentationOption(id,resource,resource,published.Identity.Version.ToString(),published.Identity.Sha256,actual.IsSuccess,
                        actual.IsSuccess?"":actual.Error.Message));
                }
                options=prepared.AsReadOnly();if(!runtimeOnly&&options.All(o=>o.Available))optionsCache[(scope,slot,subject)]=options;
            }
            // Cache the published choices only. A profile, setting or room change can replace this one take.
            if(personal&&slot==PresentationSlot.Voice)options=PersonalVoices(scope,options,declared);
            var visible=new HashSet<string>(options.Where(o=>o.Available).Select(o=>o.Id),StringComparer.Ordinal);
            string? effective=null;string reason="";var source=PresentationSource.Unavailable;
            if(!string.IsNullOrEmpty(selected))
            {
                if(visible.Contains(selected!)){effective=selected;source=selected==OriginalCardStyle?PresentationSource.Native:PresentationSource.Player;}
                else reason="原个人选择的来源不可用。";
            }
            if(effective==null)
            {
                var eligible=declared.Where(d=>SuggestedFor(d,subject)&&visible.Contains(d.Id)).ToArray();
                var best=eligible.FirstOrDefault();
                if(best!=null)
                {
                    var top=eligible.Where(d=>(d.Spec.Subject==subject)==(best.Spec.Subject==subject)&&d.Spec.Priority==best.Spec.Priority).ToArray();
                    if(top.Length==1)effective=top[0].Id;
                    else if(lastDefault.TryGetValue((slot,subject),out var previous)&&eligible.Any(d=>d.Id==previous))effective=previous;
                    if(top.Length>1)reason+= " 默认来源优先级相同。";
                    if(effective!=null){source=PresentationSource.Provider;lastDefault[(slot,subject)]=effective;}
                }
            }
            if(effective==null&&native!=null)
            {
                var actual=Resolve(slot,"native",native,3,scope);if(actual.IsSuccess){effective="native";source=PresentationSource.Native;}
                else reason+=" "+actual.Error.Message;
            }
            if(!PersonalSlotEnabled(scope,slot)){effective=null;source=PresentationSource.Native;reason="玩家已关闭本类个人表现。";}
            lastActual.TryGetValue((scope,slot,subject,owner.LocalPlayer.Id),out var actualValue);
            return Result<PresentationChoices>.Success(new PresentationChoices(scope,slot,owner.LocalPlayer.Id,subject,selected,effective,source,field,pref.Value.Revision,options,reason.Trim(),actualValue,inherited,defaultRevision));
        }
    }
}
