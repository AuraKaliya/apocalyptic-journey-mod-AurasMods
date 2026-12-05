using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Companions;

internal sealed partial class SpiritArtifactWishes
{
    private const string Collection="Terrias/Spirits",Id="Terrias/ArtifactWishes",Material="Terrias/Essence";
    private const string Resource="Companion.Artifacts";
    private const string Sha="a8621b8a5733a4a47ccfa8d987a821674479cffb3337bcb58c41d8cdaba082fe";
    private readonly ICompanionEquipmentDrawApi wishes;
    private readonly EquipmentDrawRegistration table;
    private string pending="",message="";
    internal bool Visible {get;private set;}
    private SpiritArtifactWishes(ICompanionEquipmentDrawApi api,EquipmentDrawRegistration table){wishes=api;this.table=table;}
    internal static Result<SpiritArtifactWishes> Register(ICoreSession session,ICompanionDevelopmentApi development,ICompanionEquipmentApi gear)
    {
        var api=session.GetService<ICompanionEquipmentDrawApi>();if(!api.IsSuccess)return Result<SpiritArtifactWishes>.Failure(api.Error);
        var assets=session.GetService<IResourceApi>();if(!assets.IsSuccess)return Result<SpiritArtifactWishes>.Failure(assets.Error);
        var version=new Version(1,0,0);var identity=new PublishedResourceRef(new ResourceId(session.Provider,Resource),version,Sha);
        var images=RegisterImages(assets.Value,session.Provider,version);if(!images.IsSuccess)return Result<SpiritArtifactWishes>.Failure(images.Error);
        var file=assets.Value.RegisterResource(new ResourceDescriptor(Resource,ResourceKind.Text,version,"Resources/Companions/spirit-artifacts.json",Sha,ResourceSyncPolicy.SyncFromHost,images.Value));
        if(!file.IsSuccess)return Result<SpiritArtifactWishes>.Failure(file.Error);
        var original=api.Value.Register(new EquipmentDrawDefinition("ArtifactWishes",Collection,Material,identity).WithBattle(Attributes()));
        if(!original.IsSuccess)return Result<SpiritArtifactWishes>.Failure(original.Error);
        var settings=original.Value;
        foreach(var piece in settings.Pieces)
        {
            var rule=new CompanionRule(piece.LocalId,Collection,piece.Name,CompanionRuleKind.Equipment,new CompanionAttributes(),
                settings.UpgradeCosts.Count+1,piece.Slot,"Terrias/"+piece.Set).WithEquipmentMaterial(Material);
            var saved=development.RegisterRule(rule);if(!saved.IsSuccess)return Result<SpiritArtifactWishes>.Failure(saved.Error);
            var price=gear.RegisterEconomy(new EquipmentEconomy(saved.Value.Id,Material,1,settings.BaseReturn.ToDictionary(v=>v.Key,v=>v.Value),
                settings.UpgradeCosts,settings.RefundPercent));
            if(!price.IsSuccess)return Result<SpiritArtifactWishes>.Failure(price.Error);
        }
        return Result<SpiritArtifactWishes>.Success(new SpiritArtifactWishes(api.Value,settings));
    }
    internal void Open(){Visible=true;message="";}
    internal void Close(){Visible=false;message="";}
    internal EquipmentDrawPiece? Piece(string rule)=>table.Pieces.FirstOrDefault(p=>rule=="Terrias/"+p.LocalId);
    private static string StatName(string x)=>x switch{"life"=>"生命","magic"=>"魔力","spirit"=>"精神","luck"=>"幸运","perception"=>"感知","speed"=>"速度",
        "max-magic"=>"意图能量上限","extraordinary"=>"超凡",_=>x};
    internal static void ShowStats(IReadOnlyList<EquipmentStatRoll> stored,Action<string> label)
    {
        if(stored.Count==0)return;
        var first=stored[0];label("主词条　"+StatName(first.Stat)+" +"+first.Amount);
        if(stored.Count>1)label("副词条　"+string.Join("、",stored.Skip(1).Select(r=>StatName(r.Stat)+" +"+r.Amount)));
    }
    internal void Render(Action<string> label,Action<string,string,Action> button)
    {
        var state=wishes.GetState(Id);
        if(!state.IsSuccess){label(state.Error.Message);button("BackWish","返回仓库",Close);return;}
        var s=state.Value;string awaiting=s.Pending??pending;int n=0;
        if(awaiting.Length>0)
            button("ResumeWish","继续原祈愿",()=>Finish(wishes.Recover(Collection,awaiting)));
        else
        {
            foreach(var pool in table.Pools)
            {
                label(pool.Name);
                foreach(var set in pool.Sets)
                {
                    bool active=pool.Id==s.Pool&&set.Key==s.Target;
                    button("WishOption"+(++n),(active?"✓ ":"")+set.Value,()=>
                    {var choice=wishes.SelectTarget(Id,pool.Id,set.Key,s.Revision,Guid.NewGuid().ToString("N"));message=choice.IsSuccess?"已保存定轨。":choice.Error.Message;});
                }
            }
            button("PayWish","支付 "+s.Cost+" 真理祈愿 "+s.Count+" 次",()=>
            {pending=Guid.NewGuid().ToString("N");var draw=wishes.Draw(Id,s.Revision,pending);Finish(draw);
                if(!draw.IsSuccess&&wishes.GetState(Id) is {IsSuccess:true} live&&live.Value.Pending==null)pending="";});
        }
        label("仓库 "+s.Stored+"/"+s.Capacity+"　距上次三星 "+s.RarityPity+" 抽"+(s.TargetGuaranteed?"　下一次三星命中定轨":""));
        if(message.Length!=0)label(message);
        button("BackWish","返回圣遗物仓库",Close);
    }
    private void Finish(Result<EquipmentDrawReceipt> result)
    {
        if(!result.IsSuccess){message=result.Error.Message;return;}
        var row=result.Value;
        if(row.State=="Complete"){pending="";message="已领取 "+row.ItemIds.Count+" 件。真理 "+row.TruthBefore+" → "+row.TruthAfter+"。";}
        else if(row.State=="Insufficient"){pending="";message=row.Message.Length!=0?row.Message:"真理不足，本次未扣款。";}
        else {pending=row.Intent;message=row.Message;}
    }
}
