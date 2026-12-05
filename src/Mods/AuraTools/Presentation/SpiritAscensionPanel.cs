using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;

namespace AuraTools.Presentation;

public sealed partial class SpiritTrainingPanel
{
    private ICompanionAscensionApi? ranks;
    private string rankRule="",rankOrder="";
    private int rankPage;
    private readonly HashSet<string> rankMaterials=new(StringComparer.Ordinal);
    private CompanionAscensionQuote? rankQuote;
    private int[] rankPoints=Array.Empty<int>();
    private void DrawAscension(Action<string> text,Action<string,Action> button)
    {
        var api=ranks;if(api==null){text("当前缺少归元来源。");return;}
        if(mode=="rank/select")
        {
            var rules=api.ListAscensionRules(collection);
            if(!rules.IsSuccess){text(rules.Error.Message);return;}
            if(rules.Value.Count==0)text("此收藏目前没有登记归元规则。");
            foreach(var rule in rules.Value)button(rule,()=>{rankRule=rule;mode="rank/overview";});
            return;
        }
        var check=api.GetAscension(collection,rankRule,individual);if(!check.IsSuccess){text(check.Error.Message);return;}
        var item=check.Value;
        text("归元 "+item.Value+"　星级 "+item.Rank+"　可分配本源 "+item.PointBudget);
        if(mode=="rank/overview")
        {
            text((item.Locked?"已锁定":"未锁定")+(item.InParty?"　位于默认或当前编队":"　仓库个体"));
            button(item.Locked?"解除材料锁定":"锁定材料",()=>{var r=api.SetIndividualLocked(collection,individual,item.IndividualRevision,!item.Locked,"lock/"+Guid.NewGuid().ToString("N"));feedback=r.IsSuccess?"已保存材料锁定。":r.Error.Message;});
            button("选择归元材料",()=>{rankMaterials.Clear();rankPage=0;rankQuote=null;mode="rank/materials";});
            button("分配本源",()=>{rankPoints=new[]{item.Allocation.Magic,item.Allocation.Spirit,item.Allocation.Luck,item.Allocation.Perception};mode="rank/allocate";});
            return;
        }
        if(mode=="rank/materials")
        {
            var list=api.ListAscensionMaterials(collection,rankRule,individual);if(!list.IsSuccess){text(list.Error.Message);return;}
            var choices=list.Value;const int perPage=7;rankPage=Math.Max(0,Math.Min(rankPage,(Math.Max(1,choices.Count)-1)/perPage));
            if(choices.Count==0)text("仓库中没有其他同种个体。");
            foreach(var donor in choices.Skip(perPage*rankPage).Take(perPage))
            {
                var label=donor.Individual.Substring(0,8)+"　"+(1+donor.Value)+" 点";
                if(donor.Locked||donor.InParty){text(label+(donor.Locked?"　已锁定":"　编队保护"));continue;}
                button((rankMaterials.Contains(donor.Individual)?"移除　":"选择　")+label,()=>{if(!rankMaterials.Remove(donor.Individual))rankMaterials.Add(donor.Individual);});
            }
            if(rankPage>0)button("上一页",()=>rankPage--);
            if((rankPage+1)*perPage<choices.Count)button("下一页",()=>rankPage++);
            if(rankMaterials.Count>0)button("预览 "+rankMaterials.Count+" 个材料",()=>
            {
                var r=api.PreviewAscension(collection,rankRule,individual,rankMaterials.ToArray());
                if(!r.IsSuccess){feedback=r.Error.Message;return;}rankQuote=r.Value;rankOrder="ascension/"+Guid.NewGuid().ToString("N");mode="rank/confirm";
            });
            return;
        }
        if(mode=="rank/confirm"&&rankQuote is {} quote)
        {
            text("将消耗 "+quote.Donors.Count+" 个原个体。材料贡献 "+quote.Offered+"，实际 "+quote.Applied+"，溢出 "+quote.Overflow+"。");
            text("归元 "+quote.Target.Value+" → "+quote.After+"，新星级 "+quote.NewRank+"。材料所穿装备将回到本人的仓库。");
            button("确认消耗",()=>
            {
                var done=api.AcceptAscension(quote,rankOrder);
                if(done.IsSuccess)
                {
                    var result=api.GetAscensionResult(collection,rankOrder);
                    feedback=result.IsSuccess?"已消耗 "+result.Value.Donors.Count+" 个材料，归元 "+result.Value.After+"，还仓 "+result.Value.ReturnedEquipment.Count+" 件装备。":"已保存，原单明细暂不可读取。";
                    rankMaterials.Clear();rankQuote=null;mode="rank/overview";
                }
                else feedback=done.Error.Message;
            });
            button("返回选择材料",()=>{rankQuote=null;mode="rank/materials";});return;
        }
        if(mode=="rank/allocate"&&rankPoints.Length==4)
        {
            string[] names={"魔力","精神","幸运","感知"};
            for(int i=0;i<4;i++)
            {
                int index=i;text(names[i]+"　"+rankPoints[i]);
                if(rankPoints.Sum()<item.PointBudget&&rankPoints[i]<item.MaximumPerOrigin)button(names[i]+" +1",()=>rankPoints[index]++);
                if(rankPoints[i]>0)button(names[i]+" −1",()=>rankPoints[index]--);
            }
            button("保存分配",()=>
            {
                var result=api.AllocateRankOrigins(collection,rankRule,individual,item.IndividualRevision,
                    new CompanionOrigins(rankPoints[0],rankPoints[1],rankPoints[2],rankPoints[3]),"allocate/"+Guid.NewGuid().ToString("N"));
                feedback=result.IsSuccess?"本源分配已保存，下次合法出战采用。":result.Error.Message;if(result.IsSuccess)mode="rank/overview";
            });
        }
    }
}
