using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Operations;
using Data.Save;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class AdventureModeService
    {
        private static Result<Unit> ValidateExpeditionChoices(ModeExpedition expedition,string provider)
        {
            var v=expedition.Choices;if(v==null)return Ok();
            bool Good(IEnumerable<ExpeditionOption> options,bool hazard)
            {
                var all=options.ToArray();
                return all.Length>=3&&all.Length<=32&&all.All(o=>o!=null&&Id(o.Id)&&!string.IsNullOrWhiteSpace(o.Title)&&o.Title.Length<=240&&
                    o.Effects.Count(e=>e!=null&&(e.Kind==ExpeditionEffect.ChooseRelic||e.Kind==ExpeditionEffect.RemoveCardTag||e.Kind==ExpeditionEffect.EnchantCard))<=1&&
                    o.Effects.Count>=1&&o.Effects.Count<=8&&o.Effects.All(e=>e!=null&&Enum.IsDefined(typeof(ExpeditionEffect),e.Kind)&&
                        e.Amount>=1&&e.Amount<=100000&&e.PressureIfNoTarget>=0&&e.PressureIfNoTarget<=100&&
                        (e.Kind==ExpeditionEffect.GiveGold||e.Kind==ExpeditionEffect.RaiseMaxHealth||e.Amount<=32)&&
                        (e.Definition==null||Id(e.Definition))&&
                        (e.Kind!=ExpeditionEffect.MarkRandomCards&&e.Kind!=ExpeditionEffect.RemoveCardTag&&e.Kind!=ExpeditionEffect.EnchantCard&&e.Kind!=ExpeditionEffect.GivePackCard||!string.IsNullOrEmpty(e.Definition))&&
                        e.Fallbacks.Count<=32&&e.Fallbacks.All(Id)&&
                        (hazard?e.Kind!=ExpeditionEffect.ChooseRelic&&e.Kind!=ExpeditionEffect.RemoveCardTag&&e.Kind!=ExpeditionEffect.EnchantCard:
                            e.Kind!=ExpeditionEffect.RaisePressure&&e.Kind!=ExpeditionEffect.EvolveEnemies&&e.PressureIfNoTarget==0)))&&
                    all.Select(o=>o.Id).Distinct(StringComparer.Ordinal).Count()==all.Length;
            }
            return expedition.Combat!=null&&v.InitialPressure>=1&&v.PressureStep>=1&&v.MaximumRequired>=1&&v.MaximumRequired<=3&&
                v.EndlessPressureMinimum>=1&&v.EndlessPressurePerVictory>=0&&v.FirstMilestone>=1&&
                (v.LegacyPrefix==null||Id(v.LegacyPrefix)&&v.LegacyPrefix.StartsWith(provider+"_",StringComparison.Ordinal))&&
                Good(v.Hazards,true)&&Good(v.Milestones,false)?Ok():No(CoreErrorCode.InvalidInput,"压力分段、原单效果或提供者历史前缀无效。");
        }
    }
    internal sealed partial class NativeModes
    {
        private string? OriginalChoicePrefix(ExpeditionFloor floor)
        {
            var mode=installedPlan?.Expedition;var save=GameSaveManager.GetNowSave();
            return mode?.Legacy!=null&&mode.Choices?.LegacyPrefix!=null&&LegacyMatches(save,mode.Legacy)&&
                save.GameVars[mode.Legacy.Prefix+"RunId"]==floor.Run?mode.Choices.LegacyPrefix:null;
        }
        private (int pressure,int evolution) LegacyChoiceLevels(ExpeditionFloor f,ExpeditionChoices rules)
        {
            var prefix=OriginalChoicePrefix(f);if(prefix==null)return (rules.InitialPressure,0);
            var vars=GameSaveManager.GetNowSave().GameVars;
            int Read(string key,int min)=>!vars.TryGetValue(prefix+key,out var val)?min:int.TryParse(val,out var n)&&n>=min?n:
                throw new FormatException("旧存档的压力或进化数值无法读取。");
            return (Read("GazeLevel",rules.InitialPressure),Read("EvolutionLevel",0));
        }
        private static string HistoricalKey(ExpeditionDecision row)
        {
            if(!row.Hazard)return "milestone:player:"+new string(row.Owner.Select(c=>char.IsLetterOrDigit(c)||c=='_'||c=='-'?c:'_').ToArray())+":floor:"+row.Floor;
            return row.Position<0?"shock:stealth-floor:floor:"+row.Floor:
                "shock:endless-battle:floor:"+row.Floor+":slot:"+row.Position+":node:"+row.Key.Substring(row.Key.IndexOf('.',row.Key.IndexOf('.')+1)+1);
        }
        private bool ImportPendingExpeditionVictory(ExpeditionChoiceBook book,ExpeditionFloor f)
        {
            var prefix=OriginalChoicePrefix(f);
            if(prefix==null)return false;
            var save=GameSaveManager.GetNowSave();
            if(!save.GameVars.TryGetValue(prefix+"PendingShock",out var raw)||string.IsNullOrWhiteSpace(raw))return false;
            var original=JObject.Parse(raw);
            if(original["Floor"]?.Type!=JTokenType.Integer||(int?)original["Floor"]<1)throw new FormatException("旧震荡原单缺少楼层。");
            int floor=(int)original["Floor"]!;
            if(floor>f.Floor)throw new FormatException("旧震荡所属楼层尚未到达。");
            string trigger=(string?)original["Trigger"]??"",key=(string?)original["Key"]??"";
            if(LegacyDecisionSettled(prefix,key,false))return false;
            if(trigger=="stealth-floor"&&floor<installedPlan!.Expedition!.EndlessFloor&&key=="shock:stealth-floor:floor:"+floor)
            {
                if(floor==f.Floor)return false;
                var historical=OriginalLegacyDecision(f,original,floor);
                return AddDecision(book,historical,"floor","",true);
            }
            string node=(string?)original["NodeId"]??"";
            string head="shock:endless-battle:floor:"+floor+":slot:",tail=":node:"+node;
            if(trigger!="endless-battle"||floor<installedPlan!.Expedition!.EndlessFloor||node.Length==0||
                !key.StartsWith(head,StringComparison.Ordinal)||!key.EndsWith(tail,StringComparison.Ordinal)||key.Length<=head.Length+tail.Length||
                !int.TryParse(key.Substring(head.Length,key.Length-head.Length-tail.Length),out int slot)||slot<0||slot>5||
                key!=head+slot+tail)throw new FormatException("旧胜利震荡的节点槽或原单身份损坏。");
            string suffix="victory."+slot+"."+node;
            if(book.Rows.Values.Any(d=>d.Floor==floor&&d.Hazard&&d.Key==suffix))return false;
            if(original["NativeLevel"]?.Type!=JTokenType.Integer||((int?)original["NativeLevel"]!=slot&&(int?)original["NativeLevel"]!=slot+1))
                throw new FormatException("旧胜利震荡与本楼的原生战斗节点不同，原记录已保留。");
            if(floor==f.Floor)
            {
                var slots=slot==0?new[]{f.Start}:slot==5?new[]{f.Boss}:f.Offers;
                if(!slots.Any(s=>s.Destination==node&&s.Data["Type"]=="Fight"))
                    throw new FormatException("旧战斗缺少本层对应的原生节点。");
            }
            else if(slot!=5||floor!=f.Floor-1||((string?)original["NodeKind"]!="EndlessBoss"&&(string?)original["NodeKind"]!="Boss")||
                string.IsNullOrWhiteSpace((string?)original["Source"])||Singleton<GameConfigManager>.Instance?.GetTable(DataType.Level)?.GetOneById(node)==null)
                throw new FormatException("旧楼层仍有待结算胜利，原结算与上层首领节点不足以互证，请保留原存档。");
            return AddDecision(book,OriginalLegacyDecision(f,original,floor),suffix,"",true,slot);
        }
        private static ExpeditionFloor OriginalLegacyDecision(ExpeditionFloor f,JObject source,int floor)
        {
            if(source["GazeLevelAtEnqueue"]?.Type!=JTokenType.Integer||(int?)source["GazeLevelAtEnqueue"]<1)
                throw new FormatException("旧震荡缺少受理时的注视等级，等待原件。");
            return new ExpeditionFloor{Save=f.Save,Mode=f.Mode,Run=f.Run,Floor=floor,Rules=f.Rules,Pressure=(int)source["GazeLevelAtEnqueue"]!};
        }
        private bool AlreadySettledLegacy(ExpeditionFloor f,ExpeditionDecision row)
        {
            var prefix=OriginalChoicePrefix(f);if(prefix==null)return false;
            return LegacyDecisionSettled(prefix,HistoricalKey(row),!row.Hazard);
        }
        private static bool LegacyDecisionSettled(string prefix,string key,bool milestone)
        {
            var vars=GameSaveManager.GetNowSave().GameVars;
            if(!vars.TryGetValue(prefix+"Ledger",out var json)||string.IsNullOrWhiteSpace(json))return false;
            if(JObject.Parse(json)["Entries"] is not JArray entries||entries.Any(v=>v.Type!=JTokenType.String))
                throw new FormatException("旧压力领取账缺少可读的原件。");
            return entries.Values<string>().Any(e=>e==key||milestone&&e?.StartsWith(key+":result:",StringComparison.Ordinal)==true);
        }
        private void ImportExpeditionOffers(ExpeditionFloor f,ExpeditionDecision row)
        {
            var prefix=OriginalChoicePrefix(f);if(prefix==null)return;
            string member=row.Hazard?World.LocalMember:row.Owner;
            var vars=GameSaveManager.GetNowSave().GameVars;
            string field=prefix+"ChoicesV1:"+(row.Hazard?"shock":"milestone")+":"+member;
            if(!vars.TryGetValue(field,out var raw)||string.IsNullOrWhiteSpace(raw))return;
            var state=JObject.Parse(raw);
            if((string?)state["Key"]!=HistoricalKey(row))return;
            row.AwaitingPackOffer=false;
            row.Offers=state["Offers"]?.ToObject<string[]>()??Array.Empty<string>();
            row.Refreshed=state["Refreshed"]?.ToObject<bool[]>()??Array.Empty<bool>();
            row.Picks=state["Selected"]?.ToObject<List<string>>()??new List<string>();
            if((int?)state["Version"]!=1||!row.Valid(row.Run,row.Save,row.Mode))
                throw new FormatException("旧选择的三个候选、刷新次数或已选项目损坏，等待原件。");
        }
    }
}
