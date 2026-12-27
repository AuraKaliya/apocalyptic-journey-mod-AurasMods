using System;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Content;

namespace Terrias.Adventure;

internal sealed partial class AbyssJourney
{
    private static string Mark(ExpeditionTarget row)=>"第 "+row.Position+" 张　·　"+(row.Enchantment.Length==0?"未附魔":row.Enchantment);
    private void PickTarget(ExpeditionPanelState state)
    {
        bool gift=option=="relic",clean=option=="remove-burnout";
        var items=state.Targets.Where(r=>!gift||r.Item.Rarity==tier).ToArray();
        var selected=items.SingleOrDefault(r=>r.Instance==target);
        bool lost=target!=""&&selected==null;
        if(lost){target="";CloseDetail();Focus(Header+"Back");}
        Begin("TargetPicker",Options[option].Title,gift?"选择本人可用的 1 至 3 阶遗物":"选择主牌组中的一张实牌　·　按当前牌序排列");
        Button(Header+"Back","返回奖励",Back);Button(Header+"Fold","收起",Fold);
        sheet.Visible(Page+"Deck",!gift);sheet.Visible(Page+"Tiers",gift);
        if(gift)for(int i=1;i<=3;i++)
        {
            int rank=i;string p=Page+"Tiers/Tier"+rank;
            sheet.Visible(p+"/Chosen",tier==rank);
            Button(p,rank+" 阶",()=>{tier=rank;page=0;target="";Focus(p);});
        }
        sheet.Text(Page+"Available",gift?"本阶可选 "+items.Length+" 件":"可选 "+items.Length+" 张　·　不含备用区");
        int pages=Math.Max(1,(items.Length+4)/5);page=Math.Min(page,pages-1);
        Pages(Page,page,pages,n=>{page=n;target="";Focus(Page+"Slot0/Choose");});
        for(int i=0;i<5;i++)
        {
            int index=page*5+i;string path=Page+"Slot"+i,button=path+"/Choose",inspect=path+"/Inspect";
            sheet.Visible(path,index<items.Length);
            if(index>=items.Length)continue;
            var row=items[index];var item=row.Item;
            sheet.Visible(button+"/Card",!gift);sheet.Visible(button+"/Etching",!gift);
            sheet.Visible(button+"/Relic",gift);sheet.Visible(button+"/Selected",row==selected);
            if(gift)
            {
                Art(button+"/Relic/Art",ContentKind.Relic,item.Id);
                sheet.Text(button+"/Relic/Name",item.Name);sheet.Text(button+"/Relic/Effect",item.Description);
            }
            else
            {
                Card(button+"/Card/",item,row);sheet.Text(button+"/Etching",Mark(row));
            }
            Button(button,item.Name,()=>{target=row.Instance;Focus(button);},state.CanAct);
            Button(inspect,"查看详情",()=>Inspect(inspect,item,gift?"遗物馈赠　·　确认后领取":Mark(row),row));
        }
        sheet.Text(Picker+"Selection",selected==null?gift?"请选择一件遗物":"请选择一张牌":
            "已选　"+selected.Item.Name+(gift?"":"　·　"+Mark(selected)));
        string label=gift?"确认领取":clean?"确认净化":"确认铭刻";
        sheet.Text(Picker+"Confirm/Label",label);
        sheet.Text(Picker+"Hint",state.Notice.Length>0?state.Notice:lost?"原目标已不可用，请重新选择。领取机会已保留。":
            items.Length==0?gift?"本阶暂无可选遗物，可切换阶级或返回奖励。":"没有可用目标，请返回选择其他奖励。":
            gift?"确认后获得所选遗物。":clean?"仅移除这张牌的焚毁，保留其他标签和已有附魔。":"仅为所选实牌附加绝灭火漆。",lost?Warning:Ivory);
        Button(Picker+"Confirm",label,()=>change=new ExpeditionPanelChange(ExpeditionPanelCommand.Confirm,target:target),
            selected!=null&&state.CanAct);
    }
}
