using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using HarmonyLib;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    // These are the complete career programs in game build 25641160. Each initializes this
    // slot unconditionally and has exactly one writer during play, its original StartRound.
    private static string? VerifiedClockCard(string careerId)
    {
        var career = GameConfigManager.Instance.AllowedRow(DataType.Career,careerId);
        if (career == null || !career.TryGetValue("Id", out var id) || !career.TryGetValue("SkillScript", out var program)) return null;
        var (card, digest) = id switch
        {
            "career_5" => ("careercard_5", "5211f4109a6f9176aaa2250131e87f9bfe9475da1f6d0bb55d7c522ef7cf27c4"),
            "career_8" => ("careercard_10", "c6e58caed303008798c77a75e5e075fae2b2535118b202c51eef66b8f418c1ca"),
            "career_11" => ("careercard_15", "a063281b2b5c19034eaecaf24edb300f91ee905fae17297b9afca45564825b9d"),
            _ => ("", "")
        };
        if (card.Length == 0 || !new[] { "Skill1", "Skill2" }.Any(slot =>
            career.TryGetValue(slot, out var value) && HostContentAccess.SkillId(value) == card)) return null;
        return Aura.Foundation.Storage.AtomicFileStore.Key(program.Replace("\r\n", "\n").Trim()) == digest ? card : null;
    }

    private static bool UsesOriginalRoundClock(string card,IDictionary<string,string> fields)
    {
        var phases=fields.Where(p=>p.Key.EndsWith("Script",StringComparison.Ordinal)&&!string.IsNullOrWhiteSpace(p.Value)).ToArray();
        if(!phases.Any(p=>p.Value.Contains("PlayerInfo.SkillTime",StringComparison.Ordinal)))return false;
        foreach(var phase in phases)
        {
            if(phase.Key is not ("InitScript" or "UseScript" or "DrawScript" or "DropScript"))return false;
            // A deferred delegate could run after the body or replayed action has expired.
            if(phase.Value.Contains("=>",StringComparison.Ordinal))return false;
            var code=ScriptLexemes.Matches(phase.Value).Cast<Match>().Where(t=>!t.Groups["comment"].Success&&!t.Groups["space"].Success)
                .Select(t=>t.Value).ToArray();
            for(int k=0;k<code.Length;k++)
            {
                if(code[k]!="PlayerInfo")continue;
                if(k+4>=code.Length||code[k+1]!="."||code[k+2]!="SkillTime")return false;
                int index=k+3;
                if(code[index]=="!="&&code[index+1]=="null" || code[index]=="=="&&code[index+1]=="null")continue;
                if(code[index]=="."&&index+2<code.Length&&code[index+1] is "ContainsKey" or "GetValueOrDefault"&&code[index+2]=="(")index+=3;
                else if(code[index]=="[")index++;
                else return false;
                if(index>=code.Length)return false;
                if(code[index]!="\""+card+"\"" && (index+2>=code.Length||code[index]!="DataId"||code[index+1]!="."||code[index+2]!=card))return false;
                int end=index+(code[index]=="DataId"?3:1);
                if(end>=code.Length||code[end] is not ("]" or ")" or ","))return false;
            }
            var source=phase.Value.Replace("PlayerInfo.SkillTime","Vars");
            if(!ActorScript(source))return false;
        }
        return NativeCompanions.BindClockSites(card,phases);
    }

    internal static Dictionary<string,int> ScriptSkillClock(ScriptExecutor executor)
    {
        var frame=roleProgram;
        if(frame==null || !ReferenceEquals(frame.Executor,executor))return ScriptExecutor.PlayerInfo.SkillTime;
        if(!frame.Live()||frame.Card?.UsesClock!=true||!ReferenceEquals(frame.Card.Config?.scriptExecutor,executor))
            throw new InvalidOperationException("该原职业计时调用已失去投影身体或实际牌。");
        return frame.Deck.SkillTime;
    }

    internal void TickProjectionClock(Partner body,object batch)
    {
        if(!scopes.IsAuthority || Battle is not {} scope || !LiveNativeRole(body) || !actors.TryGetValue((scope,body.InstanceId),out var actor) ||
            !roleDecks.TryGetValue((scope,actor.Data.Token),out var deck)||deck.SkillTime.Count==0||
            !ReferenceEquals(deck.Body,body)||ReferenceEquals(deck.LastClockBatch,batch) ||
            actor.Data.FormSlots>0&&(actor.Data.Traits&Aura.Core.Api.Companions.BorrowedTraits.Actions)!=0)return;
        deck.LastClockBatch=batch;
        foreach(string id in deck.SkillTime.Keys.ToArray())if(deck.SkillTime[id]>0)deck.SkillTime[id]--;
        PublishSkillClock(actor,deck);
    }

    private void PublishSkillClock(Actor actor,RoleDeck deck)
    {
        if(deck.SkillTime.Count==0 || actor.Data.RoleSkillClock.Count==deck.SkillTime.Count &&
            deck.SkillTime.All(k=>actor.Data.RoleSkillClock.TryGetValue(k.Key,out int v)&&v==k.Value))return;
        actor.Data.RoleSkillClock=new SortedDictionary<string,int>(deck.SkillTime,StringComparer.Ordinal);
        actor.Data.Sequence++;dirty=true;network?.ProjectionsChanged();
    }
}

internal sealed partial class NativeCompanions
{
    private static readonly MethodInfo ActualClock=AccessTools.PropertyGetter(typeof(ScriptExecutor.PlayerInfo),nameof(ScriptExecutor.PlayerInfo.SkillTime));
    private readonly HashSet<MethodInfo> clockSites=new();

    internal static bool BindClockSites(string card,IEnumerable<KeyValuePair<string,string>> phases)
    {
        var host=active;
        if(host==null || !GameConfigManager.Instance.DataConfigCache.TryGetValue(card,out var source)||source.scriptExecutor is not ScriptExecutor executor)return false;
        foreach(var phase in phases.Where(p=>p.Value.Contains("PlayerInfo.SkillTime",StringComparison.Ordinal)))
        {
            if(!executor.ScriptDict.TryGetValue(phase.Key,out var program))
            {executor.PreCompileScripts(phase.Key);if(!executor.ScriptDict.TryGetValue(phase.Key,out program))return false;}
            if(program is not Action<ScriptExecutor> handler || handler.Target!=null || !handler.Method.IsStatic ||
                handler.Method.Name!="Execute"||handler.Method.DeclaringType?.Name!=card+"_"+phase.Key||
                handler.Method.DeclaringType?.DeclaringType?.FullName!="AllScripts.AllScripts"||handler.Method.Module.Assembly.GetName().Name!="AllScripts")return false;
            if(host.clockSites.Contains(handler.Method))continue;
            host.hooks.Patch(handler.Method,transpiler:new HarmonyMethod(typeof(NativeCompanions),nameof(BindSkillReader)));
            host.clockSites.Add(handler.Method);
        }
        return true;
    }
    private static IEnumerable<CodeInstruction> BindSkillReader(IEnumerable<CodeInstruction> code)
    {
        int count=0;
        var read=AccessTools.Method(typeof(CompanionProjectionService),nameof(CompanionProjectionService.ScriptSkillClock));
        foreach(var original in code)
        {
            if(!original.Calls(ActualClock)){yield return original;continue;}
            count++;
            var invoke=new CodeInstruction(OpCodes.Call,read);
            invoke.blocks.AddRange(original.blocks.Where(b=>b.blockType==ExceptionBlockType.EndExceptionBlock));
            original.blocks.RemoveAll(b=>b.blockType==ExceptionBlockType.EndExceptionBlock);
            original.opcode=OpCodes.Ldarg_0;original.operand=null;
            yield return original;yield return invoke;
        }
        if(count==0)throw new InvalidOperationException("该游戏原方法未读取声明的职业计时器。");
    }
}
