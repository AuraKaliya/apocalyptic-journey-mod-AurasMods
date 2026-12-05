using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class NativeModes
    {
        private static bool LegacyMatches(SaveInfo? save,ExpeditionLegacySource? old)
        {
            if(old==null||save?.GameVars==null)return false;
            var fields=save.GameVars;
            return fields.TryGetValue(old.Prefix+"Mode",out var enabled)&&enabled=="1"&&
                fields.TryGetValue(old.Prefix+"RunId",out var original)&&!string.IsNullOrWhiteSpace(original);
        }

        private static string? LegacyMode(SaveInfo? save)
        {
            if(save?.GameVars==null||current==null||!save.GameVars.Any(p=>p.Value=="1"&&p.Key.EndsWith("Mode",StringComparison.Ordinal)))return null;
            var registered=current.World.ListHost();if(!registered.IsSuccess)return null;
            var matches=registered.Value.Where(m=>m.Expedition?.Legacy is ExpeditionLegacySource old&&
                (save.modeType=="Normal"||save.modeType==old.HistoricalMode||save.modeType==m.ModeId)&&LegacyMatches(save,old)).Select(m=>m.ModeId).Distinct().ToArray();
            return matches.Length==1?matches[0]:null;
        }

        private static int SavedCursor(Dice dice)
        {
            if(dice==null)throw new InvalidOperationException("原楼层节点缺少已保存的随机游标。");
            var raw=JObject.FromObject(dice);
            return (int?)raw["_cursor"]?["val"]??throw new InvalidOperationException("无法识别旧版节点的骰子状态。");
        }
        private ExpeditionFloor? ImportLegacyFloor(SaveInfo save,ModePlan plan)
        {
            var old=plan.Expedition!.Legacy!;
            var fields=save.GameVars;string Read(string suffix)=>fields.TryGetValue(old.Prefix+suffix,out var value)?value:"";
            if(Read("RunVersion")!="1"||!int.TryParse(Read("Floor"),out var floor)||floor<1||Read("RunEnded")=="1"||Read("RunPhase")=="Ended")
                throw new InvalidOperationException("旧模式存档的楼层、版本或活动状态无法核实。");
            string run=Read("RunId"),phase=Read("RunPhase");
            if(phase=="Evacuating")
                throw new InvalidOperationException("旧撤离必须先取得同次结算成员与原始奖励凭据。");
            string raw=Read("FloorPlan");
            if(string.IsNullOrWhiteSpace(raw))
            {
                if(floor!=1||save.Level!=0||Read("GeneratedFloor")!="0"||phase!="Intro")
                    throw new InvalidOperationException("旧楼层已有进度但未找到对应的原地图计划。");
                return null;
            }
            var original=JObject.Parse(raw);
            if((int?)original["Floor"]!=floor||original["Slots"] is not JArray slots||slots.Count!=2||
                save.mapTree?.DefaultNode?.Count<2||save.mapTree?.SelectNode?.Count!=8||save.mapTree?.treedice==null||save.LastNode==null)
                throw new InvalidOperationException("旧楼层的固定槽、八张候选或当前位置无法核实。");
            ExpeditionSlot FromNode(MapTree.Node node)=>new ExpeditionSlot{Data=new Dictionary<string,string>(node.data,StringComparer.Ordinal),Cursor=SavedCursor(node.NodeDice)};
            ExpeditionSlot At(int position)
            {
                var item=slots.OfType<JObject>().Single(j=>(int?)j["VisualSlot"]==position);
                var row=item["Data"]?.ToObject<Dictionary<string,string>>()??throw new InvalidOperationException("旧地图缺少对应的原槽数据。");
                if(!row.TryGetValue("Id",out var id)||!row.TryGetValue("NodeId",out var content))
                    throw new InvalidOperationException("旧地图的固定目标不可定位。");
                var node=position==5?save.mapTree.DefaultNode[1]:save.mapTree.root?.GetChild(0);
                if(node?.data!=null&&node.data.TryGetValue("Id",out var map)&&map==id&&node.data.TryGetValue("NodeId",out var target)&&target==content)
                    return FromNode(node);
                // First-generation slot plans retain data; ToNode uses this exact native tree stream for the initial slot.
                return new ExpeditionSlot{Data=row,Cursor=SavedCursor(save.mapTree.treedice)};
            }
            var copied=new ExpeditionFloor{Save=World.CurrentSave,Mode=plan.ModeId,Run=run,Floor=floor,Rules=plan.Revision.Value,
                Start=At(0),Boss=At(5),Rest=FromNode(save.mapTree.DefaultNode[0]),Offers=save.mapTree.SelectNode.Select(FromNode).ToArray()};
            if(!copied.Valid(plan.ModeId,World.CurrentSave))throw new InvalidOperationException("旧节点格式不能转换为当前循环地图。");
            string value=JsonConvert.SerializeObject(copied,Formatting.None);
            WriteModeColumn(save,ExpeditionKey,value);cachedFloorText=value;cachedFloor=copied;World.PublishFinale();
            World.Log("event=mode.expedition-import run="+run+" floor="+floor+" node="+save.Level+" preserved=true");
            return copied;
        }

        private bool RestoreLegacyEvacuation(SaveInfo save,ModePlan plan)
        {
            var old=plan.Expedition?.Legacy;
            if(old==null||!LegacyMatches(save,old)||!save.GameVars.TryGetValue(old.Prefix+"RunPhase",out var phase)||phase!="Evacuating")return false;
            string Get(string key)=>save.GameVars.TryGetValue(key,out var val)?val:"";
            string run=Get(old.Prefix+"RunId"),ticket=Get(old.SettlementPrefix+"Token");
            if(!ticket.StartsWith(run+":evacuation:",StringComparison.Ordinal)||!Guid.TryParseExact(ticket.Substring((run+":evacuation:").Length),"N",out _)||
                Get(old.SettlementPrefix+"Reason")!="Evacuation"||!int.TryParse(Get(old.SettlementPrefix+"Floor"),out var floor)||floor<1||
                !int.TryParse(Get(old.SettlementPrefix+"Depth"),out var depth)||depth<0||Get(old.Prefix+"RunEnded")=="1"||
                string.Equals(Get(Claimed),"True",StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("旧撤离凭据或原生奖励领取状态需要核对。");
            long level=(long)depth-(long)(floor-1)*6;if(level<0||level>6)throw new InvalidOperationException("旧撤离的楼层深度无法核实。");
            var members=World.VerifiedFinaleMembers();
            if(members.Length==0||!members.SequenceEqual(save.roleTable.Keys.OrderBy(id=>id,StringComparer.Ordinal)))
                throw new InvalidOperationException("旧撤离没有分玩家的操作单，请使用原存档成员恢复该次结算。");
            var state=new FinalePhase{Mode=plan.ModeId,Run=World.CurrentSave,Ending="Evacuation",Stage="Settlement",Depth=depth,Floor=floor,Node=(int)level,
                Source=Stamp(plan),Operation=AtomicFileStore.Key(World.CurrentSave+"\n"+plan.ModeId+"\nEvacuation"),Members=members.ToList()};
            PersistFinale(state);return true;
        }
    }
}
