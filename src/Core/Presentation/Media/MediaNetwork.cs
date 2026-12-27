using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Presentation.Media
{
    internal sealed partial class MediaService
    {
        private sealed class Wire
        {
            public string Id="",Owner="",Operation="",Step="",Subject="",Room="",Reason="";
            public long Generation;public int Selected=-1;public DateTime? ReleasedUtc;
            public PresentationSlot Slot;public StoryRelease Release;public PresentationStatus Status;
            public Asset[] Candidates=Array.Empty<Asset>();
        }
        private sealed class ShareWire
        {
            public string Type="media.share.1",Kind="",Room="",Sender="",Career="",Operation="",Step="",Subject="",Battle="";
            public long Generation;
            public ScopeKind ScopeKind;
            public PresentationSlot Slot;
            public Asset[] Candidates=Array.Empty<Asset>();
        }
        private sealed class RemoteSkin
        {
            internal ScopeKind Kind;
            internal string Room="",Career="";
            internal long Generation;
            internal Asset[] Candidates=Array.Empty<Asset>();
        }
        private readonly Dictionary<string,RemoteSkin> remoteSkins=new(StringComparer.Ordinal);
        private readonly Dictionary<string,string> knownMemberCareers=new(StringComparer.Ordinal);
        private readonly HashSet<string> seenRemoteTriggers=new(StringComparer.Ordinal);
        private (ScopeRef Scope,string Career,string Signature)? lastBroadcastSkin;
        internal event Action<string,string>? RemoteFallbackObserved;
        private sealed class Reply
        {
            public string Type="",Id="",Room="",State="";
            public long Generation;public bool[]? Ready;public double Position,Duration;public bool Paused;
        }
        private sealed class Watch:IDisposable
        {
            private readonly MediaService world;private readonly SessionAccess actor;private readonly Playback job;private readonly Action<PresentationReceipt> callback;
            private PresentationStatus? status;private int selected=-2;private bool released,disposed;
            internal Watch(MediaService world,SessionAccess actor,Playback job,Action<PresentationReceipt> callback)
            {this.world=world;this.actor=actor;this.job=job;this.callback=callback;}
            internal bool InScope(ScopeRef scope)=>job.Scope.Equals(scope);
            internal void Update()
            {
                if(disposed)return;
                if(!actor.IsActive||!actor.HasLocalPlayer||actor.LocalPlayer.Id!=job.Player){Dispose();return;}
                var room=world.network.CurrentMembership;
                bool canReceiveHost=job.Replica&&world.scopes.IsLive(job.Scope)&&room.Connected&&room.RoomId==job.Room&&room.Generation==job.RoomGeneration;
                bool final=Terminal(job.Status)&&(job.Released||!canReceiveHost);
                if(status==job.Status&&selected==job.Selected&&released==job.Released&&final){Dispose();return;}
                if(status==job.Status&&selected==job.Selected&&released==job.Released)return;
                status=job.Status;selected=job.Selected;released=job.Released;
                try{using(ExecutionGuard.Restrict(actor))callback(job.Read());}catch(Exception ex){Diag.For(world.log, "presentation.listener-failed")?.Write(("reason", ex.GetBaseException()));}
                if(final)Dispose();
            }
            public void Dispose(){if(disposed)return;disposed=true;world.watchers.Remove(this);actor.RemoveCleanup(Dispose);}
        }
        private readonly List<Watch> watchers=new List<Watch>();
        private sealed class RecentWatch:IDisposable
        {
            private readonly Api api;private readonly MediaService world;private readonly SessionAccess actor;private readonly string player;
            private readonly Action<IReadOnlyList<PresentationReceipt>> listener;private bool disposed;
            internal readonly ScopeRef Scope;
            internal RecentWatch(Api api,MediaService world,SessionAccess actor,ScopeRef scope,Action<IReadOnlyList<PresentationReceipt>> listener)
            {this.api=api;this.world=world;this.actor=actor;player=actor.LocalPlayer.Id;Scope=scope;this.listener=listener;}
            internal void Notify()
            {
                if(disposed)return;
                if(!actor.IsActive||!actor.HasLocalPlayer||actor.LocalPlayer.Id!=player){Dispose();return;}
                var rows=api.GetRecent(Scope);if(!rows.IsSuccess){Dispose();return;}
                try{using(ExecutionGuard.Restrict(actor))listener(rows.Value);}catch(Exception e){Diag.For(world.log, "presentation.listener-failed")?.Write(("reason", e.GetBaseException()));}
            }
            public void Dispose(){if(disposed)return;disposed=true;world.recentWatchers.Remove(this);actor.RemoveCleanup(Dispose);}
        }
        private readonly List<RecentWatch> recentWatchers=new List<RecentWatch>();
        private readonly HashSet<ScopeRef> recentChanged=new HashSet<ScopeRef>();
        private static bool Terminal(PresentationStatus state)=>state==PresentationStatus.Completed||state==PresentationStatus.Skipped||state==PresentationStatus.Interrupted;
        private static long After(double seconds)=>Now+TimeSpan.FromSeconds(seconds).Ticks;
        private static string Signature(PresentationRequest r)=>Key(r.Slot.ToString(),r.Subject,r.Audience.ToString(),r.Release.ToString(),r.NativeResource??"",r.Preview.ToString(),JsonConvert.SerializeObject(r.Candidates));
        internal ScopeRef NativeScope()
        {
            foreach(var kind in new[]{ScopeKind.Battle,ScopeKind.Adventure,ScopeKind.Lobby})
            {var found=scopes.OfKind(kind);if(found.Count==1)return found[0];}
            return scopes.Root;
        }
        internal static string[] PlaybackOrder(PresentationDefinition spec,string playback,string candidate)
        {
            if(spec.AlternativeResources.Count==0)return new[]{spec.Resource};
            var takes=new[]{spec.Resource}.Concat(spec.AlternativeResources).ToArray();
            if(spec.OrderedFallbacks)return takes;
            int first=(int)(Convert.ToUInt32(Key(playback,candidate).Substring(0,8),16)%(uint)takes.Length);
            return takes.Skip(first).Concat(takes.Take(first)).ToArray();
        }
        private Result<PresentationReceipt> Begin(SessionAccess actor,PresentationRequest request,bool observed=false,bool loopMusic=false)
        {
            if(request==null)return Fail<PresentationReceipt>(CoreErrorCode.InvalidInput,"缺少演出请求。");
            var guard=observed?actor.CheckRead(request.Scope):actor.CheckWrite(request.Scope);if(!guard.IsSuccess)return Result<PresentationReceipt>.Failure(guard.Error);
            if(!actor.HasLocalPlayer||!Name(request.Operation)||!Name(request.Step)||!Subject(request.Subject)||
                !Enum.IsDefined(typeof(PresentationSlot),request.Slot)||!Enum.IsDefined(typeof(StoryRelease),request.Release)||
                !Enum.IsDefined(typeof(PresentationAudience),request.Audience)||request.Candidates.Count>12||request.Candidates.Any(s=>!Name(s))||
                request.Candidates.Distinct(StringComparer.Ordinal).Count()!=request.Candidates.Count||
                request.NativeResource!=null&&!NativeAddress(request.NativeResource)||request.Preview&&(request.Audience!=PresentationAudience.Personal||request.Release!=StoryRelease.Immediate||request.Candidates.Count!=1))return Fail<PresentationReceipt>(CoreErrorCode.InvalidInput,"演出请求包含无效的范围、来源、候选或重复选项。");
            bool internalRouteStory=ReferenceEquals(actor,owner)&&request.Slot==PresentationSlot.RouteStory&&request.Step=="route-story"&&
                request.Audience==PresentationAudience.Unified&&request.Release==StoryRelease.AfterAudienceFinishes;
            if(request.Slot==PresentationSlot.RouteStory&&!internalRouteStory)
                return Fail<PresentationReceipt>(CoreErrorCode.InvalidInput,"模式剧情只由原剧情页面触发。");
            var room=network.CurrentMembership;
            if(request.Audience==PresentationAudience.Unified&&(room.Connected?!room.IsHost:!actor.IsAuthority))return Fail<PresentationReceipt>(CoreErrorCode.NotAuthorized,"统一演出由当前主机提交。");
            string holder=actor.Provider.Value+"/"+actor.Module.Value;
            string roomKey=request.Audience==PresentationAudience.Unified&&room.Connected?room.RoomId+"/"+room.Generation:"";
            string id=Key(request.Scope.InstanceId,actor.LocalPlayer.Id,holder,request.Operation,request.Step,roomKey);
            string signature=Signature(request);
            if(jobs.TryGetValue(id,out var previous))return previous.Signature==signature?Result<PresentationReceipt>.Success(previous.Read()):
                Fail<PresentationReceipt>(CoreErrorCode.Conflict,"相同原操作和步骤已提交不同的演出。");
            var candidates=new List<Asset>();
            if(internalRouteStory)
            {
                candidates.AddRange(RouteStoryAssets(request.Scope,request.Subject,request.Candidates));
            }
            else
            {
                var selected=Choices(request.Scope,request.Slot,request.Subject,request.NativeResource);if(!selected.IsSuccess)return Result<PresentationReceipt>.Failure(selected.Error);
                var options=selected.Value.Options.ToDictionary(o=>o.Id,StringComparer.Ordinal);var order=new List<string>();
                if(!request.Preview&&request.Audience==PresentationAudience.Personal&&selected.Value.Source==PresentationSource.Player)order.Add(selected.Value.Effective!);
                order.AddRange(request.Candidates);
                if(!request.Preview&&request.Audience==PresentationAudience.Personal)order.AddRange(DefaultIds(request.Slot,request.Subject,
                    options.Values.Where(v=>v.Available).Select(v=>v.Id)));
                if(request.NativeResource!=null)order.Add("native");
                foreach(var candidate in order.Distinct(StringComparer.Ordinal))
                {
                    if(candidate=="native"&&request.NativeResource!=null)
                    {
                        var native=Resolve(request.Slot,"native",request.NativeResource,3,request.Scope);if(native.IsSuccess)candidates.Add(native.Value);
                    }
                    else if(options.TryGetValue(candidate,out var opt)&&opt.Available)
                    {
                        definitions.TryGetValue(candidate,out var spec);
                        var resources=spec==null?new[]{opt.Resource}:PlaybackOrder(spec.Spec,id,candidate);
                        if(spec?.Spec.ReducedMotionResource is {} soft)
                        {
                            resources[0]=FirstResource(spec.Spec,request.Scope);
                            // A full-motion host can also accept the reduced version requested by another viewer.
                            if(request.Audience==PresentationAudience.Unified&&resources[0]!=soft)
                                resources=new[]{resources[0],soft,resources[1]};
                        }
                        foreach(string resource in resources)
                        {
                            var found=Resolve(request.Slot,candidate,resource,spec?.Spec.Seconds??3,request.Scope,request.Subject);
                            if(found.IsSuccess){found.Value.OrderedFallbacks=spec?.Spec.OrderedFallbacks==true;candidates.Add(found.Value);}
                        }
                    }
                }
            }
            if(request.Audience==PresentationAudience.Unified&&candidates.Any(c=>c.Picture!=null||LocalCostume(c)))
                return Fail<PresentationReceipt>(CoreErrorCode.NotAuthorized,"个人素材和本地皮肤只能在本机显示。");
            var job=new Playback(id,holder,request,candidates.Take(12).ToArray(),signature){Player=actor.LocalPlayer.Id,Deadline=After(12),Order=++nextPlayback,
                AutomaticCardScene=observed&&ReferenceEquals(actor,owner)&&request.Slot==PresentationSlot.CardScene,
                Persistent=loopMusic&&request.Slot==PresentationSlot.BattleMusic&&request.Audience==PresentationAudience.Personal};
            if(job.Released)job.ReleasedUtc=DateTime.UtcNow;
            job.Members.Add(job.Player);
            if(request.Audience==PresentationAudience.Unified&&room.Connected)
            {
                job.Room=room.RoomId;job.RoomGeneration=room.Generation;job.Coordinator=room.HostMember;job.Members.UnionWith(room.Members);
                if(Encoding.UTF8.GetByteCount(Encode(job))>15360)return Fail<PresentationReceipt>(CoreErrorCode.InvalidInput,"本次统一演出的候选清单超出房间消息容量。");
            }
            jobs[id]=job;Trace(job,"admitted");
            if(job.Candidates.Length==0)Finish(job,PresentationStatus.Skipped,"当前没有可用的候选素材。");
            else Preflight(job);
            dirty=true;return Result<PresentationReceipt>.Success(job.Read());
        }
        private bool Local(Playback j)=>owner.HasLocalPlayer&&owner.LocalPlayer.Id==j.Player&&scopes.IsLive(j.Scope);
        private void Preflight(Playback j)
        {
            if(ReferenceEquals(player,null)||player==null){if(j.Replica)Ready(j,new bool[j.Candidates.Length]);else Finish(j,PresentationStatus.Skipped,"原生播放设备尚未就绪。");return;}
            var flags=new bool[j.Candidates.Length];
            if (!j.Request.Preview && j.Request.Step != "route-story" && !PersonalSlotEnabled(j.Scope,j.Request.Slot)) { Ready(j,flags);return; }
            int pending=flags.Length;
            for(int i=0;i<flags.Length;i++)
            {
                int index=i;var offered=j.Candidates[index];
                if(j.Replica&&!AcceptsOffer(j.Scope,j.Request.Slot,j.Request.Subject,offered,true))
                {Done(false);continue;}
                var local=Resolve(j.Request.Slot,offered.Id,offered.Resource,offered.Seconds,j.Scope,j.Request.Subject);
                if(!local.IsSuccess||local.Value.Identity!=offered.Identity){Done(false);continue;}
                offered.Path=local.Value.Path;
                offered.SkillFilm=local.Value.SkillFilm;
                player.Probe(offered,j.Id,(ready)=>Done(ready));
                void Done(bool value){flags[index]=value;if(--pending==0&&Local(j)&&!Terminal(j.Status))Ready(j,flags);}
            }
        }
        private void Ready(Playback j,bool[] flags)
        {
            j.Votes[j.Player]=flags;
            Trace(j,"ready");
            if(j.Replica){ReplyToHost(j,"ready",flags);TryPlay(j);}
            else Choose(j);
        }
        private void Choose(Playback job)
        {
            if(job.Chosen||Terminal(job.Status)||!job.Members.All(id=>job.Votes.ContainsKey(id)))return;
            job.Chosen=true;
            for(int i=0;i<job.Candidates.Length;i++)
                if(job.Members.All(member=>job.Votes[member][i])){job.Selected=i;break;}
            if(job.Selected<0){Finish(job,PresentationStatus.Skipped,"参与者没有共同核实的可播放版本。");return;}
            job.Status=PresentationStatus.Loading;
            foreach(string member in job.Members)job.AliveUntil[member]=After(16);
            Trace(job,"selected");dirty=true;TryPlay(job);
        }
        private bool CanStartCardScene(Playback j)=>Local(j)&&signals?.AcceptsCardScene(j.Scope)!=false;
        private bool SkipExpiredCardScene(Playback j)
        {
            if(!j.AutomaticCardScene)return false;
            if(j.LocalStartedUtc.HasValue&&player?.Suspended(j.Id)!=true)return false;
            if(CanStartCardScene(j))return false;
            Finish(j,PresentationStatus.Skipped,"战斗已进入结算。");
            return true;
        }
        private void TryPlay(Playback j)
        {
            if(j.Running||j.LocalFinished||Terminal(j.Status)||j.Selected<0||!j.Votes.TryGetValue(j.Player,out var flags)||j.Selected>=flags.Length||!flags[j.Selected])return;
            // A settlement can begin while a decoder is preparing and before the battle scope is closed.
            if(SkipExpiredCardScene(j))return;
            j.Running=true;
            try
            {
                if(player==null||!player.Play(j.Id,j.Scope,j.Request.Slot,j.Request.Subject,j.Candidates[j.Selected],j.Persistent,j.Request.Preview,()=>{
                    if(j.LocalFinished||Terminal(j.Status))return;j.Status=PresentationStatus.Playing;j.LocalStartedUtc=DateTime.UtcNow;Trace(j,"playing");dirty=true;
                    if(!j.Request.Preview)Actual(j.Scope,j.Request.Slot,j.Request.Subject,j.Candidates[j.Selected].Id+" · "+j.Candidates[j.Selected].Version);
                },ok=>Ended(j,ok),j.AutomaticCardScene?()=>CanStartCardScene(j):null))
                {Ended(j,false);return;}
            }
            catch(Exception ex){Diag.For(log, "presentation.play-failed")?.Write(("id", j.Id), ("reason", ex.GetBaseException()));Ended(j,false);}
        }
        internal static int NextFallback(Asset[] choices,bool[] ready,int current,PresentationAudience audience,bool started)
        {
            if(started||audience!=PresentationAudience.Personal||current<0||current>=choices.Length||!choices[current].OrderedFallbacks)return -1;
            for(int i=current+1;i<choices.Length&&i<ready.Length&&choices[i].Id==choices[current].Id;i++)
                if(ready[i])return i;
            return -1;
        }
        private void Ended(Playback j,bool ok)
        {
            if(j.LocalFinished||Terminal(j.Status))return;
            if(!ok&&player!=null&&j.Votes.TryGetValue(j.Player,out var ready))
            {
                int next=NextFallback(j.Candidates,ready,j.Selected,j.Request.Audience,j.LocalStartedUtc.HasValue);
                if(next>=0)
                {
                    player.StopSurface(j.Id);
                    j.Selected=next;j.Running=false;Trace(j,"fallback");TryPlay(j);return;
                }
            }
            j.LocalFinished=true;j.LocalResult=ok?"ended":"failed";
            if(j.Replica){ReplyToHost(j,j.LocalResult,null);return;}
            if(!ok){Finish(j,PresentationStatus.Interrupted,"播放源未能完成此次演出。");return;}
            CompletedBy(j,j.Player,false);
        }
        private void SkipLocal(Playback j)
        {
            if(Terminal(j.Status))return;
            if(j.Room.Length==0){Finish(j,PresentationStatus.Skipped,"玩家已跳过演出。");return;}
            if(j.LocalFinished)return;
            j.LocalFinished=true;j.LocalResult="skip";if(j.Selected>=0)player?.Stop(j.Id);
            if(j.Replica)ReplyToHost(j,"skip",null);else CompletedBy(j,j.Player,true);
        }
        private void CompletedBy(Playback j,string member,bool skipped)
        {
            if(!j.Finished.Add(member))return;
            if(skipped)j.Skipped.Add(member);
            if(!j.Finished.IsSupersetOf(j.Members))return;
            if(j.Skipped.IsSupersetOf(j.Members))Finish(j,PresentationStatus.Skipped,"全体参与者已跳过。");
            else Finish(j,PresentationStatus.Completed,j.Skipped.Count==0?"全体参与者已完成。":"所有参与者已看完或选择跳过。");
        }
        private void Stop(Playback j,string why){if(!Terminal(j.Status))Finish(j,PresentationStatus.Interrupted,why);}
        private void Finish(Playback j,PresentationStatus state,string why,bool fromHost=false)
        {
            if(Terminal(j.Status)&&(!fromHost||j.Released&&j.Status==state))return;
            j.Status=state;j.Reason=why;j.LocalFinished=true;
            if(!j.Replica||fromHost){j.Released=true;if(!j.Replica)j.ReleasedUtc??=DateTime.UtcNow;}
            player?.Stop(j.Id);dirty=true;
            foreach(var watch in watchers.ToArray())watch.Update();
            Trace(j,"closed");
        }
        private void Trace(Playback j,string name)
        {
            recentChanged.Add(j.Scope);
            var selected=j.Selected<0?null:j.Candidates[j.Selected];
            Diag.For(log, "presentation." + name)?.Write(
                ("id", j.Id), ("scope", j.Scope.InstanceId), ("owner", j.Owner),
                ("operation", j.Request.Operation), ("step", j.Request.Step), ("status", j.Status),
                ("option", (selected?.Id??"-")), ("version", (selected?.Version??"-")), ("sha256", (selected?.Digest??"-")),
                ("release", j.Released));
        }
        private void ReplyToHost(Playback job,string state,bool[]? flags,double position=0,double duration=0,bool paused=false)
        {
            var room=network.CurrentMembership;if(!room.Connected||room.RoomId!=job.Room||room.Generation!=job.RoomGeneration)return;
            network.SendPresentation(room.HostMember,JsonConvert.SerializeObject(new Reply{Type="media.signal.1",Id=job.Id,Room=job.Room,Generation=job.RoomGeneration,
                State=state,Ready=flags,Position=position,Duration=duration,Paused=paused}));
        }
        private static string Encode(Playback j)=>JsonConvert.SerializeObject(new Wire{Id=j.Id,Owner=j.Owner,Operation=j.Request.Operation,Step=j.Request.Step,Subject=j.Request.Subject,
            Room=j.Room,Generation=j.RoomGeneration,Slot=j.Request.Slot,Release=j.Request.Release,Status=j.Status,Selected=j.Selected,Reason=j.Reason,Candidates=j.Candidates,ReleasedUtc=j.ReleasedUtc});
        private IReadOnlyDictionary<string,string> Project(ScopeRef scope,string member)
        {
            var result=new Dictionary<string,string>(StringComparer.Ordinal);
            var room=network.CurrentMembership;if(!room.Connected||!room.IsHost)return result;
            foreach(var release in routeReleases.Where(p=>p.Key.Scope.Equals(scope)&&p.Key.Room==room.RoomId&&p.Key.Epoch==room.Generation&&p.Value.Contains(member)))
                result["route."+release.Key.Operation.Substring("mode-page/".Length)]=release.Key.Operation;
            foreach(var j in jobs.Values.Where(x=>!x.Replica&&x.Request.Audience==PresentationAudience.Unified&&x.Scope.Equals(scope)&&x.Room==room.RoomId&&x.RoomGeneration==room.Generation&&x.Members.Contains(member)&&!x.TerminalAcks.Contains(member)&&Local(x)))
            {
                result[j.Id]=Encode(j);
            }
            return result;
        }
        private void Accept(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
        {
            var room=network.CurrentMembership;if(!room.Connected||room.IsHost||!owner.HasLocalPlayer)return;
            foreach(var pair in delta)
            {
                if(pair.Key.StartsWith("route.",StringComparison.Ordinal))
                {
                    if(pair.Key.Length==70&&pair.Value=="mode-page/"+pair.Key.Substring(6))
                        originalRouteReleases.Add((scope,room.RoomId,room.Generation,pair.Value));
                    continue;
                }
                if(pair.Value==null){if(jobs.TryGetValue(pair.Key,out var retired)&&retired.Replica)Stop(retired,"主机已结束此演出。");continue;}
                Wire? w;try{w=JsonConvert.DeserializeObject<Wire>(pair.Value);}catch(JsonException){continue;}
                if(w==null||w.Id!=pair.Key||w.Id.Length!=64||w.Room!=room.RoomId||w.Generation!=room.Generation||w.Candidates==null||
                    w.Candidates.Length>12||w.Candidates.Any(a=>a==null||!Name(a.Id)||!Address(a.Resource)||!Name(a.Version,128)||
                        !Enum.TryParse<ResourceKind>(a.Kind,out _)||double.IsNaN(a.Seconds)||a.Seconds<=0||a.Seconds>300)||
                    !Enum.IsDefined(typeof(PresentationSlot),w.Slot)||!Enum.IsDefined(typeof(PresentationStatus),w.Status)||!Enum.IsDefined(typeof(StoryRelease),w.Release)||
                    w.Selected< -1||w.Selected>=w.Candidates.Length||!Subject(w.Subject)||!Name(w.Operation)||!Name(w.Step))continue;
                if(!jobs.TryGetValue(w.Id,out var j))
                {
                    j=new Playback(w.Id,w.Owner,new PresentationRequest(scope,w.Slot,w.Subject,w.Operation,w.Step,PresentationAudience.Unified,release:w.Release),
                        w.Candidates,"replica"){Replica=true,Player=room.LocalMember,Room=w.Room,RoomGeneration=w.Generation,Coordinator=room.HostMember,Deadline=After(16),Order=++nextPlayback};
                    jobs.Add(j.Id,j);Trace(j,"admitted");if(!Terminal(w.Status))Preflight(j);
                }
                if(!j.Replica||!j.Scope.Equals(scope)||j.Room!=w.Room||j.RoomGeneration!=w.Generation)continue;
                j.ReleasedUtc=w.ReleasedUtc;
                if(Terminal(w.Status)){if(j.Selected<0)j.Selected=w.Selected;Finish(j,w.Status,w.Reason,true);ReplyToHost(j,"retired",null);continue;}
                if(Terminal(j.Status))continue;
                if(!j.Chosen&&w.Selected>=0){j.Selected=w.Selected;j.Chosen=true;j.Deadline=After(16);Trace(j,"selected");TryPlay(j);}
            }
        }
        private void Receive(NetworkPeerMessage packet)
        {
            var room=network.CurrentMembership;if(!room.Connected||packet.RoomId!=room.RoomId||packet.Generation!=room.Generation)return;
            JObject root;try{root=JObject.Parse(packet.Payload);}catch(JsonException){return;}
            string? packetType=(string?)root["Type"];
            if(packetType=="media.share.1"){ReceiveShare(packet,room,root.ToObject<ShareWire>());return;}
            Reply? reply;try{reply=root.ToObject<Reply>();}catch(JsonException){return;}
            if(reply==null||reply.Type!="media.signal.1"||reply.Room!=room.RoomId||reply.Generation!=room.Generation||
                !jobs.TryGetValue(reply.Id,out var job)||job.Room!=room.RoomId||job.RoomGeneration!=room.Generation)return;
            if(!room.IsHost)
            {
                if(job.Replica&&packet.IsFromHost&&packet.PlayerId==job.Coordinator&&reply.State=="host-live")job.Deadline=After(16);
                return;
            }
            if(job.Replica||packet.IsFromHost||!job.Members.Contains(packet.PlayerId))return;
            if(Terminal(job.Status)){if(reply.State=="retired"&&job.TerminalAcks.Add(packet.PlayerId))dirty=true;return;}
            if(reply.State=="ready"&&reply.Ready?.Length==job.Candidates.Length&&!job.Votes.ContainsKey(packet.PlayerId))
            {job.Votes.Add(packet.PlayerId,reply.Ready);Choose(job);}
            else if(reply.State=="skip")CompletedBy(job,packet.PlayerId,true);
            else if(job.Selected>=0&&reply.State=="failed")Finish(job,PresentationStatus.Interrupted,"有参与端未能继续播放。");
            else if(job.Selected>=0&&reply.State=="ended")CompletedBy(job,packet.PlayerId,false);
            else if(job.Selected>=0&&reply.State=="progress")Progress(job,packet.PlayerId,reply.Position,reply.Duration,reply.Paused);
        }
        private static void Progress(Playback job,string member,double position,double duration,bool paused)
        {
            if(double.IsNaN(position)||double.IsInfinity(position)||position<0||double.IsNaN(duration)||double.IsInfinity(duration)||duration<0||
                duration>0&&position>duration+2||job.Finished.Contains(member))return;
            if(paused||!job.LastPosition.TryGetValue(member,out double old)||position>old+.01)
            {job.AliveUntil[member]=After(16);job.LastPosition[member]=position;}
        }
        private void Monitor(Playback j)
        {
            if(!j.Chosen||j.Selected<0)
            {
                if(j.Replica&&Now>=j.NextPulse&&j.Votes.TryGetValue(j.Player,out var ready))
                {j.NextPulse=After(2);ReplyToHost(j,"ready",ready);if(j.LocalResult=="skip")ReplyToHost(j,"skip",null);}
                if(Now>=j.Deadline)Finish(j,PresentationStatus.Skipped,"等候参与端核实素材超时。");
                return;
            }
            if(j.Room.Length==0||j.Request.Audience!=PresentationAudience.Unified)return;
            if(Now>=j.NextPulse)
            {
                j.NextPulse=After(2);
                if(j.Replica&&j.LocalFinished&&j.LocalResult.Length>0)ReplyToHost(j,j.LocalResult,null);
                else if(!j.LocalFinished&&player!=null&&player.TryProgress(j.Id,out var position,out var duration,out bool paused))
                {
                    if(j.Replica)ReplyToHost(j,"progress",null,position,duration,paused);
                    else Progress(j,j.Player,position,duration,paused);
                }
                if(!j.Replica)
                {
                    string wire=JsonConvert.SerializeObject(new Reply{Type="media.signal.1",State="host-live",Id=j.Id,Room=j.Room,Generation=j.RoomGeneration});
                    foreach(string member in j.Members)if(member!=j.Player)network.SendPresentation(member,wire);
                }
            }
            if(j.Replica)
            {if(Now>=j.Deadline)Finish(j,PresentationStatus.Interrupted,"未收到原房主的演出状态，等待权威结果。");}
            else if(j.Members.Any(m=>!j.Finished.Contains(m)&&j.AliveUntil.TryGetValue(m,out long until)&&Now>=until))
                Finish(j,PresentationStatus.Interrupted,"有参与端已失去播放进度。");
        }
        private void Membership(NetworkMembership room)
        {
            foreach(var job in jobs.Values.Where(j=>j.Room.Length>0&&!Terminal(j.Status)).ToArray())
                if(!room.Connected||job.Room!=room.RoomId||job.RoomGeneration!=room.Generation)Stop(job,"房间或成员代次已更换。");
            foreach(var key in remoteSkins.Keys.Where(id=>!room.Connected||!room.Members.Contains(id)||remoteSkins[id].Room!=room.RoomId||remoteSkins[id].Generation!=room.Generation).ToArray())
                remoteSkins.Remove(key);
            if(!room.Connected){knownMemberCareers.Clear();seenRemoteTriggers.Clear();lastBroadcastSkin=null;}
            else if(lastBroadcastSkin is {} prior&&scopes.IsLive(prior.Scope)&&prior.Career.Length>0)
            {
                lastBroadcastSkin=null;
                SyncLocalRoleSkin(prior.Scope,prior.Career);
            }
            signals?.RefreshBindings(MediaRefresh.Roles|MediaRefresh.Field);
        }
        internal void ClearRemoteSyncState()
        {
            remoteSkins.Clear();knownMemberCareers.Clear();seenRemoteTriggers.Clear();lastBroadcastSkin=null;
        }
        private void CloseRemoteSyncScope(ScopeRef scope)
        {
            seenRemoteTriggers.Clear();
            if(lastBroadcastSkin is {} prior&&prior.Scope.Equals(scope))
            {
                lastBroadcastSkin=null;
                BroadcastSkinPacket(scope,"skin-clear",prior.Career,Array.Empty<Asset>());
            }
            // A faster peer can already have offered its chest appearance before
            // the local battle finishes. Never withdraw that newer offer here.
            foreach(var pair in remoteSkins.Where(p=>p.Value.Kind==scope.Kind).ToArray())remoteSkins.Remove(pair.Key);
            if(scope.Kind==ScopeKind.Battle)knownMemberCareers.Clear();
        }
        internal void EndChestSkin(ScopeRef scope)
        {
            if(lastBroadcastSkin is {} prior&&prior.Scope.Equals(scope))SyncLocalRoleSkin(scope,"");
            foreach(var pair in remoteSkins.Where(p=>p.Value.Kind==scope.Kind).ToArray())remoteSkins.Remove(pair.Key);
        }
        private void ResyncRoleSkin()
        {
            if(lastBroadcastSkin is {} prior&&scopes.IsLive(prior.Scope))SyncLocalRoleSkin(prior.Scope,prior.Career);
        }
        internal void SetKnownMemberCareer(string playerId,string career)
        {
            if(string.IsNullOrEmpty(playerId))return;
            if(knownMemberCareers.TryGetValue(playerId,out var prior)&&prior==career)return;
            knownMemberCareers[playerId]=career;
            if(remoteSkins.TryGetValue(playerId,out var skin)&&skin.Kind==NativeScope().Kind&&skin.Career!=career)
            {
                remoteSkins.Remove(playerId);
                RemoteFallbackObserved?.Invoke(playerId,"character-changed");
            }
        }
        internal void SyncLocalRoleSkin(ScopeRef scope,string career,Asset[]? resolved=null)
        {
            if(!owner.HasLocalPlayer||!scopes.IsLive(scope))return;
            var room=network.CurrentMembership;
            if(!room.Connected||string.IsNullOrEmpty(career))
            {
                if(lastBroadcastSkin is {} prev&&prev.Career.Length>0&&room.Connected)
                    BroadcastSkinPacket(scope,"skin-clear",prev.Career,Array.Empty<Asset>());
                lastBroadcastSkin=null;
                return;
            }
            var candidates=resolved??ResolveOutfit(scope,new CharacterAppearance(career,ResourceUse.BattlePortrait,AppearanceMotion.Frames)).Choices;
            var shareable=candidates.Length==0||candidates[0].Picture!=null?Array.Empty<Asset>():
                candidates.Where(a=>CanShareOption(scope,PresentationSlot.RoleSkin,a.Id)).Take(12).ToArray();
            if(shareable.Length==0)
            {
                var prior=lastBroadcastSkin;
                lastBroadcastSkin=(scope,career,"");
                if(prior is {} prev&&prev.Signature.Length>0)
                    BroadcastSkinPacket(scope,"skin-clear",prev.Career,Array.Empty<Asset>());
                return;
            }
            string sig=room.RoomId+"/"+room.Generation+"/"+career+"/"+string.Join("|",shareable.Select(a=>a.Identity));
            if(lastBroadcastSkin is {} existing&&existing.Signature==sig&&existing.Scope.Equals(scope))return;
            lastBroadcastSkin=(scope,career,sig);
            BroadcastSkinPacket(scope,"skin",career,shareable);
        }
        private void BroadcastSkinPacket(ScopeRef scope,string kind,string career,Asset[] candidates)
        {
            var room=network.CurrentMembership;if(!room.Connected)return;
            string payload=JsonConvert.SerializeObject(new ShareWire{Kind=kind,Room=room.RoomId,Generation=room.Generation,
                ScopeKind=scope.Kind,Sender=room.LocalMember,Career=career,Slot=PresentationSlot.RoleSkin,Subject=career,Candidates=candidates});
            foreach(string member in room.Members)if(member!=room.LocalMember)network.SendPresentation(member,payload);
        }
        internal Asset[] RemoteRoleSkin(ScopeRef scope,string playerId,string career)
        {
            var room=network.CurrentMembership;
            if(!room.Connected||!owner.HasLocalPlayer||!scopes.IsLive(scope)||string.IsNullOrEmpty(playerId)||string.IsNullOrEmpty(career))
                return Array.Empty<Asset>();
            if(!remoteSkins.TryGetValue(playerId,out var skin)||skin.Kind!=scope.Kind||skin.Room!=room.RoomId||skin.Generation!=room.Generation)
                return Array.Empty<Asset>();
            if(skin.Career!=career)
            {
                RemoteFallbackObserved?.Invoke(playerId,"character-changed");
                return Array.Empty<Asset>();
            }
            if(!PersonalSlotEnabled(scope,PresentationSlot.RoleSkin))
            {
                RemoteFallbackObserved?.Invoke(playerId,"disabled");
                return Array.Empty<Asset>();
            }
            var verified=VerifyRemoteCandidates(scope,PresentationSlot.RoleSkin,career,skin.Candidates);
            if(verified.Length==0)RemoteFallbackObserved?.Invoke(playerId,"sync-or-source-unavailable");
            return verified;
        }
        private static bool BattleSignal(PresentationSlot slot)=>
            slot is PresentationSlot.SkillScene or PresentationSlot.CardScene or PresentationSlot.CardSound;
        internal bool CurrentSignal(ScopeRef scope,PresentationSlot slot,string token)=>
            !BattleSignal(slot)||!string.IsNullOrEmpty(token)&&token==network.CurrentBattleToken(scope);
        internal void TryBroadcastTrigger(ScopeRef scope,PresentationSlot slot,string subject,string operation,string step,Asset[] selected,string career="")
        {
            var room=network.CurrentMembership;
            if(!room.Connected||!owner.HasLocalPlayer||selected.Length==0)return;
            var primary=selected[0];
            if(!CanShareOption(scope,slot,primary.Id))return;
            // The sender advertises released variants of this one skill, never their motion preference.
            if(primary.SkillFilm&&definitions.TryGetValue(primary.Id,out var skill)&&skill.Spec.ReducedMotionResource is {} soft)
            {
                selected=new[]{skill.Spec.Resource,soft}.Concat(skill.Spec.AlternativeResources)
                    .Select(r=>Resolve(slot,primary.Id,r,skill.Spec.Seconds,scope,subject)).Where(r=>r.IsSuccess).Select(r=>r.Value).ToArray();
            }
            var shareable=selected.Where(a=>a.Id==primary.Id&&CanShareOption(scope,slot,a.Id)).Take(12).ToArray();
            if(shareable.Length==0)return;
            string token=BattleSignal(slot)?network.CurrentBattleToken(scope):"";
            if(BattleSignal(slot)&&token.Length==0)return;
            string payload=JsonConvert.SerializeObject(new ShareWire{Kind="trigger",Room=room.RoomId,Generation=room.Generation,Battle=token,
                ScopeKind=scope.Kind,Sender=room.LocalMember,Career=career,Slot=slot,Subject=subject,Operation=operation,Step=step,Candidates=shareable});
            foreach(string member in room.Members)if(member!=room.LocalMember)network.SendPresentation(member,payload);
        }
        private ScopeRef? ResolveIncomingScope(ScopeKind kind)
        {
            if(kind==ScopeKind.Runtime)return scopes.Root;
            var matches=scopes.OfKind(kind);
            return matches.Count>0?matches[0]:null;
        }
        internal bool AcceptsOffer(ScopeRef scope,PresentationSlot slot,string subject,Asset offered,bool unified)
        {
            if(offered.Id=="native"||offered.Id==RawPrefix+offered.Resource)return true; // Resolve checks native addresses and public targets.
            if(!definitions.TryGetValue(offered.Id,out var declaration))return false;
            var spec=declaration.Spec;
            if(spec.LocalCostume||spec.Slot!=slot||spec.Subject!="*"&&spec.Subject!=subject)return false;
            if(slot==PresentationSlot.CardScene&&offered.Seconds!=spec.Seconds)return false;
            if(spec.ReducedMotionResource is {} soft)
            {
                if(offered.Seconds!=spec.Seconds)return false;
                if(unified&&offered.Resource==soft)return true;
            }
            return offered.Resource==FirstResource(spec,scope)||spec.AlternativeResources.Contains(offered.Resource);
        }
        internal Asset[] VerifyRemoteCandidates(ScopeRef scope,PresentationSlot slot,string subject,Asset[] offered)
        {
            var verified=new List<Asset>();
            foreach(var candidate in offered)
            {
                if(!CanShareOption(scope,slot,candidate.Id))continue;
                if((BattleSignal(slot)||slot==PresentationSlot.RoleSkin)&&!AcceptsOffer(scope,slot,subject,candidate,false))continue;
                var local=Resolve(slot,candidate.Id,candidate.Resource,candidate.Seconds,scope,subject);
                if(!local.IsSuccess||local.Value.Identity!=candidate.Identity)continue;
                local.Value.OrderedFallbacks=true;
                verified.Add(local.Value);
            }
            return verified.ToArray();
        }
        private void ReceiveShare(NetworkPeerMessage packet,NetworkMembership room,ShareWire? wire)
        {
            if(wire==null||!owner.HasLocalPlayer||wire.Room!=room.RoomId||wire.Generation!=room.Generation||
                string.IsNullOrEmpty(packet.PlayerId)||packet.PlayerId==room.LocalMember||!room.Members.Contains(packet.PlayerId)||
                wire.Sender!=packet.PlayerId||wire.Candidates==null||wire.Candidates.Length>12||
                wire.Candidates.Any(a=>a==null||!Name(a.Id)||!Address(a.Resource)||!Name(a.Version,128)||
                    !Enum.TryParse<ResourceKind>(a.Kind,out _)||double.IsNaN(a.Seconds)||a.Seconds<=0||a.Seconds>300))
                return;
            if(wire.Kind=="skin-clear")
            {
                if(remoteSkins.TryGetValue(packet.PlayerId,out var prior)&&prior.Kind==wire.ScopeKind)remoteSkins.Remove(packet.PlayerId);
                signals?.RefreshBindings(MediaRefresh.Roles);
                return;
            }
            if(wire.Kind=="skin")
            {
                if(wire.Slot!=PresentationSlot.RoleSkin||!Subject(wire.Career)||wire.Career=="*"||wire.Candidates.Length==0)return;
                if(wire.ScopeKind is not (ScopeKind.Battle or ScopeKind.Adventure))return;
                remoteSkins[packet.PlayerId]=new RemoteSkin{Kind=wire.ScopeKind,Room=wire.Room,Generation=wire.Generation,Career=wire.Career,Candidates=wire.Candidates};
                signals?.RefreshBindings(MediaRefresh.Roles);
                return;
            }
            if(wire.Kind!="trigger"||wire.Slot is not (PresentationSlot.SkillScene or PresentationSlot.MealScene or
                PresentationSlot.LowHealthScene or PresentationSlot.CardSound or PresentationSlot.Voice or PresentationSlot.CardScene))return;
            if(!Subject(wire.Subject)||!Name(wire.Operation)||!Name(wire.Step)||wire.Candidates.Length==0)return;
            var targetScope=ResolveIncomingScope(wire.ScopeKind);
            if(targetScope is not ScopeRef scope||!scopes.IsLive(scope))return;
            if(!CurrentSignal(scope,wire.Slot,wire.Battle))return;
            if(wire.Slot==PresentationSlot.CardScene&&signals?.AcceptsCardScene(scope)==false)return;
            if(wire.ScopeKind==ScopeKind.Battle&&!string.IsNullOrEmpty(wire.Career)&&
                knownMemberCareers.TryGetValue(packet.PlayerId,out var liveCareer)&&liveCareer!=wire.Career)
            {
                RemoteFallbackObserved?.Invoke(packet.PlayerId,"character-changed");
                Diag.For(log,"presentation.share-skipped")?.Write(("sender",packet.PlayerId),("slot",wire.Slot),("reason","character-changed"));
                return;
            }
            var verified=VerifyRemoteCandidates(scope,wire.Slot,wire.Subject,wire.Candidates);
            if(verified.Length==0)
            {
                RemoteFallbackObserved?.Invoke(packet.PlayerId,"sync-or-source-unavailable");
                Diag.For(log,"presentation.share-skipped")?.Write(("sender",packet.PlayerId),("slot",wire.Slot),("reason","sync-or-source-unavailable"));
                return;
            }
            string dedup=Key(scope.InstanceId,packet.PlayerId,wire.Slot.ToString(),wire.Operation,wire.Step);
            if(!seenRemoteTriggers.Add(dedup))return;
            string remoteOp="remote/"+packet.PlayerId+"/"+wire.Operation;
            if(remoteOp.Length>200)remoteOp="remote/"+Key(packet.PlayerId,wire.Operation);
            var req=new PresentationRequest(scope,wire.Slot,wire.Subject,remoteOp,wire.Step);
            string jobId=Key(scope.InstanceId,owner.LocalPlayer.Id,"Core/RemoteShare",req.Operation,req.Step,room.RoomId+"/"+room.Generation);
            if(jobs.ContainsKey(jobId))return;
            var job=new Playback(jobId,"Core/RemoteShare",req,verified,Signature(req)){Player=owner.LocalPlayer.Id,Deadline=After(12),Order=++nextPlayback,
                AutomaticCardScene=wire.Slot==PresentationSlot.CardScene,Room=room.RoomId,RoomGeneration=room.Generation};
            job.Members.Add(job.Player);
            jobs[jobId]=job;Trace(job,"admitted");
            Preflight(job);dirty=true;
        }
        private void Tick()
        {
            if(closed)return;
            foreach(var j in jobs.Values.Where(j=>!Terminal(j.Status)).ToArray())
            {
                if(!Local(j)){Stop(j,"本机玩家或原作用域已更换。");continue;}
                if(!SkipExpiredCardScene(j))Monitor(j);
            }
            signals?.Tick();ContinueStories();ContinueRouteStories();foreach(var watch in watchers.ToArray())watch.Update();
            if(recentChanged.Count>0)
            {
                var pending=recentWatchers.Where(w=>recentChanged.Contains(w.Scope)).ToArray();recentChanged.Clear();
                foreach(var watch in pending)watch.Notify();
            }
            if(dirty){dirty=false;network.ProjectionsChanged();}
        }
    }
}
