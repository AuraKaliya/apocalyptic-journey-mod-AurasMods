using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Aura.Core.Adventure.Wallets;
using Data.Save;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class AdventureModeService
{
    internal sealed class StorySession
    {
        public string Save="", Mode="", Player="", Preparation="", First="", Last="", Source="", Operation="", Outcome="";
        public bool Finished => Outcome=="Seen" || Outcome=="LegacySeen" || Outcome=="Unavailable";
        internal string Key => "Aura.OpeningStory/1/"+OpeningOrder.Hash(new[]{Mode,Player});
        internal string Identity() => OpeningOrder.Hash(new[]{Save,Mode,Player,Preparation,First,Last,Source});
    }
    private sealed class StoryProjection
    {
        public string Room=""; public long Generation; public bool AllFinished; public StorySession? Own;
    }
    private sealed class StoryResponse
    {
        public string Operation="", Outcome="", Challenge="";
    }
    private StoryProjection? projectedStory;
    private StoryResponse? answeredStory;
    private NetworkTicket? storyTicket;
    private DateTime retryStory;
    private readonly Dictionary<string,string?> verifiedStories = new Dictionary<string,string?>(StringComparer.Ordinal);

    private StorySession? ReadStory(ModePlan plan,string member)
    {
        if(IsRemote) return projectedStory?.Own is StorySession own && own.Player==member && own.Mode==plan.ModeId && own.Save==Save ? own : null;
        var save=GameSaveManager.GetNowSave();if(save?.GameVars==null)return null;
        string key="Aura.OpeningStory/1/"+OpeningOrder.Hash(new[]{plan.ModeId,member});
        save.GameVars.TryGetValue(key,out var text);
        string cacheKey = Save + "/" + key;
        if(!verifiedStories.TryGetValue(cacheKey,out var verified) || text!=verified)
        {
            // Either a new session or a native save replaced the in-memory value.
            text=(string?)WalletNative.ReadAdventure(save).Data["GameVars"]?[key];
            if(text==null)save.GameVars.Remove(key);
            else save.GameVars[key]=text;
            verifiedStories[cacheKey]=text;
        }
        if(text==null)return null;
        var s=JsonConvert.DeserializeObject<StorySession>(text);
        if(s==null || s.Save!=Save || s.Mode!=plan.ModeId || s.Player!=member || s.Key!=key || s.Operation!=s.Identity() ||
            s.Outcome!="Showing" && !s.Finished)
            throw new InvalidOperationException("原玩家的整备剧情记录无法核对。");
        return s;
    }

    private void SaveStory(StorySession s)
    {
        var save=GameSaveManager.GetNowSave();
        if(!host.IsAuthority || save?.GameVars==null || s.Save!=Save || save.roleTable?.ContainsKey(s.Player)!=true)
            throw new InvalidOperationException("当前房主无法写入原玩家的剧情记录。");
        string text=JsonConvert.SerializeObject(s);
        bool had=save.GameVars.TryGetValue(s.Key,out var old);
        string cacheKey=Save+"/"+s.Key;
        verifiedStories.Remove(cacheKey);
        try
        {
            save.GameVars[s.Key]=text;
            NativeAdventureSave.Write(save);
            if((string?)WalletNative.ReadAdventure(save).Data["GameVars"]?[s.Key]!=text)
                throw new InvalidOperationException("整备剧情的原存档尚未证实本次结果。");
            verifiedStories[cacheKey]=text;
        }
        catch
        {
            if(had)save.GameVars[s.Key]=old;else save.GameVars.Remove(s.Key);
            throw;
        }
        Diag.For(Log, "mode.opening-story")?.Write(("player", s.Player), ("operation", s.Operation), ("outcome", s.Outcome));
        transport?.ProjectionsChanged();
    }

    private static readonly System.Reflection.MethodInfo PrepareOpeningChoice=HarmonyLib.AccessTools.Method(typeof(ScriptExecutor),"PreCompileScripts");
    private static string Fingerprint(IDictionary<string,string> row) => JsonConvert.SerializeObject(
        row.OrderBy(pair=>pair.Key,StringComparer.Ordinal).Select(pair=>new[]{pair.Key,pair.Value}));
    internal static bool MatchesOpeningBody(DataConfig body,string id,bool last)
    {
        var config=GameConfigManager.Instance;
        var row=config?.GetTable(DataType.Dialogue)?.GetOneById(id);
        if(body.Type!=DataType.Dialogue || row==null || !config!.DataConfigCache.TryGetValue(id,out var cached) ||
            cached.Type!=DataType.Dialogue || Fingerprint(body.data)!=Fingerprint(row) || Fingerprint(cached.data)!=Fingerprint(row))return false;
        return !last || body.scriptExecutor.ScriptDict.TryGetValue("ChoiceScript1",out var actual) &&
            cached.scriptExecutor.ScriptDict.TryGetValue("ChoiceScript1",out var expected) && actual!=null && actual.Equals(expected);
    }

    private static string StorySource(OpeningStory story)
    {
        var manager=GameConfigManager.Instance;
        var table=manager?.GetTable(DataType.Dialogue);
        if(table?.dataDic==null || table.dataDic.Count==0)
            throw new InvalidOperationException("等待原生对话表装载。");
        var pages=EndingDefinition.Pages(story.Pages) ?? throw new InvalidOperationException("剧情页码无效。");
        var content=new List<object>();
        foreach(string id in pages)
        {
            var row=table.GetOneById(id);
            if(row==null || !row.TryGetValue("Id",out var actual) || actual!=id)return "";
            bool last=id==story.Pages.Last;
            if(!row.TryGetValue("ChoiceCount",out var count) || !int.TryParse(count,out int choices) || choices!=(last?1:0))return "";
            if(new[]{"BaseScript","EndScript","EventName"}.Any(key=>row.TryGetValue(key,out var value) && !string.IsNullOrEmpty(value)))return "";
            foreach(var field in row.Where(pair=>pair.Key.StartsWith("ChoiceScript",StringComparison.Ordinal)))
                if(!(last && field.Key=="ChoiceScript1") && !string.IsNullOrEmpty(field.Value))return "";
            if(last && (!row.TryGetValue("ChoiceScript1",out var action) ||
                action?.Trim()!="CS.Aura.Core.Adventure.Modes.ChapterScripts.FinishOpening(self);"))return "";
            if(!manager!.DataConfigCache.TryGetValue(id,out var cached))
            {
                if(manager.current<manager.totalCount)throw new InvalidOperationException("等待原生开场对话缓存。");
                return "";
            }
            if(cached.isCompiling)throw new InvalidOperationException("原生开场对话脚本仍在编译。");
            string pageSource=Fingerprint(row);
            if(cached.Type!=DataType.Dialogue || Fingerprint(cached.data)!=pageSource)return "";
            if(last && !cached.scriptExecutor.ScriptDict.ContainsKey("ChoiceScript1"))
            {
                // The native executor compiles a missing named script on first use.
                try { PrepareOpeningChoice.Invoke(cached.scriptExecutor,new object?[]{"ChoiceScript1",null}); }
                catch { return ""; }
                if(!cached.scriptExecutor.ScriptDict.TryGetValue("ChoiceScript1",out var callback) || callback==null)return "";
            }
            content.Add(new[]{id,pageSource});
        }
        return OpeningOrder.Hash(content);
    }

    private void FreezeStory(ModePlan plan,string player)
    {
        var spec=plan.Spec.Preparation!.Story!;
        var previous=ReadStory(plan,player);
        if(previous!=null)
        {
            if(!previous.Finished && spec.ContinueIfUnavailable && StorySource(spec)!=previous.Source)
            {
                previous.Outcome="Unavailable";
                SaveStory(previous);
                ReportOpening("开场对话原件已缺失或变更，依模式声明跳过。");
            }
            return;
        }
        var role=HostRole(player);var save=GameSaveManager.GetNowSave();
        if(role==null || role.Id!=player || !role.IsStarted || save?.roleTable?.ContainsKey(player)!=true)return;
        string source=StorySource(spec);
        if(source.Length==0 && !spec.ContinueIfUnavailable)throw new InvalidOperationException("原整备剧情缺页，正在等待已声明的原件。");
        bool legacy=false;
        if(spec.LegacySeen!=null)
        {
            if(role.SpecialVarMap.TryGetValue(spec.LegacySeen,out var own))legacy=own=="1";
            else if(save.roleTable.Count==1 && Members().SequenceEqual(new[]{player}))
                legacy=save.GameVars.TryGetValue(spec.LegacySeen,out var old) && old=="1";
        }
        var s=new StorySession{Save=Save,Mode=plan.ModeId,Player=player,Preparation=OriginalOrder(plan.ModeId,player)?.Signature??"inherited",
            First=spec.Pages.First,Last=spec.Pages.Last,Source=source,Outcome=legacy?"LegacySeen":source.Length==0?"Unavailable":"Showing"};
        s.Operation=s.Identity();SaveStory(s);
    }

    private bool StoryGroupReady(ModePlan plan)
    {
        if(plan.Spec.Preparation?.Story==null || !FirstMap)return true;
        var room=transport?.CurrentMembership;
        if(IsRemote)return projectedStory?.Own?.Save==Save && projectedStory.Own.Mode==plan.ModeId && projectedStory.Own.Player==LocalMember &&
            projectedStory.Room==room?.RoomId && projectedStory.Generation==room.Generation && projectedStory.AllFinished;
        var members=Members();return members.Length>0 && members.All(m=>ReadStory(plan,m)?.Finished==true);
    }
    private void ProjectOpeningStory(ModePlan plan,ScopeRef scope,string member,IDictionary<string,string> data)
    {
        if(plan.Spec.Preparation?.Story==null || !FirstMap || IsRemote || !Members().Contains(member))return;
        var room=transport!.CurrentMembership;var s=ReadStory(plan,member);
        if(s!=null)data["story"]=JsonConvert.SerializeObject(new StoryProjection{Room=room.RoomId,Generation=room.Generation,Own=s,AllFinished=StoryGroupReady(plan)});
    }
    private void ReceiveOpeningStory(ScopeRef scope)
    {
        projectedStory=null;
        if(!openingParts.TryGetValue("story",out var value))return;
        var p=JsonConvert.DeserializeObject<StoryProjection>(value);var room=transport!.CurrentMembership;
        var s=p?.Own;
        if(p!=null && s!=null && scope.Equals(ActiveScope) && p.Room==room.RoomId && p.Generation==room.Generation &&
            s.Save==Save && s.Mode==OpeningMode(scope)?.ModeId && s.Player==LocalMember && s.Operation==s.Identity())projectedStory=p;
    }

    private string StoryChallenge(StorySession s)
    {
        var room=transport!.CurrentMembership;
        return OpeningOrder.Hash(new object[]{s.Operation,s.Player,room.RoomId,room.Generation});
    }
    private Result<Unit> AcceptStory(ScopeRef scope,string player,StoryResponse answer,bool write)
    {
        var plan=OpeningMode(scope);var spec=plan?.Spec.Preparation?.Story;
        if(!host.IsAuthority || spec==null || !FirstMap || !Members().Contains(player) || !PreparationReady(true,out _))
            return No(CoreErrorCode.ScopeClosed,"原房间、本人整备或剧情已结束。");
        var s=ReadStory(plan!,player);
        if(s==null || answer==null || s.Operation!=answer.Operation || StoryChallenge(s)!=answer.Challenge ||
            answer.Outcome!="Seen" && !(spec.ContinueIfUnavailable && answer.Outcome=="Unavailable"))
            return No(CoreErrorCode.NotAuthorized,"剧情回执与原页或原玩家不一致。");
        if(s.Finished)return s.Outcome==answer.Outcome?Ok():No(CoreErrorCode.Conflict,"原玩家已有另一项剧情结果。");
        if(answer.Outcome=="Seen" && StorySource(spec)!=s.Source)
            return No(CoreErrorCode.Conflict,"原整备剧情页已更新，无法按旧版登记已读。");
        if(write){s.Outcome=answer.Outcome;SaveStory(s);}
        return Ok();
    }
    private void AttachOpeningStory(INetworkActionApi channel)
    {
        var action=channel.RegisterNetworkAction<StoryResponse>(new NetworkActionSpec("FinishOpeningStory",1,ScopeKind.Adventure,
            NetworkInitiator.RoomMember,"Mode.OriginalOpeningStory.v1","Mode.StoreOpeningStory.v1"),
            c=>AcceptStory(c.Scope,c.Player.Id,c.Payload,false),(stage,c)=>
            {
                var result=operations.StageNativeStep(netOwner!,stage,"opening-story/"+c.Payload.Operation,
                    ()=>AcceptStory(c.Scope,c.Player.Id,c.Payload,false),()=>{
                        var stored=AcceptStory(c.Scope,c.Player.Id,c.Payload,true);
                        if(!stored.IsSuccess)throw new InvalidOperationException(stored.Error.Message);
                    });
                return result.IsSuccess?NetworkCommandWire.TextReceipt(c.Payload.Operation):Result<string>.Failure(result.Error);
            });
        if(!action.IsSuccess)throw new InvalidOperationException(action.Error.Message);
    }

    internal bool OpeningStoryStillOriginal(StorySession s,string challenge)
    {
        try
        {
            var plan=OpeningMode(ActiveScope);
            var spec=plan?.Spec.Preparation?.Story;
            if(spec==null || !FirstMap || s.Player!=LocalMember || RoleTable.Instance?.Id!=s.Player)return false;
            var current=ReadStory(plan!,LocalMember);
            return current?.Operation==s.Operation && current.Outcome=="Showing" &&
                StoryChallenge(s)==challenge && StorySource(spec)==s.Source;
        }
        catch(Exception error){ReportOpening(error.GetBaseException().Message);return false;}
    }
    internal bool ReplyToOpeningStory(StorySession s,string challenge,string outcome)
    {
        var scope=ActiveScope;var plan=OpeningMode(scope);
        if(plan==null || !FirstMap || ReadStory(plan,LocalMember)?.Operation!=s.Operation || challenge!=StoryChallenge(s))return false;
        if(outcome=="Seen" && !OpeningStoryStillOriginal(s,challenge))return false;
        var reply=new StoryResponse{Operation=s.Operation,Outcome=outcome,Challenge=challenge};
        if(!IsRemote)return AcceptStory(scope,LocalMember,reply,true).IsSuccess;
        answeredStory=reply;SubmitStoryResponse(scope);return true;
    }
    private void SubmitStoryResponse(ScopeRef scope)
    {
        var reply=answeredStory;
        if(reply==null || openingActions==null || DateTime.UtcNow<retryStory)return;
        retryStory=DateTime.UtcNow.AddSeconds(1);
        if(storyTicket!=null)
        {
            var status=openingActions.GetNetworkResult(storyTicket);
            if(status.IsSuccess && (status.Value.Status==OperationStatus.Accepted || status.Value.Status==OperationStatus.Committed))return;
            storyTicket=null;
        }
        var order=openingActions.SubmitNetworkAction(new NetworkActionRequest<StoryResponse>("Core/FinishOpeningStory",1,scope,
            "story/"+reply.Challenge+"/"+Guid.NewGuid().ToString("N"),reply));
        if(order.IsSuccess)storyTicket=order.Value;
        else ReportOpening(order.Error.Message);
    }

    private void PollOpeningStory(ScopeRef scope,ModePlan plan)
    {
        var spec=plan.Spec.Preparation?.Story;
        if(spec==null || !PreparationReady(true,out _))return;
        if(host.IsAuthority)foreach(var member in Members())FreezeStory(plan,member);
        var s=ReadStory(plan,LocalMember);
        if(s==null)return;
        string challenge=StoryChallenge(s);
        if(answeredStory!=null && (s.Finished || answeredStory.Challenge!=challenge))
        {answeredStory=null;storyTicket=null;retryStory=DateTime.MinValue;}
        if(s.Finished){native?.ReleaseOpeningStoryPage();return;}
        var local=StorySource(spec);
        if(local!=s.Source)
        {
            native?.ReleaseOpeningStoryPage();
            if(answeredStory?.Outcome=="Seen"){answeredStory=null;storyTicket=null;retryStory=DateTime.MinValue;}
            if(spec.ContinueIfUnavailable)
            {
                ReportOpening("本机缺少本次开场对话的原版本，已按模式声明跳过。");
                if(answeredStory!=null)SubmitStoryResponse(scope);else ReplyToOpeningStory(s,challenge,"Unavailable");
            }
            else ReportOpening("本机与已开始的开局剧情版本不同，等待原版本。");
            return;
        }
        if(answeredStory!=null){SubmitStoryResponse(scope);return;}
        if(openingPanel?.CanShowStory==false)return;
        openingPanel?.YieldToStory();native?.ShowOpeningStory(s,challenge,spec.Pages);
    }
    private void ClearOpeningStory()
    {native?.ReleaseOpeningStoryPage();verifiedStories.Clear();projectedStory=null;answeredStory=null;storyTicket=null;retryStory=DateTime.MinValue;}
}
