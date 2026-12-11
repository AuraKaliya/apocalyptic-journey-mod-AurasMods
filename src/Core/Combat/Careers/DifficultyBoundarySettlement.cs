using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Aura.Core.Adventure.Modes;
using Aura.Core.Adventure.Wallets;
using Data.Save;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class BoundaryHealth {internal int Count;internal bool Entered;}
    private readonly ConditionalWeakTable<StatusManager,Dictionary<string,BoundaryHealth>> boundaryHealth=new();

    private void ApplyBoundaryHealth(OriginalBoundary scene,string rule,int percent,int stacks,Enemy enemy,StatusManager body)
    {
        if(!BoundaryLive(scene.Fight)||!ReferenceEquals(scene.Fight.TempVarsMap,scene.Epoch)||!ReferenceEquals(enemy.Status,body)||!Living(scene.Fight,body))return;
        var rules=boundaryHealth.GetOrCreateValue(body);
        if(!rules.TryGetValue(rule,out var step))rules[rule]=step=new BoundaryHealth();
        if(step.Entered||step.Count>=stacks)return;
        int maximum=body.MaxHp,current=body.CurHp;if(maximum<1||current<1)return;
        int nextMax=maximum,nextCurrent=current;
        for(int n=step.Count;n<stacks;n++)
        {
            nextMax=BoundaryScaled(nextMax,percent);nextCurrent=Math.Min(nextMax,BoundaryScaled(nextCurrent,percent));
            if(nextMax==int.MaxValue&&nextCurrent==int.MaxValue)break;
        }
        step.Entered=true;
        try
        {
            enemy.MaxHp=nextMax;enemy.CurHp=nextCurrent;
            body.MaxHp=nextMax;
            if(!BoundaryLive(scene.Fight)||!ReferenceEquals(enemy.Status,body)||!Living(scene.Fight,body)||body.MaxHp!=nextMax)
                throw new IOException("原身体或原生上限在写入时发生变化。");
            int vanillaCurrent=(int)Math.Min(nextMax,(long)current+nextMax-maximum);
            int combined=(int)Math.Max(1,Math.Min(nextMax,(long)nextCurrent+body.CurHp-vanillaCurrent));
            body.CurHp=combined;
            if(!ReferenceEquals(enemy.Status,body)||body.CurHp!=combined)throw new IOException("原敌人生命已由其他监听更改。");
            if(scene.Fight.statusData.ContainsKey(enemy.InstanceId))scene.Fight.statusData[enemy.InstanceId]=new StatusDataTransfer(body);
            step.Count=stacks;step.Entered=false;
            Diag.For(log, "difficulty.boundary-health")?.Write(
                ("enemy", enemy.InstanceId), ("prior", maximum + "/" + current), ("after", body.MaxHp + "/" + body.CurHp),
                ("stacks", stacks));
        }
        catch(Exception e){BoundaryIssue(rule+"/"+enemy.InstanceId,e);}
    }
    private static int BoundaryScaled(int initial,int percent)=>(int)Math.Min(int.MaxValue,((long)Math.Max(1,initial)*(100+percent)+99)/100);

    private static DataConfig? NativeBoundaryItem(RoleTable role,BoundaryOrder order,BoundaryItem item)
    {
        var rows=(order.Choice==0?role.cardList.Concat(role.UnCardList):role.relicList.Concat(role.WithoutArmedRelicList))
            .Where(c=>c!=null&&c.InstanceID==item.Id).Take(2).ToArray();
        if(rows.Length>1||rows.Length==1&&(rows[0].data["Id"]!=item.Definition||BoundarySourceId(rows[0])!=item.Source))throw new IOException("本人的原实物、定义或版本发生变化。");
        return rows.FirstOrDefault();
    }
    private static void CheckBoundaryAssetDisk(SaveInfo save,RoleTable role,BoundaryOrder order,BoundaryItem item)
    {
        var original=WalletNative.ReadAdventure(save).Data["roleTable"]?[role.Id]??throw new IOException("原存档缺少原角色。");
        string key=ShockAsset+item.Id+"/"+order.Key;
        if((string?)original["SpecialVarMap"]?[key]!=order.Receipt(item))throw new IOException("原存档缺少本件的物理变更记录。");
        string[] names=order.Choice==0?new[]{"cardList","UnCardList"}:new[]{"relicList","WithoutArmedRelicList"};
        var all=names.SelectMany(n=>original[n] is JArray values?values.AsEnumerable():throw new IOException("原角色库存缺栏。"))
            .Where(j=>(string?)j["Vars"]?["InstanceID"]==item.Id).Take(2).ToArray();
        if(order.Choice==0)
        {
            if(all.Length!=1||(string?)all[0]["Vars"]?["Id"]!=item.Definition||
                !((string?)all[0]["Vars"]?["Tag"]??"").Split(new[]{'|',',',' '},StringSplitOptions.RemoveEmptyEntries).Contains(order.OriginalTag,StringComparer.Ordinal))
                throw new IOException("原牌组尚未保存约定的实体及新标签。");
        }
        else if(all.Length!=0)throw new IOException("原遗物仍在持有者的永久栏位。");
    }
    private void SettleBoundary(SaveInfo save,RoleTable role,BoundaryOrder o)
    {
        if(o.Stage=="Complete"||o.Stage=="Rolling"||!ReferenceEquals(role,RoleTable.Instance)||role.Id!=o.Host)return;
        if(o.Stage!="Frozen")throw new IOException("不支持该关口结算阶段。");
        bool unfinished=false;
        foreach(var item in o.Items)
        {
            if(item.State=="Done")continue;
            try
            {
                string key=ShockAsset+item.Id+"/"+o.Key;string receipt=o.Receipt(item);
                var native=NativeBoundaryItem(role,o,item);
                if(role.SpecialVarMap.TryGetValue(key,out var original))
                {if(original!=receipt)throw new IOException("角色已记录其他物理操作。");}
                else if(o.Choice==0)
                {
                    if(native==null)throw new IOException("已选的永久卡暂时不在本人的牌组或备用栏。");
                    var tags=BoundaryTags(native).ToList();
                    if(tags.Contains(o.OriginalTag,StringComparer.Ordinal))throw new IOException("原物已有同名标签，缺本单变更见证。");
                    item.State="Adding";WriteBoundary(save,o);
                    tags.Add(o.OriginalTag);native.Vars["Tag"]=string.Join("|",tags);
                    if(FightCardManager.Instance?.CardTags is { } physical&&physical.TryGetValue(native,out var active))active.Add(o.OriginalTag);
                    role.SpecialVarMap[key]=receipt;
                }
                else
                {
                    if(native==null||!role.relicList.Contains(native))throw new IOException("原装备遗物已移动或遗失，等待实际原件。");
                    if(item.State!="Pending")throw new IOException("原生移出已进入，尚无确证；保留原作业。");
                    item.State="Removing";WriteBoundary(save,o);
                    bool removed=false;
                    try{removed=role.relicList.Remove(native);}
                    catch(Exception e){Diag.For(log, "difficulty.boundary-removal-interrupted")?.Write(("physical", item.Id), ("type", e.GetType().Name));}
                    if(!ReferenceEquals(role,RoleTable.Instance)||NativeBoundaryItem(role,o,item)!=null||!removed&&role.relicList.Contains(native))
                        throw new IOException("未能核实原受理的遗物已从两个永久栏位移出。");
                    role.SpecialVarMap[key]=receipt;
                }
                save.roleTable[role.Id]=role;
                NativeAdventureSave.Write(save);CheckBoundaryAssetDisk(save,role,o,item);
                item.State="Done";WriteBoundary(save,o);
            }
            catch(Exception e){unfinished=true;BoundaryIssue(o.Key+"/"+item.Id,e);}
        }
        if(unfinished)return;
        o.Stage="Complete";WriteBoundary(save,o);
        Diag.For(log, "difficulty.boundary-complete")?.Write(
            ("order", o.Key), ("level", o.Boundary), ("branch", o.Choice),
            ("originals", string.Join(",",o.Items.Select(i=>i.Id))));
        string message=o.Choice==1?"本场敌方生命提高 "+o.Percent+"%。":o.Choice==0?
            (o.Items.Length>0?o.Items.Length+" 张原始牌获得 "+o.OriginalTag+"。":"没有符合条件的原始牌。"):
            (o.Items.Length>0?"原装备遗物已移出。":"没有可移出的已装备遗物。");
        Witch.UI.UIManager.Instance?.ShowTip(message);
    }
}
