using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Modes
{
    internal sealed class ExpeditionEncounter
    {
        public string Run="",Destination="",Map="";
        public int Floor,Position,Pressure=1,Evolution;
        public bool Boss,Elite;
        public double HealthScale=1,AttackScale=1;
        public bool HasRewards;
        public int Cards,Blessings;
        public ExpeditionEnemyTerms? EnemyTerms;
        public int[][] Rarities=Array.Empty<int[]>();
        internal bool Valid(string run,int floor)=>Run==run&&Floor==floor&&Position>=0&&Position<6&&Boss==(Position==5)&&
            !string.IsNullOrWhiteSpace(Destination)&&!string.IsNullOrWhiteSpace(Map)&&Pressure>0&&Evolution>=0&&
            HealthScale>=0&&!double.IsInfinity(HealthScale)&&AttackScale>=0&&!double.IsInfinity(AttackScale)&&
            (EnemyTerms==null||EnemyTerms.Valid())&&Cards>=0&&Cards<=32&&Blessings>=0&&Blessings<=16&&Rarities!=null&&Rarities.Length<=16&&
            Rarities.All(group=>group!=null&&group.Length>0&&group.All(n=>n>=1&&n<=4));
    }

    internal sealed partial class AdventureModeService
    {
        private static Result<Unit> ValidateExpeditionCombat(ModeExpedition expedition)
        {
            var combat=expedition.Combat;if(combat==null)return Ok();
            bool Curve(ExpeditionStatCurve? v)=>v!=null&&new[]{v.Linear,v.Quadratic,v.Endless,v.Cycle,v.Cap,v.Overflow,v.Pressure,v.PressureCap,v.Elite,v.Boss,v.EndlessBoss}
                .All(n=>!double.IsNaN(n)&&!double.IsInfinity(n)&&n>=0&&n<=100000)&&v.Cap>=1&&v.Overflow<=1&&v.Endless>=1&&v.Elite>=1&&v.Boss>=1&&v.EndlessBoss>=1;
            return combat.CycleFloors>=1&&Curve(combat.Health)&&Curve(combat.Attack)&&combat.Rewards.Count<=32&&
                combat.Rewards.All(r=>r!=null&&r.FirstFloor>=1&&r.CardChoices>=0&&r.CardChoices<=32&&r.Blessings>=0&&r.Blessings<=16&&
                    r.RelicRarities.Count<=16&&r.RelicRarities.All(g=>g.Count>0&&g.All(v=>v>=1&&v<=4)))&&
                combat.Rewards.Select(r=>(r.FirstFloor,r.Boss)).Distinct().Count()==combat.Rewards.Count?Ok():No(CoreErrorCode.InvalidInput,"循环地图的成长曲线或战后奖励分段无效。");
        }
    }
    internal sealed partial class NativeModes
    {
        private void AcceptExpeditionNode(ExpeditionFloor floor,MapTree.Node node,int position)
        {
            if(node.data==null||position<0||position>5||installedPlan==null)throw new InvalidOperationException("原节点不可定位。");
            string id=node.data["Id"],destination=node.data["NodeId"];
            if(floor.Visited!=null&&floor.Visited.Position==position)
            {
                if(floor.Visited.Map!=id||floor.Visited.Destination!=destination)throw new InvalidOperationException("原位置已经进入另一个节点。");
                return;
            }
            if(floor.Visited!=null&&floor.Visited.Position>position)throw new InvalidOperationException("原楼层已经经过这个节点。");
            var next=new ExpeditionEncounter{Run=floor.Run,Floor=floor.Floor,Position=position,Map=id,Destination=destination,
                Boss=position==5,Elite=node.data.TryGetValue("Note",out var note)&&note=="精英",Pressure=floor.Pressure,Evolution=floor.Evolution};
            FreezeEncounterTerms(installedPlan.Expedition!,next);
            next.EnemyTerms=FreezeEnemyTerms(installedPlan.Expedition!,next);
            var old=floor.Visited;floor.Visited=next;
            try{PersistFloor(floor);}
            catch{floor.Visited=old;throw;}
        }
        private void PersistFloor(ExpeditionFloor floor)
        {
            var save=GameSaveManager.GetNowSave();
            if(World.IsRemote||save==null||floor.Mode!=installedPlan?.ModeId||floor.Save!=World.CurrentSave)
                throw new InvalidOperationException("原模式与存档已经关闭。");
            string json=JsonConvert.SerializeObject(floor,Formatting.None);WriteModeColumn(save,ExpeditionKey,json);
            cachedFloorText=json;cachedFloor=floor;World.PublishFinale();
        }
        internal static double EncounterScale(ModeExpedition expedition,ExpeditionStatCurve c,ExpeditionEncounter node)
        {
            double past=node.Floor-1;
            double value=1+c.Linear*past+c.Quadratic*past*past;
            if(node.Floor>=expedition.EndlessFloor)value*=c.Endless*(1+c.Cycle*((node.Floor-expedition.EndlessFloor)/expedition.Combat!.CycleFloors));
            if(value>c.Cap)value=c.Cap+(value-c.Cap)*c.Overflow;
            value*=1+Math.Min(c.PressureCap,c.Pressure*Math.Max(0,node.Pressure-1));
            return value*(node.Boss?(node.Floor>=expedition.EndlessFloor?c.EndlessBoss:c.Boss):node.Elite?c.Elite:1);
        }
        private static void FreezeEncounterTerms(ModeExpedition expedition,ExpeditionEncounter node)
        {
            var policy=expedition.Combat;if(policy==null)return;
            node.HealthScale=EncounterScale(expedition,policy.Health,node);node.AttackScale=EncounterScale(expedition,policy.Attack,node);
            var reward=policy.Rewards.Where(r=>r.FirstFloor<=node.Floor&&(!r.Boss.HasValue||r.Boss==node.Boss))
                .OrderByDescending(r=>r.FirstFloor).ThenByDescending(r=>r.Boss.HasValue).FirstOrDefault();
            if(reward==null)return;
            node.HasRewards=true;node.Cards=reward.CardChoices;node.Blessings=reward.Blessings;node.Rarities=reward.RelicRarities.Select(x=>x.ToArray()).ToArray();
        }
        private ExpeditionEncounter? CurrentExpeditionEncounter(FightManager fight)
        {
            if(installedPlan?.Expedition?.Combat==null)return null;
            try
            {
                var floor=ReadFloor();var e=floor?.Visited;
                if(e!=null&&e.Run==floor!.Run&&e.Floor==floor.Floor&&e.Destination==fight.level)return e;
            }
            catch(Exception ex){ExpeditionProblem(ex);}
            return null;
        }
        internal static ExpeditionVictoryReward? RewardFor(BattlePolicy policy)
        {
            var e=policy.Expedition;
            return e?.HasRewards==true?new ExpeditionVictoryReward(e.Floor,e.Boss,e.Cards,e.Blessings,e.Rarities):null;
        }
    }
}
