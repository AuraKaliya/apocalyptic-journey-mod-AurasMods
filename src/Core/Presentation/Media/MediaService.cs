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
            [JsonIgnore] internal bool OrderedFallbacks;
            [JsonIgnore] internal bool SkillFilm;
            [JsonIgnore] internal bool PaperOnly;
            [JsonIgnore] internal Workshop.PersonalPictureStore.Entry? Picture;
            private (string,string,string,string) inputs;
            private string? identity;
            internal string Identity
            {
                get
                {
                    var current=(Resource,Version,Digest,Kind);
                    if(identity!=null&&inputs==current)return identity;
                    inputs=current;
                    return identity=Key(Resource,Version,Digest,Kind);
                }
            }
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
            internal bool Released,LocalFinished,Chosen,Running,Replica,Persistent,AutomaticCardScene;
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
        private long pictureRevision=-1;
        private void RefreshPictures()
        {
            optionsCache.Clear();ForgetSelections();ResyncRoleSkin();signals?.RefreshBindings(MediaRefresh.Cards|MediaRefresh.Roles);
        }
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
        internal MediaResourcePool Resources=>content.MediaResources;
        internal MediaService(ScopeCatalog scopes,ContentCatalog content,SettingsService settings,NetworkActionService network,CombatCardService cards,CombatEffectsService effects,
            CareerRuleService careers,AdventureEventService events,OperationCoordinator operations,Action<string> log)
        {
            this.scopes=scopes;this.content=content;this.settings=settings;this.network=network;this.cards=cards;this.effects=effects;this.careers=careers;this.events=events;this.operations=operations;this.log=log;
            owner=new SessionAccess(scopes,"Core","PresentationSignals",log);preferences=settings.Bind(owner);
            foreach(PresentationSlot slot in Enum.GetValues(typeof(PresentationSlot)))
                if(slot!=PresentationSlot.RouteStory){EnsureField(slot,"*");EnsureField(slot,"");}
            RegisterScenerySettings();RegisterIconSettings();RegisterAudioSwitches();RegisterMaterialSettings();
            settings.Changed+=ForgetSelections;
            settings.Changed+=ResyncRoleSkin;
            projection=network.RegisterMemberProjection("Presentation.Signals",Project,Accept);
            network.PresentationReceived+=Receive;network.MembershipChanged+=Membership;network.Ticked+=Tick;scopes.Released+=CloseScope;
        }
        internal IPresentationApi Bind(SessionAccess access)=>new Api(this,access);
        internal void OriginalMeal(ScopeRef scope,OwnerRef actor,string operation,string food)=>signals?.OriginalMeal(scope,actor,operation,food);
        internal void AttachNative(GUI.ModeCards modeCards)
        {
            if(player!=null||closed)return;
            var offerings=new[]{
                new PresentationDefinition("FrameCopper","原生铜卡框",PresentationSlot.CardFrame,"*",GameMedia.Sprite("Icon/CardTemplate/NewTemplate/铜卡")),
                new PresentationDefinition("FrameGold","原生金卡框",PresentationSlot.CardFrame,"*",GameMedia.Sprite("Icon/CardTemplate/NewTemplate/金卡")),
                new PresentationDefinition("FramePrismatic","原生彩卡框",PresentationSlot.CardFrame,"*",GameMedia.Sprite("Icon/CardTemplate/NewTemplate/彩卡")),
                new PresentationDefinition("CardSlide","金属卡牌滑动",PresentationSlot.CardSound,"*",GameMedia.Audio("Sounds/NewSounds/新音效/金属卡牌滑动")),
                new PresentationDefinition("CardShove","原生推牌声",PresentationSlot.CardSound,"*",GameMedia.Audio("Sounds/Cards/cardShove")),
                new PresentationDefinition("BossScore","首领战曲 · 第一首",PresentationSlot.BattleMusic,"*",PresentationAssets.NativeMusic("BOSSBGM",0)),
                new PresentationDefinition("MapScore","地图音乐 · 第一首",PresentationSlot.BattleMusic,"*",PresentationAssets.NativeMusic("MapBGM",0)),
                new PresentationDefinition("HouseScore","小屋音乐 · 第一首",PresentationSlot.BattleMusic,"*",PresentationAssets.NativeMusic("HouseBGM",0))};
            foreach (var candidate in offerings)
            {
                var saved=Save(owner,candidate,null);
                if(!saved.IsSuccess) throw new InvalidOperationException(saved.Error.Message);
            }
            if(content.Pictures!=null)content.Pictures.Changed+=RefreshPictures;
            player=NativeMediaPlayer.Create(Resources,log);signals=new NativeMediaSignals(this,player,cards,effects,careers,events,preferences,owner,scopes,log,modeCards);
        }
        internal void Close()
        {
            if(closed)return;closed=true;
            if(content.Pictures!=null)content.Pictures.Changed-=RefreshPictures;
            settings.Changed-=ForgetSelections;
            settings.Changed-=ResyncRoleSkin;
            CloseScenes();
            signals?.Dispose();signals=null;
            foreach(var job in jobs.Values.ToArray())Stop(job,"运行时结束。");
            foreach(var watch in watchers.ToArray())watch.Dispose();
            foreach(var watch in recentWatchers.ToArray())watch.Dispose();
            player?.Dispose();player=null;projection.Dispose();network.PresentationReceived-=Receive;network.MembershipChanged-=Membership;network.Ticked-=Tick;scopes.Released-=CloseScope;
            routes.Clear();openRoutes.Clear();ClearRemoteSyncState();owner.Close();jobs.Clear();definitions.Clear();declaredSubjects=null;fields.Clear();
        }
        private void CloseScope(ScopeRef scope)
        {
            CloseRoutes(scope);
            CloseRemoteSyncScope(scope);
            foreach(var key in selectedSubjects.Keys.Where(k=>k.Item1.Equals(scope)).ToArray())selectedSubjects.Remove(key);
            foreach(var job in jobs.Values.Where(j=>j.Scope.Equals(scope)).ToArray()){Stop(job,"原演出作用域已结束。");jobs.Remove(job.Id);}
            foreach(var watch in watchers.Where(w=>w.InScope(scope)).ToArray())watch.Dispose();
            foreach(var watch in recentWatchers.Where(w=>w.Scope.Equals(scope)).ToArray())watch.Dispose();
            foreach(var key in lastActual.Keys.Where(k=>k.Item1.Equals(scope)).ToArray())lastActual.Remove(key);
            foreach(var key in optionsCache.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())optionsCache.Remove(key);
            foreach(var key in continuations.Where(p=>p.Value.Playback.Scope.Equals(scope)).Select(p=>p.Key).ToArray())continuations.Remove(key);
        }
        internal void Actual(ScopeRef scope,PresentationSlot slot,string subject,string value)
        {if(owner.HasLocalPlayer)lastActual[(scope,slot,subject,owner.LocalPlayer.Id)]=value;}
        internal void ProfileChanged(){ForgetSelections();ClearRemoteSyncState();GuiIconsChanged();lastActual.Clear();lastDefault.Clear();optionsCache.Clear();}
        internal Asset[] PersonalAssets(ScopeRef scope,PresentationSlot slot,string subject,CardTryOn? trial=null,bool roleParts=false)
        {
            if(!owner.HasLocalPlayer||closed||!scopes.IsLive(scope)||!PersonalSlotEnabled(scope,slot))return Array.Empty<Asset>();
            var choice=Choices(scope,slot,subject,null,runtimeOnly:true,trial:trial);if(!choice.IsSuccess)return Array.Empty<Asset>();
            if(choice.Value.Selection==OriginalCardStyle)return PaperOnly();
            // Missing career art does not revoke separately published status images and animation tracks.
            if(roleParts&&slot==PresentationSlot.RoleSkin&&choice.Value.Selection is {} outfit&&
                choice.Value.Options.Any(o=>o.Id==outfit)&&definitions.TryGetValue(outfit,out var local)&&
                CostumeIdentity(local,subject) is {} costume)return new[]{costume};
            subject=AssetSubject(slot,subject);
            var options=choice.Value.Options.Where(o=>o.Available).ToDictionary(o=>o.Id,StringComparer.Ordinal);
            var ids=new List<string>();if(choice.Value.Selection!=null&&choice.Value.Selection!=VisualScope.Recommended&&options.ContainsKey(choice.Value.Selection))ids.Add(choice.Value.Selection);
            ids.AddRange(DefaultIds(slot,subject,options.Keys));
            var list=new List<Asset>();
            foreach(string id in ids.Distinct(StringComparer.Ordinal))
            {
                if(definitions.TryGetValue(id,out var declaration))
                {
                    foreach(var resource in new[]{FirstResource(declaration.Spec,scope)}.Concat(declaration.Spec.AlternativeResources))
                    {
                        var option=Resolve(slot,id,resource,declaration.Spec.Seconds,scope,subject);
                        if(option.IsSuccess)list.Add(option.Value);
                    }
                }
                else
                {
                    var item=Resolve(slot,id,options[id].Resource,3,scope,subject);
                    if(item.IsSuccess)list.Add(item.Value);
                }
            }
            return list.Count>0?list.ToArray():PaperOnly();

            Asset[] PaperOnly()
            {
                if(slot!=PresentationSlot.CardFrame||VisualScope.IsPaper(subject))return Array.Empty<Asset>();
                var paper=CardPaper(scope,subject,null,trial);
                if(!paper.IsSuccess||paper.Value==null)return Array.Empty<Asset>();
                paper.Value.PaperOnly=true;
                return new[]{paper.Value};
            }
        }
        internal long GuiIconRevision {get;private set;}
        internal void GuiIconsChanged()=>GuiIconRevision++;
        internal string? GuiEntryArtwork(ScopeRef scope,string entry)
        {
            const PresentationSlot slot=PresentationSlot.GuiEntryIcon;
            if(!HasPresentation(slot,entry,scope))return null;
            return Preferred(scope,slot,entry)?.Path;
        }
        internal Asset? Preferred(ScopeRef scope,PresentationSlot slot,string subject)
            =>PersonalAssets(scope,slot,subject).FirstOrDefault();
        private HashSet<(PresentationSlot Slot,string Subject)>? declaredSubjects;
        private bool DeclaredSubject(PresentationSlot slot,string subject)
        {
            declaredSubjects??=new HashSet<(PresentationSlot,string)>(definitions.Values.Select(d=>(d.Spec.Slot,d.Spec.Subject)));
            return declaredSubjects.Contains((slot,subject));
        }
        // A personal published resource may be selected even without a MOD default.
        // Read the two settings only once for each active scope and slot.
        private readonly Dictionary<(ScopeRef,PresentationSlot),HashSet<string>> selectedSubjects=new();
        internal void ForgetSelections()=>selectedSubjects.Clear();
        internal bool HasPresentation(PresentationSlot slot,string subject,ScopeRef? context=null,bool exact=false)
        {
            if(slot==PresentationSlot.RouteStory)return false;
            if(DeclaredSubject(slot,subject)||!exact&&DeclaredSubject(slot,"*"))return true;
            if(!owner.HasLocalPlayer||closed||!fields.ContainsKey((slot,"")))return false;
            var scope=context??NativeScope();
            if(!selectedSubjects.TryGetValue((scope,slot),out var names))
            {
                var local=preferences.GetEffectiveSetting(fields[(slot,"")],scope);
                var global=preferences.GetEffectiveSetting(fields[(slot,"*")],scope);
                if(!local.IsSuccess||!global.IsSuccess)return true;
                var rows=SubjectSelections(local.Value.PlayerJson);
                if(!rows.IsSuccess)return true;
                names=new HashSet<string>(rows.Value.Properties().Select(p=>p.Name),StringComparer.Ordinal);
                if(!string.IsNullOrEmpty(global.Value.PlayerJson)&&global.Value.PlayerJson!="null")names.Add("*");
                selectedSubjects[(scope,slot)]=names;
            }
            return names.Contains(subject)||!exact&&(names.Contains("*")||IsCardLayer(slot)&&content.CardRuleKeys(subject).Any(names.Contains)||slot==PresentationSlot.CardFrame&&names.Any(VisualScope.IsPaper));
        }
        internal string? NativeSignal(ScopeRef scope,PresentationSlot slot,string subject,string operation,string step,string? career=null)
        {
            if(slot==PresentationSlot.RouteStory||!owner.HasLocalPlayer)return null;
            var selected=PersonalAssets(scope,slot,subject);
            if(selected.Length==0)return null;
            var input=new PresentationRequest(scope,slot,subject,operation,step);
            var result=Begin(owner,input,true,slot==PresentationSlot.BattleMusic);
            if(result.IsSuccess)TryBroadcastTrigger(scope,slot,subject,operation,step,selected,career??PresentationSubjects.CareerFor(slot,subject)??"");
            return result.IsSuccess?result.Value.Id:null;
        }
        internal void EndSignal(string id){if(jobs.TryGetValue(id,out var previous))Stop(previous,"原生播放身份已切换。");}
        private string EnsureField(PresentationSlot slot,string subject)
        {
            if(fields.TryGetValue((slot,subject),out var key))return key;
            bool perSubject=subject.Length==0;string local=perSubject?"Media.Subjects."+slot:"Media."+slot;
            var added=preferences.RegisterSetting(new SettingSpec(local,Title(slot)+(perSubject?" · 指定对象":""),SettingValueKind.Text,JsonConvert.SerializeObject(perSubject?"{}":"")));
            if(!added.IsSuccess)throw new InvalidOperationException(added.Error.Message);
            settings.BindTextValidator(owner,added.Value,(scope,previous,json)=>SelectionRevision(scope,slot,perSubject,previous,json));
            fields[(slot,subject)]=added.Value;return added.Value;
        }
        private const string RawPrefix="resource:";
        private static string AssetSubject(PresentationSlot slot,string subject)=>
            slot==PresentationSlot.CardArtwork&&subject!=null&&VisualScope.IsBackArt(subject)?subject.Substring(6):subject!;
        private static bool Subject(string? value)=>Name(value)&&(value=="*"||!value!.Contains("*"));
        // Inspect the whole option without reading preferences. Its revision is independent of which cut is active.
        private string? SkillFilmRevision(ScopeRef scope,string subject,Declaration film,out PublishedResourceRef? still)
        {
            still=null;
            var spec=film.Spec;
            if(spec.ReducedMotionResource is not {} soft||spec.Subject!="*"&&spec.Subject!=subject)return null;
            var stamps=new List<string>{subject,film.Id,film.Signature};
            bool playable=false;
            string poster=spec.AlternativeResources[0];
            foreach(string resource in new[]{spec.Resource,soft,poster})
            {
                var asset=Resolve(spec.Slot,film.Id,resource,spec.Seconds,scope,subject);
                stamps.Add(Key(resource,asset.IsSuccess?asset.Value.Identity:""));
                if(!asset.IsSuccess)continue;
                playable=true;
                if(resource==poster)still=content.GetPublishedResource(owner,poster,scope)?.Identity;
            }
            return playable?Key(stamps.ToArray()):null;
        }
        private string? SelectionRevision(ScopeRef scope,PresentationSlot slot,bool perSubject,string? previous,string json)
        {
            var stamps=new List<string>();
            bool Freeze(string subject,string? choice)
            {
                if(string.IsNullOrEmpty(choice))return true;
                if(slot==PresentationSlot.SkillScene&&definitions.TryGetValue(choice!,out var film)&&film.Spec.ReducedMotionResource!=null)
                {
                    var revision=SkillFilmRevision(scope,subject,film,out _);
                    if(revision==null)return false;
                    stamps.Add(revision);
                    return true;
                }
                var picked=OptionsFor(scope,slot,subject,choice,true,true,out _).FirstOrDefault(o=>o.Id==choice&&o.Available);
                if(picked==null)return false;
                if(picked.PortraitRevision is {} portrait)stamps.Add(Key(picked.Id,portrait.ToString()));
                stamps.Add(Key(subject,picked.Id,picked.Resource,picked.Version??"",picked.Sha256??"",
                    definitions.TryGetValue(picked.Id,out var source)?source.Signature:""));
                return true;
            }
            if(!perSubject)return Freeze("*",(string?)JToken.Parse(json))?Key(stamps.ToArray()):null;
            var before=SubjectSelections(previous);
            var map=SubjectSelections(json);
            if(!map.IsSuccess)return null;
            foreach(var row in map.Value.Properties().OrderBy(p=>p.Name,StringComparer.Ordinal))
            {
                if(before.IsSuccess&&JToken.DeepEquals(row.Value,before.Value[row.Name]))continue;
                if(!Freeze(row.Name,(string?)row.Value))return null;
            }
            return Key(stamps.ToArray());
        }
        private static Result<JObject> SubjectSelections(string? stored)
        {
            if(stored==null)return Result<JObject>.Success(new JObject());
            try
            {
                if(JToken.Parse(stored) is JValue value&&value.Type==JTokenType.String&&JToken.Parse((string)value!) is JObject rows&&
                    rows.Properties().All(p=>Subject(p.Name)&&p.Name!="*"&&p.Value.Type==JTokenType.String&&Name((string?)p.Value)))
                    return Result<JObject>.Success(rows);
            }
            catch(JsonException){}
            return Fail<JObject>(CoreErrorCode.InvalidInput,"指定对象的音画偏好格式损坏，保留原值。");
        }
        internal static string Title(PresentationSlot slot)=>slot switch{
            PresentationSlot.RoleSkin=>"角色皮肤",PresentationSlot.CardArtwork=>"卡面",PresentationSlot.CardFrame=>"卡框",PresentationSlot.BattleMusic=>"战斗背景音乐",
            PresentationSlot.CardSound=>"出牌音效",PresentationSlot.Voice=>"角色语音",PresentationSlot.SkillScene=>"技能 CG",PresentationSlot.CardScene=>"出牌 CG",
            PresentationSlot.MealScene=>"美餐 CG",PresentationSlot.LowHealthScene=>"低血量 CG",PresentationSlot.ModeCover=>"模式封面",PresentationSlot.ModeHighlight=>"模式选中封面",
            PresentationSlot.BattlefieldBackdrop=>"战斗场地",PresentationSlot.MapNodeArtwork=>"地图节点图",PresentationSlot.BlessingIcon=>"祝福图标",
            PresentationSlot.BuffIcon=>"状态图标",PresentationSlot.EnemyDictionaryIcon=>"敌人图鉴头像",PresentationSlot.CardMaterial=>"卡牌动态材质",PresentationSlot.GuiEntryIcon=>"工具栏图标",PresentationSlot.RouteStory=>"模式剧情",_=>"演出"};
        private static bool Matches(PresentationSlot slot,ResourceKind kind)=>ResourceTarget.Accepts(ResourceTarget.UseFor(slot),kind);
        private static bool NativeAddress(string? key)=>key!=null&&(GameMedia.TryResolveAddress(key,out _,out _)||NativeMediaSource.MusicKey(key,out _,out _));
        private static bool Address(string? key)=>key!=null&&(NativeAddress(key)||ResourceId.TryParse(key,out _));
        private Result<Asset> Resolve(PresentationSlot slot,string id,string resource,double seconds,ScopeRef scope,string? subject=null)
        {
            if(id=="native"&&!NativeAddress(resource))return Fail<Asset>(CoreErrorCode.InvalidInput,"该来源不属于游戏原生素材。");
            if(id.StartsWith(Workshop.PersonalPictureStore.Prefix,StringComparison.Ordinal))
            {
                if(owner.HasLocalPlayer&&resource==id&&subject!=null&&content.Pictures is {} store)
                {
                    var playerId=owner.LocalPlayer.Id;
                    var entry=store.List(playerId).FirstOrDefault(x=>x.Id==id&&x.Fits(slot,subject));
                    if(entry!=null&&store.Available(playerId,entry))
                        return Result<Asset>.Success(new Asset{Resource=id,Id=id,Version=entry.Revision,Kind=slot==PresentationSlot.RoleSkin?"Skin":"Image",
                            Path=store.FileFor(playerId,entry.Digest),Digest=entry.Digest,Picture=entry,Seconds=seconds});
                }
                return Fail<Asset>(CoreErrorCode.SourceUnavailable,"个人图片缺失或用途不符。");
            }
            bool raw=id.StartsWith(RawPrefix,StringComparison.Ordinal);
            if(raw&&(slot==PresentationSlot.CardMaterial||!Subject(subject)||id!=RawPrefix+resource||!ResourceId.TryParse(resource,out _)))
                return Fail<Asset>(CoreErrorCode.SourceUnavailable,"素材不适用于此对象。");
            if(NativeMediaSource.MusicKey(resource,out var path,out int index))
                return slot==PresentationSlot.BattleMusic&&NativeMediaSource.MusicClip(path,index)!=null?
                    Result<Asset>.Success(new Asset{Id=id,Resource=resource,Path=resource,Kind=nameof(ResourceKind.Audio),Seconds=seconds,Version=typeof(ResourceLoader).Module.ModuleVersionId.ToString("N")}):
                    Fail<Asset>(CoreErrorCode.SourceUnavailable,"此原生曲目在当前游戏版本不可用。");
            if(GameMedia.TryResolveAddress(resource,out var kind,out _))
            {
                if(!Matches(slot,kind)||!content.GetNativeResourceKind(owner,resource,scope).HasValue)
                    return Fail<Asset>(CoreErrorCode.SourceUnavailable,"游戏中没有可用于此信号的原生素材。");
                return Result<Asset>.Success(new Asset{Id=id,Resource=resource,Kind=kind.ToString(),Version=typeof(ResourceLoader).Module.ModuleVersionId.ToString("N"),
                    Path=resource,Seconds=seconds});
            }
            var item=content.GetPublishedResource(owner,resource,scope);
            if(slot==PresentationSlot.RoleSkin&&definitions.TryGetValue(id,out var skin)&&skin.Spec.LocalCostume)
            {
                // The preview is part of the named portrait, never a general-purpose replacement sprite.
                var rule=PortraitFor(skin.Spec.Subject,id);
                if(rule==null||item==null||!rule.Spec.Poster.Equals(item.Identity)||
                    !item.Descriptor.HasUsage(ResourceUse.RoleSkin,skin.Spec.Subject))
                    return Fail<Asset>(CoreErrorCode.SourceUnavailable,"此皮肤的备战立绘暂不可用。");
            }
            // Internal parts are private to the declaring provider. A foreign wrapper cannot turn them into a player option.
            bool own=!raw&&item!=null&&ResourceId.TryParse(id,out var declared)&&declared.Provider.Equals(item.Identity.Id.Provider);
            if(item==null||!Matches(slot,item.Descriptor.Kind)||!own&&
                (!Subject(subject)||!item.Descriptor.Supports(ResourceTarget.ForSlot(slot,subject!))))return Fail<Asset>(CoreErrorCode.SourceUnavailable,"当前没有类型匹配的已发布原件。");
            var file=content.ResourceStore.PresentationFile(item);if(!file.IsSuccess)return Result<Asset>.Failure(file.Error);
            bool skillFilm=definitions.TryGetValue(id,out var definition)&&slot==PresentationSlot.SkillScene&&definition.Spec.ReducedMotionResource!=null;
            if(skillFilm&&item.Descriptor.Kind!=(definition!.Spec.AlternativeResources.Contains(resource)?ResourceKind.Image:ResourceKind.Video))
                return Fail<Asset>(CoreErrorCode.SourceUnavailable,"技能演出与声明的素材类型不匹配。");
            return Result<Asset>.Success(new Asset{Id=id,Resource=resource,Version=item.Identity.Version.ToString(),Digest=item.Identity.Sha256,Kind=item.Descriptor.Kind.ToString(),Seconds=seconds,Path=file.Value,SkillFilm=skillFilm});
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
        // This also runs during reconciliation. Do not re-enter the personal settings file to verify a release.
        private IReadOnlyList<PresentationOption> OptionsFor(ScopeRef scope,PresentationSlot slot,string subject,string? selected,
            bool runtimeOnly,bool checking,out Declaration[] applicable)
        {
            subject=AssetSubject(slot,subject);
            var declared=Entries(slot,subject).OrderByDescending(d=>d.Spec.Subject==subject).ThenByDescending(d=>d.Spec.Priority).ThenBy(d=>d.Id,StringComparer.Ordinal).ToArray();
            if(content.Pictures is {} library&&pictureRevision!=library.Revision){optionsCache.Clear();pictureRevision=library.Revision;}
            if(optionsRevision!=content.ResourceRevision.Value){optionsCache.Clear();optionsRevision=content.ResourceRevision.Value;}
            if(checking||slot==PresentationSlot.SkillScene||!optionsCache.TryGetValue((scope,slot,subject),out var options))
            {
                var prepared=new List<PresentationOption>();
                if(IsCardLayer(slot)||slot==PresentationSlot.RoleSkin&&subject!="*")
                {
                    prepared.Add(new PresentationOption(OriginalCardStyle,slot==PresentationSlot.RoleSkin?"原版":"原生外观",OriginalCardStyle,null,null,true,""));
                    if(IsCardLayer(slot))prepared.Add(new PresentationOption(VisualScope.Recommended,"来源推荐",VisualScope.Recommended,null,null,true,""));
                }
                // A live view needs its selected source and applicable defaults only.
                // Keep the complete, independently selectable catalogue for the settings page.
                foreach(var d in declared)
                {
                    if(runtimeOnly&&d.Id!=selected&&(checking||!SuggestedFor(d,subject)))continue;
                    var found=Resolve(slot,d.Id,checking?d.Spec.Resource:FirstResource(d.Spec,scope),d.Spec.Seconds,scope,subject);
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
                    if(found.IsSuccess&&d.Spec.Atmosphere?.Layers is {} scenery&&SceneryAtlas(scope,found.Value,scenery)==null)
                        found=Fail<Asset>(CoreErrorCode.SourceUnavailable,"缺少该场地指定版本的景层图集。");
                    if(found.IsSuccess&&d.Spec.FollowingFrames.Count>0)
                    {
                        var sequence=IconFrames(scope,slot,found.Value);
                        if(!sequence.IsSuccess)found=Result<Asset>.Failure(sequence.Error);
                    }
                    foreach(var alternate in d.Spec.AlternativeResources)
                    {
                        if(found.IsSuccess)break;
                        found=Resolve(slot,d.Id,alternate,d.Spec.Seconds,scope,subject);
                    }
                    PublishedResourceRef? still=null;
                    string? filmRevision=!runtimeOnly&&found.IsSuccess&&d.Spec.ReducedMotionResource!=null?
                        SkillFilmRevision(scope,subject,d,out still):null;
                    bool live=false;
                    var portrait=found.IsSuccess&&slot==PresentationSlot.RoleSkin?PortraitFor(subject,d.Id,out live):null;
                    var tracks=d.Spec.RoleAnimations;
                    var artwork=d.Spec.LocalArtwork;
                    // Only the full catalogue needs counts for all tracks. A map actor resolves Idle alone.
                    if(!runtimeOnly&&artwork!=null)
                    {
                        var identity=CostumeIdentity(d,subject);
                        var visible=identity==null?null:LocalRoleFrames(scope,identity,d,null);
                        tracks=visible?.IsSuccess==true?visible.Value.Tracks:Array.Empty<RoleAnimationTrack>();
                        if(identity==null||(!found.IsSuccess&&tracks.Count==0&&
                            LocalImage(scope,identity,subject,ResourceUse.CharacterPortrait,artwork.Status)==null&&
                            LocalImage(scope,identity,subject,ResourceUse.Avatar,artwork.Avatar)==null&&
                            LocalImage(scope,identity,subject,ResourceUse.ChoiceIcon,artwork.ChoiceIcon)==null))artwork=null;
                    }
                    prepared.Add(new PresentationOption(d.Id,d.Spec.Title,found.IsSuccess?found.Value.Resource:d.Spec.Resource,found.IsSuccess?found.Value.Version:null,
                        found.IsSuccess&&found.Value.Digest.Length>0?found.Value.Digest:null,found.IsSuccess,found.IsSuccess?"":found.Error.Message,
                        d.Spec.SyncPolicy,d.Spec.CardFrame?.Background!=null,tracks,still,filmRevision,d.Spec.CareerPortraitOnly,live,portrait?.Revision,
                        artwork,artwork!=null||slot==PresentationSlot.BattlefieldBackdrop?d.Signature:null));
                }
                if(slot!=PresentationSlot.CardMaterial&&(!runtimeOnly||selected?.StartsWith(RawPrefix,StringComparison.Ordinal)==true))
                {
                    var target=ResourceTarget.ForSlot(slot,subject);
                    if(runtimeOnly)
                    {
                        var item=content.GetPublishedResource(owner,selected!.Substring(RawPrefix.Length),scope);
                        if(item?.Descriptor.Supports(target)==true)AddRaw(item);
                    }
                    else foreach(var item in content.ResourceStore.Candidates(target).OrderBy(r=>r.Identity.Id.ToString(),StringComparer.Ordinal))
                        AddRaw(item);
                    void AddRaw(PublishedResource published)
                    {
                        string resource=published.Identity.Id.ToString(),id=RawPrefix+resource;
                        if(declared.Any(d=>d.Spec.Resource==resource))return;
                        var actual=Resolve(slot,id,resource,3,scope,subject);
                        prepared.Add(new PresentationOption(id,resource,resource,published.Identity.Version.ToString(),published.Identity.Sha256,
                            actual.IsSuccess,actual.IsSuccess?"":actual.Error.Message));
                    }
                }
                if(owner.HasLocalPlayer&&content.Pictures is {} store&&(IsCardLayer(slot)||slot==PresentationSlot.RoleSkin))
                {
                    foreach(var picture in store.List(owner.LocalPlayer.Id).Where(x=>x.Fits(slot,subject)&&(!runtimeOnly||x.Id==selected)))
                    {
                        bool exists=store.Available(owner.LocalPlayer.Id,picture);
                        prepared.Add(new PresentationOption(picture.Id,picture.Title,picture.Id,picture.Revision,picture.Digest,exists,
                            exists?"":"请重新定位图片。",PresentationSyncPolicy.Local,picture.Use==PictureUse.Paper,picture.Tracks()));
                    }
                }
                if(slot==PresentationSlot.CardFrame&&VisualScope.IsPaper(subject))prepared.RemoveAll(o=>o.Id!=OriginalCardStyle&&!o.HasPaper);
                options=prepared.AsReadOnly();if(!runtimeOnly&&slot!=PresentationSlot.SkillScene&&options.All(o=>o.Available))optionsCache[(scope,slot,subject)]=options;
            }
            applicable=declared;
            return options;
        }
        private static bool IsCardLayer(PresentationSlot slot)=>slot is PresentationSlot.CardFrame or PresentationSlot.CardMaterial or PresentationSlot.CardArtwork;
        private Result<PresentationChoices> Choices(ScopeRef scope,PresentationSlot slot,string subject,string? native,bool runtimeOnly=false,CardTryOn? trial=null,bool skipLocal=false)
        {
            if(!Enum.IsDefined(typeof(PresentationSlot),slot)||slot==PresentationSlot.RouteStory||!fields.ContainsKey((slot,"*"))||!Subject(subject)||native!=null&&!NativeAddress(native))return Fail<PresentationChoices>(CoreErrorCode.InvalidInput,"无效的信号、对象或宿主素材。");
            string globalField=fields[(slot,"*")],field=fields[(slot,subject=="*"?"*":"")];
            var pref=preferences.GetEffectiveSetting(field,scope);
            if(!pref.IsSuccess)return Result<PresentationChoices>.Failure(pref.Error);
            string? selected=null;bool inherited=false;long? defaultRevision=null;
            bool reverse=slot==PresentationSlot.CardArtwork&&VisualScope.IsBackArt(subject);
            var faceCard=reverse?subject.Substring(6):subject;
            bool paper=slot==PresentationSlot.CardFrame&&VisualScope.IsPaper(subject);
            string? matched=null;
            string? Pick(string key,string? saved)
            {
                if(trial==null)return saved;
                if(reverse&&key==subject)return trial.ChangeBack&&trial.Card==faceCard?trial.BackArt:saved;
                if(paper)return trial.ChangePaper&&key==VisualScope.Paper(trial.Target)?trial.Paper:saved;
                return key==trial.Target&&trial.Layers.TryGetValue(slot,out var value)?value:saved;
            }
            if(field==globalField)selected=Pick("*",pref.Value.PlayerJson==null?null:(string?)JToken.Parse(pref.Value.PlayerJson));
            else
            {
                var rows=SubjectSelections(pref.Value.PlayerJson);if(!rows.IsSuccess)return Result<PresentationChoices>.Failure(rows.Error);
                selected=skipLocal?null:Pick(subject,(string?)rows.Value[subject]);
                if(selected==null&&reverse)
                {
                    selected=Pick(faceCard,(string?)rows.Value[faceCard]);
                    if(selected!=null){matched=faceCard;inherited=true;}
                }
                if(selected==null&&IsCardLayer(slot))
                {
                    var card=paper?subject.Substring(7):faceCard;
                    foreach(string rule in content.CardRuleKeys(card))
                    {
                        var key=paper?VisualScope.Paper(rule):rule;
                        selected=Pick(key,(string?)rows.Value[key]);
                        if(selected!=null){matched=key;inherited=true;break;}
                    }
                }
                if(selected==null)
                {
                    if(paper)
                        selected=Pick(VisualScope.Paper("*"),(string?)rows.Value[VisualScope.Paper("*")]);
                    else
                    {
                        var global=preferences.GetEffectiveSetting(globalField,scope);
                        if(!global.IsSuccess)return Result<PresentationChoices>.Failure(global.Error);
                        defaultRevision=global.Value.Revision.Value;
                        selected=Pick("*",global.Value.PlayerJson==null?null:(string?)JToken.Parse(global.Value.PlayerJson));
                    }
                    if(!string.IsNullOrEmpty(selected)){inherited=true;matched="*";}
                }
            }
            var options=OptionsFor(scope,slot,faceCard,selected,runtimeOnly,false,out var declared);
            var visible=new HashSet<string>(options.Where(o=>o.Available).Select(o=>o.Id),StringComparer.Ordinal);
            string? effective=null;string reason="";var source=PresentationSource.Unavailable;
            if(!string.IsNullOrEmpty(selected)&&selected!=VisualScope.Recommended)
            {
                if(visible.Contains(selected!)){effective=selected;source=selected==OriginalCardStyle?PresentationSource.Native:PresentationSource.Player;}
                else reason="原个人选择的来源不可用。";
            }
            if(effective==null&&!paper)
            {
                var eligible=declared.Where(d=>SuggestedFor(d,faceCard)&&visible.Contains(d.Id)).ToArray();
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
            var syncPolicy=ResolveSlotSyncPolicy(scope,slot,out _,out var syncKey);
            return Result<PresentationChoices>.Success(new PresentationChoices(scope,slot,owner.LocalPlayer.Id,subject,selected,effective,source,field,pref.Value.Revision,options,reason.Trim(),actualValue,inherited,defaultRevision,syncPolicy,syncKey.Length>0?syncKey:null,matched));
        }
    }
}
