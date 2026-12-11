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
    private const string Sha=RegisteredJson.SpiritArtifactsSha256;
    private readonly ICompanionEquipmentDrawApi wishes;
    private readonly EquipmentDrawRegistration table;
    internal ICompanionEquipmentDrawApi Api=>wishes;
    internal EquipmentDrawRegistration Table=>table;
    internal Result<EquipmentDrawState> State()=>wishes.GetState(Id);
    private SpiritArtifactWishes(ICompanionEquipmentDrawApi api,EquipmentDrawRegistration table){wishes=api;this.table=table;}
    internal static Result<SpiritArtifactWishes> Register(ICoreSession session,ICompanionDevelopmentApi development,ICompanionEquipmentApi gear)
    {
        var api=session.GetService<ICompanionEquipmentDrawApi>();if(!api.IsSuccess)return Result<SpiritArtifactWishes>.Failure(api.Error);
        var assets=session.GetService<IResourceApi>();if(!assets.IsSuccess)return Result<SpiritArtifactWishes>.Failure(assets.Error);
        var version=new Version(1,0,0);var identity=new PublishedResourceRef(new ResourceId(session.Provider,Resource),version,Sha);
        var images=RegisterImages(assets.Value,session.Provider,version);if(!images.IsSuccess)return Result<SpiritArtifactWishes>.Failure(images.Error);
        var file=assets.Value.RegisterResource(new ResourceDescriptor(Resource,ResourceKind.Text,version,RegisteredJson.SpiritArtifactsPath,Sha,ResourceSyncPolicy.SyncFromHost,images.Value));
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
    internal EquipmentDrawPiece? Piece(string rule)=>table.Pieces.FirstOrDefault(p=>rule=="Terrias/"+p.LocalId);
    internal string SetName(string set)=>table.Pools.SelectMany(p=>p.Sets).FirstOrDefault(p=>p.Key==set).Value??"—";
    internal static string StatName(string x)=>x switch{"life"=>"生命","magic"=>"魔力","spirit"=>"精神","luck"=>"幸运","perception"=>"感知","speed"=>"速度",
        "max-magic"=>"意图能量上限","extraordinary"=>"超凡",_=>x};
    internal static void ShowStats(IReadOnlyList<EquipmentStatRoll> stored,Action<string> label)
    {
        if(stored.Count==0)return;
        var first=stored[0];label("主词条　"+StatName(first.Stat)+" +"+first.Amount);
        if(stored.Count>1)label("副词条　"+string.Join("、",stored.Skip(1).Select(r=>StatName(r.Stat)+" +"+r.Amount)));
    }
}
