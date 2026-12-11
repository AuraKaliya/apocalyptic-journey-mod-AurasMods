using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Rewards;
using Witch.UI.Window;

namespace Aura.Core.Rewards
{
    internal sealed partial class NativeRewardHooks
    {
        internal static bool RenderExpeditionReward(BattleRewardsUI ui)
        {
            var host=current;
            return host!=null&&ui!=null&&host.windows.TryGetValue(ui,out var surface)&&surface.RenderExpedition();
        }
    }
    internal sealed partial class NativeRewardSurface
    {
        private bool expeditionStarted,expeditionRendering;
        private readonly HashSet<string> attemptedExpeditionLines=new HashSet<string>(StringComparer.Ordinal);
        private (string Id,string Owner,RewardEntryKind Kind,HashSet<int> Original)? expeditionRow;
        internal bool RenderExpedition()
        {
            if(expeditionRendering)return true;
            var mode=VictoryMode;
            if(mode==null||Ledger.Closing||Ledger.Ready||Ledger.Origin!=RewardOrigin.Victory||!mode.IsCurrent(Ledger.Adventure)||mode.Receiver!=receiver.Id||!ReferenceEquals(RoleTable.Instance,receiver)||
                !ReferenceEquals(Witch.UI.UIManager.Instance?.GetUI<BattleRewardsUI>("BattleRewardsUI"),window))return expeditionStarted;
            var selection=NativeModes.RewardFor(mode);if(selection==null)return false;
            int next=0;var unavailable=new List<int>();
            void Row(RewardEntryKind kind,Action draw)
            {
                int slot=++next;string id=mode.Plan.Provider+"/Expedition/"+mode.Plan.Spec.LocalId+"/"+slot;
                if(Ledger.Find(id)!=null||!attemptedExpeditionLines.Add(id))return;
                string error="";
                try
                {
                    var before=new HashSet<int>(DirectChildren().Select(c=>c.GetInstanceID()));int originalCount=window.CardCount;
                    expeditionRow=(id,mode.Plan.Provider,kind,before);
                    try{draw();}catch(Exception e){error=e.GetBaseException().Message;}
                    // An after-hook can fail after native UI, its click and conversion count have already materialised.
                    // Bind the original control when its physical evidence agrees. Never retry the native draw.
                    if(Ledger.Find(id)==null)
                    {
                        if((kind==RewardEntryKind.CardChoice||kind==RewardEntryKind.Relic)&&window.CardCount==originalCount+1)
                            BindGenerated(RewardEntryKind.CardChoice,0,before,true);
                        else if(kind!=RewardEntryKind.CardChoice)BindGenerated(kind,0,before,true);
                    }
                }
                catch(Exception e){error=e.GetBaseException().Message;}
                finally{expeditionRow=null;}
                var row=Ledger.Find(id);if(row==null)unavailable.Add(slot);
                Diag.For(world.Log, "mode.expedition-victory-row")?.Write(
                    ("scope", Ledger.Scope.InstanceId), ("receiver", receiver.Id), ("entry", id),
                    ("requested", kind), ("observed", (row?.Item.Kind.ToString()??"unavailable")), ("reason", error));
            }
            expeditionRendering=true;
            try
            {
                if(!expeditionStarted){expeditionStarted=true;if(receiver.Reward!=0)receiver.Reward=0;}
                for(int i=0;i<selection.CardChoices;i++)Row(RewardEntryKind.CardChoice,()=>window.RandomSetCard());
                for(int i=0;i<selection.Blessings;i++)Row(RewardEntryKind.Blessing,()=>window.RandomAddBless());
                foreach(var allowed in selection.RelicRarities)
                    Row(RewardEntryKind.Relic,()=>{
                    var pool=EligibleRelics(receiver,new ModeRelicReward(1,Enumerable.Range(1,4).Except(allowed)));
                    if(pool.Count==0)window.RandomSetCard();else window.RandomSetRelic(pool);
                });
                window.item1.SetActive(false);
                Diag.For(world.Log, "mode.expedition-victory")?.Write(
                    ("run", mode.Expedition!.Run), ("floor", mode.Expedition.Floor), ("node", mode.Expedition.Position),
                    ("receiver", receiver.Id), ("rows", next));
                if(unavailable.Count!=0)Witch.UI.UIManager.Instance?.ShowTip("本次胜利的第 "+string.Join("、",unavailable)+" 项未能核实生成。可领取其他奖励，详情见本场日志。");
            }
            finally{expeditionRendering=false;}
            return true;
        }
    }
}
