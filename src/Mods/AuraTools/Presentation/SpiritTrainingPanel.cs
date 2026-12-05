using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace AuraTools.Presentation;

public sealed partial class SpiritTrainingPanel : ICoreModule
{
    private IViewApi views=null!;
    private ICompanionTrainingApi training=null!;
    private ICompanionCollectionApi collections=null!;
    private ViewRegistration? panel;
    private readonly Dictionary<string,Action> handlers=new(StringComparer.Ordinal);
    private string collection="",individual="",mode="",feedback="";
    private int page,slot;
    private bool visible;

    public Result<Unit> Activate(ICoreSession session)
    {
        var v=session.GetService<IViewApi>();if(!v.IsSuccess)return Result<Unit>.Failure(v.Error);
        var t=session.GetService<ICompanionTrainingApi>();if(!t.IsSuccess)return Result<Unit>.Failure(t.Error);
        var c=session.GetService<ICompanionCollectionApi>();if(!c.IsSuccess)return Result<Unit>.Failure(c.Error);
        views=v.Value;training=t.Value;collections=c.Value;
        var rankService=session.GetService<ICompanionAscensionApi>();if(rankService.IsSuccess)ranks=rankService.Value;
        var view=views.RegisterView(new ViewDefinition("SpiritTraining","1",ScopeKind.Runtime,
            new MountSpec(ViewSurface.Overlay,new ViewRect(.14f,.10f,.86f,.88f)),capturesInput:true),Render,(context,input)=>
        {
            if(!handlers.TryGetValue(input.Key,out var apply))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"请重新选择当前个体或能力。");
            apply();return views.Refresh(panel!);
        });
        if(!view.IsSuccess)return Result<Unit>.Failure(view.Error);panel=view.Value;
        var launch=views.RegisterView(new ViewDefinition("OpenSpiritTraining","1",ScopeKind.Runtime,new MountSpec(ViewSurface.Settings,new ViewRect(.03f,.18f,.32f,.25f))),
            _=>training.ListCollections() is {IsSuccess:true} result&&result.Value.Count>0?new ViewComponent("Open",ComponentKind.Button,"精灵培养"):
                new ViewComponent("Hidden",ComponentKind.Hidden),(_,input)=>{visible=true;collection="";individual="";feedback="";page=0;return views.Refresh(panel);});
        return launch.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(launch.Error);
    }
    public void Deactivate(ModuleStopReason reason){visible=false;handlers.Clear();panel=null;}
    private ViewComponent Render(ViewContext context)
    {
        handlers.Clear();
        if(!visible)return new ViewComponent("Hidden",ComponentKind.Hidden);
        var rows=new List<ViewComponent>();
        void Text(string text)=>rows.Add(new ViewComponent("Label"+rows.Count,ComponentKind.Text,text));
        void Button(string label,Action click)
        {
            string key="Choice"+rows.Count;handlers.Add(key,click);rows.Add(new ViewComponent(key,ComponentKind.Button,label));
        }
        if(collection.Length==0)
        {
            Text("精灵培养");
            var entries=training.ListCollections();
            if(!entries.IsSuccess)Text(entries.Error.Message);
            else if(entries.Value.Count==0)Text("当前没有可用的训练来源。");
            else foreach(string entry in entries.Value)Button(entry,()=>{collection=entry;individual="";page=0;feedback="";});
        }
        else if(individual.Length==0)
        {
            Text(collection);var book=collections.GetCollection(collection);
            if(!book.IsSuccess)Text(book.Error.Message);
            else
            {
                var items=book.Value.Individuals.Where(i=>i.IsSettled).OrderBy(i=>i.Definition,StringComparer.Ordinal).ThenBy(i=>i.Id,StringComparer.Ordinal).ToArray();
                const int size=8;page=Math.Max(0,Math.Min(page,(Math.Max(items.Length,1)-1)/size));
                if(items.Length==0)Text("个人收藏里尚无已完成捕获的精灵。");
                foreach(var item in items.Skip(page*size).Take(size))
                {
                    var model=training.GetTraining(collection,item.Id);
                    string label=model.IsSuccess?model.Value.DisplayName+"　等级 "+model.Value.Level:item.Definition+"　来源不可用";
                    Button(label+"　"+item.Id.Substring(0,Math.Min(8,item.Id.Length)),()=>{individual=item.Id;mode="";feedback="";});
                }
                if(page>0)Button("上一页",()=>page--);
                if((page+1)*size<items.Length)Button("下一页",()=>page++);
            }
            Button("选择收藏来源",()=>{collection="";feedback="";});
        }
        else
        {
            var found=training.GetTraining(collection,individual);
            if(!found.IsSuccess)Text(found.Error.Message);
            else
            {
                var model=found.Value;var abilities=model.Abilities.ToDictionary(a=>a.Id,StringComparer.Ordinal);
                string Name(string id)=>abilities.TryGetValue(id,out var a)?a.Name:id;
                void Apply(Result<CompanionDevelopmentReceipt> receipt)
                {feedback=receipt.IsSuccess?"已保存，个体修订 "+receipt.Value.After+"。下次合法出战采用此配置。":receipt.Error.Message;mode="";}
                string intent()=>"training/"+Guid.NewGuid().ToString("N");
                Text(model.DisplayName+"　等级 "+model.Level+"　速度 "+model.Speed);
                if(mode.Length==0&&ranks!=null)Button("归元与锁定",()=>{mode="rank/select";rankMaterials.Clear();rankQuote=null;rankPage=0;feedback="";});
                if(mode=="")
                {
                    Text("元素　"+ElementName(model.Element)+"　　被动　"+Name(model.Passive));
                    if(abilities.TryGetValue(model.Passive,out var current)&&current.Description.Length>0)Text(current.Description);
                    for(int n=0;n<Math.Min(3,model.EquippedIntents.Count+1);n++)
                    {int index=n;Button("技能 "+(n+1)+"　"+(n<model.EquippedIntents.Count?Name(model.EquippedIntents[n]):"待选择"),()=>{slot=index;mode="intent";});}
                    Button("选择被动",()=>mode="passive");Button("更改元素",()=>mode="element");
                    foreach(var node in model.UnlockPlan.OrderBy(n=>n.Stage))
                        Text("等级 "+node.RequiredLevel+"　"+Name(node.Ability)+"　"+(node.Unlocked?"已解锁":"待解锁"));
                }
                else if(mode.StartsWith("rank/",StringComparison.Ordinal))DrawAscension(Text,Button);
                else if(mode=="element")
                {
                    foreach(string e in model.AvailableElements)Button(ElementName(e),()=>Apply(training.SetElement(collection,individual,model.Revision,e,intent())));
                }
                else
                {
                    bool passive=mode=="passive";
                    foreach(string id in passive?model.LearnedPassives:model.LearnedIntents)
                    {
                        if(!abilities.TryGetValue(id,out var ability)||!ability.Available){Text(Name(id)+"　来源不可用");continue;}
                        Button(Name(id)+(passive?"":"　魔能 "+ability.Cost+"　冷却 "+ability.Cooldown)+(model.NewAbilities.Contains(id)?"　新":""),
                            ()=>Apply(passive?training.EquipPassive(collection,individual,model.Revision,id,intent()):training.EquipIntent(collection,individual,model.Revision,slot,id,intent())));
                        if(ability.Description.Length>0)Text(ability.Description);
                    }
                }
                if(mode.Length>0)Button("取消选择",()=>mode="");
            }
            Button("返回收藏",()=>{individual="";mode="";feedback="";});
        }
        if(feedback.Length>0)Text(feedback);
        Button("关闭",()=>visible=false);
        return new ViewComponent("TrainingPanel",ComponentKind.Scroll,children:rows);
    }
    private static string ElementName(string id)=>id switch{"pyro"=>"火","hydro"=>"水","electro"=>"雷","cryo"=>"冰","geo"=>"岩","anemo"=>"风","dendro"=>"草",_=>id};
}
