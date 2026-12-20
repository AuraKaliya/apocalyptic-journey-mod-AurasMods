using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Companions;

internal static partial class SpiritProgression
{
    private sealed partial class SpiritSchool
    {
        private void Wishes(EquipmentDrawState state)
        {
            var table=wishes.Table;
            string op=Intent();
            void Browse(string id)
            {
                var pool=table.Pools.Single(p=>p.Id==id);
                var choices=table.Pools.Select(p=>new Option(p.Name,()=>Browse(p.Id),p.Id==pool.Id)).ToArray();
                var targets=pool.Sets.Select(set=>{
                    bool active=state.Pool==id&&state.Target==set.Key;
                    string? icon=table.Pieces.FirstOrDefault(p=>p.Set==set.Key&&p.Slot=="flower")?.IconPath;
                    return new Option(set.Value,active||state.Pending!=null?null:()=>Confirm("更改定轨",
                        "改为「"+pool.Name+" · "+set.Value+"」。清除定轨保证，保留三星保底进度。","确认更改",()=>{
                            Save(()=>wishes.Api.SelectTarget(table.Id,id,set.Key,state.Revision,op),"定轨已更改。");Wishes(Read(wishes.State()));
                        },()=>Browse(id)),active,icon:icon);
                }).ToArray();
                bool same=id==state.Pool;
                string blocked=!same?"请先选择定轨":state.Truth==null?"钱包暂不可用":state.Truth<state.Cost?"真理不足":
                    state.Stored+state.Count>state.Capacity?"仓库空间不足":"";
                string result="距三星保底最多 "+(state.ThreeStarHardPity-state.RarityPity)+" 抽。"+
                    (state.TargetGuaranteed?"下次三星必为定轨套装。":"每件有 "+state.TargetPercent+"% 概率命中定轨套装。")+
                    "\n每次获得 "+state.Count+" 件圣遗物，至少 "+state.MinimumTwoStar+" 件为二星或以上。";
                Option action;
                if(state.Pending is {} pending)
                {
                    result="上次祈愿尚未结算，请先按原记录恢复。";
                        action=new Option("恢复上次祈愿",()=>{
                            var original=Read(wishes.Api.GetReceipt(Collection,pending));
                            var originalPool=table.Pools.FirstOrDefault(p=>p.Id==original.Pool);
                            string description=(originalPool?.Name??"原祈愿池")+"　·　定轨「"+(originalPool?.Sets.GetValueOrDefault(original.Target)??"原套装")+"」"+
                                "\n原订单　"+original.Cost+" 真理。若尚未扣款，将按原订单完成扣款。已扣款时仅核对入库记录。";
                            Confirm("恢复祈愿",description,"确认恢复",()=>Receive(wishes.Api.Recover(Collection,pending),pending),()=>Browse(id));
                        });
                }
                else action=new Option(blocked.Length==0?state.Count+" 次 · "+state.Cost+" 真理":blocked,blocked.Length>0?null:()=>{
                    string description=pool.Name+"　·　定轨「"+pool.Sets[state.Target]+"」\n\n消耗 "+state.Cost+" 真理　　　持有真理　"+
                        state.Truth+" → "+(state.Truth-state.Cost)+"\n获得 "+state.Count+" 件圣遗物，至少 "+state.MinimumTwoStar+" 件为二星或以上。";
                    Confirm("确认祈愿",description,"确认祈愿",()=>{
                        AssertRevision();
                        var latest=Read(wishes.State());
                        if(!latest.Revision.Equals(state.Revision)||latest.Truth!=state.Truth||latest.Pending!=null)
                            throw new InvalidOperationException("余额或祈愿记录已变化，请重新确认。");
                        Receive(wishes.Api.Draw(table.Id,state.Revision,op),op);
                    },()=>Browse(id));
                });
                Pick("圣遗物祈愿",choices,text:"祈愿池与定轨套装　　　　　　　　　持有真理  "+(state.Truth?.ToString()??"—"),
                    result:result,targets:targets,confirm:action,extra:state.LastCompleted is {} last?
                        new Option("上次结果",()=>Receive(wishes.Api.GetReceipt(Collection,last),last,false)):null);
            }
            Browse(state.Pool);
        }
        private void Receive(Result<EquipmentDrawReceipt> result,string op,bool animate=true)
        {
            if(!result.IsSuccess&&animate)
            {
                var prior=wishes.Api.GetReceipt(Collection,op);
                if(prior.IsSuccess)result=prior;
            }
            var receipt=Read(result);
            InvalidateWarehouse();
            if(receipt.State!="Complete")
            {
                message=receipt.Message.Length==0?"祈愿尚未完成，请在祈愿页核对原记录。":receipt.Message;return;
            }
            gearPart=gearFilter=0;gearSearch="";
            relicId=receipt.ItemIds.FirstOrDefault();
            reception=receipt;playing=animate&&opening;
        }
        private void AdvanceWish()
        {
            if(playing){playing=false;return;}
            reception=null;message="已返回圣遗物仓库。";
        }
        private ViewComponent WishPresentation()
        {
            var receipt=reception!;
            panel=new PanelSheet(WarehouseBundle,WarehouseDir+"WishPresentation.prefab",Palette);
            panel.Visible("Opening",playing);panel.Visible("Results",!playing);
            if(playing)
            {
                Button("Opening/Skip","Close","跳过",AdvanceWish);
                panel.Visible("Opening/Status",false);
                panel.Movie("Opening/Film","Terrias/Warehouse.Opening",receipt.Intent+"/film","FilmEnded");
                Short("FilmEnded","演出结束",AdvanceWish);
            }
            else
            {
                string key=receipt.Intent+"/cards";
                panel.Image("Results/Backdrop","WishBackdrop");
                var items=inventory!.Items.ToDictionary(v=>v.Equipment.Id,StringComparer.Ordinal);
                for(int i=0;i<10;i++)
                {
                    string path="Results/Cards/Item"+i;
                    panel.Visible(path,i<receipt.ItemIds.Count);if(i>=receipt.ItemIds.Count)continue;
                    var row=items.GetValueOrDefault(receipt.ItemIds[i]);
                    string tint=row?.Grade switch{3=>"4AADEF",2=>"61C76E",_=>"BDC4CC"};
                    panel.Image(path,"WishFrame",tint);Art(path+"/Icon",row?.Equipment);
                    panel.Text(path+"/Stars",row==null?"":new string('★',Math.Clamp(row.Grade,0,3)));
                    panel.Text(path+"/Name",row==null?"已不在仓库":ItemName(row.Equipment));
                    panel.Text(path+"/Stat",row?.Stats.FirstOrDefault() is {} roll?StatName(roll.Stat)+" "+Amount(roll):"");
                    panel.Reveal(path,key,90*i);
                }
                Button("Results/Return","Close","确认并返回",AdvanceWish);panel.Flash("Results/Flash",key,720,"Results/Return");
            }
            Short("Back",playing?"跳过":"返回",AdvanceWish);
            return ViewComponent.PanelWindow(panel,portraits,ResetWarehouse);
        }
    }
}
