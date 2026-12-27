using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Terrias.Presentation;

namespace Terrias.Companions;

/// <summary>All four chapters share a single read of the local player's persistent familiars.</summary>
internal static class FamiliarArchive
{
    private const string Folder="ModResource/Images/Partner/Terrias/";
    private static readonly (string Partner,string Key,string File,string Face,string Portrait)[] Illustrations=
    {
        ("Terrias_terrias_dusk","Dusk","dusk",
            "b23aa320c658c7a9400c8f350b030ddc87f1573ffa5de822bfc582eb63778ccb",
            "150a99c324b9c28611fb715dce6d224299d183b8fa7d5ba49b015707df5b6aa9"),
        ("Terrias_terrias_star_clay_doll","StarClay","RenKui",
            "e3b9b39ffd80938a81e897db01b5a859d23c992e0949c5be59fbd463ade22a22",
            "7536432f8338087c6a6011d7426d50dbac2bd8192962e7bd1f76b6b6c57b019f"),
        ("Terrias_terrias_sandrone_cat","SandroneCat","桑多涅喵",
            "715f449023227286d741196c61a9630deb7c0d2791994b34bbabc0c9d20fb608",
            "f0d25697e31788e0624a6093e2551f1d4b06e2786dfc972d21102fb197c0e0e3")
    };

    internal static Result<Unit> Register(ICoreSession session,ScopeRef scope,IFamiliarTrainingApi training,IResourceApi resources)
    {
        var archives=session.GetService<ILibraryArchiveApi>();
        if(!archives.IsSuccess)return Result<Unit>.Failure(archives.Error);
        var catalog=session.GetService<IContentApi>();
        if(!catalog.IsSuccess)return Result<Unit>.Failure(catalog.Error);
        PublishedResourceRef? Publish(string partner,ResourceUse use,string id,string file,string digest)
        {
            var descriptor=new ResourceDescriptor(id,ResourceKind.Image,new Version(1,0,0),
                Folder+file+".png",digest,ResourceSyncPolicy.SyncFromHost).WithUsage(use,partner,ResourceVisibility.Internal);
            var pin=new PublishedResourceRef(new ResourceId(session.Provider,id),descriptor.Version,digest);
            resources.RegisterResource(descriptor);
            return pin;
        }
        var art=Illustrations.ToDictionary(i=>i.Partner,i=>(
            Avatar:Publish(i.Partner,ResourceUse.FamiliarAvatar,"Archive."+i.Key+"Avatar",i.File+"_choice",i.Face),
            Portrait:Publish(i.Partner,ResourceUse.FamiliarPortrait,"Archive."+i.Key+"Portrait",i.File,i.Portrait)),StringComparer.Ordinal);
        CharacterAppearance Portrait(string partner)
        {
            art.TryGetValue(partner,out var images);
            return new CharacterAppearance(partner,ResourceUse.FamiliarPortrait,published:images.Portrait);
        }
        var house=new FamiliarHouse(scope,training,catalog.Value,resources,Portrait);
        house.RegisterIcons(session);
        var installed=house.Register(session);
        if(!installed.IsSuccess)return installed;
        var book=new ArchiveBook(FamiliarHouse.Bundle,FamiliarHouse.Prefab,
            new[]{"Roster","Growth","Blessings","Rebirth"},order:2)
            .WithHousePanel(house.Open,()=>house.Visible,house.Dismiss)
            .AtHouse(CompanionEntrances.House);
        var archive=archives.Value.Register(new LibraryArchive("Familiars",CompanionEntrances.Cottage,"搜索使魔",
            new[]{"全部使魔","待选祝福","已重生","可重生"},new[]{"默认顺序","等级降序","资质降序","按名称"},()=>
            {
                var read=training.GetOwnRoster(scope,"Terrias/Familiars");
                if(!read.IsSuccess)return Result<ArchiveQuery>.Failure(read.Error);
                var text=new ArchiveText(catalog.Value,scope);
                var rows=read.Value.Members.Select(c=>
                {
                    var native=catalog.Value.ResolveNative(ContentKind.Partner,c.Partner,scope);
                    var record=native.IsSuccess?native.Value:null;
                    art.TryGetValue(c.Partner,out var images);
                    var face=new CharacterAppearance(c.Partner,ResourceUse.FamiliarAvatar,published:images.Avatar);
                    var portrait=Portrait(c.Partner);
                    string note="已获 "+c.Blessings.Count+" 项祝福"+(c.Pending==null?"":"    ·    有待选祝福");
                    string identity=c.Name+"\n等级 "+c.Level+"\n"+(c.Pending==null?"祝福 "+c.Blessings.Count+" 项":"待选祝福");
                    var line=new ArchiveLine(c.Partner,c.Name,identity,note,null,null,
                        ()=>Describe(c,record,text)).WithAppearance(face,portrait);
                    return (Member:c,Line:line,Species:record?.Name??"");
                }).ToArray();
                return Result<ArchiveQuery>.Success((query,filter,sort)=>
                {
                    string key=query.Trim();
                    var found=rows.Where(r=>(filter==0 || (filter==1?FamiliarHouse.Pending(r.Member):filter==2?r.Member.Rebirths>0:FamiliarHouse.Eligible(r.Member))) &&
                        (r.Line.Name.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0 ||
                         r.Species.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0));
                    if(sort==1)found=found.OrderByDescending(r=>r.Member.Level);
                    if(sort==2)found=found.OrderByDescending(r=>r.Member.Aptitude);
                    if(sort==3)found=found.OrderBy(r=>r.Line.Name,StringComparer.CurrentCulture);
                    return found.Select(r=>r.Line).ToArray();
                });
            },book));
        return archive;
    }
    private static ArchiveDetails Describe(TrainedFamiliar c,ContentSnapshot? record,ArchiveText text)
    {
        string description=text.Plain(record?.Description??"");
        string trait=text.Skill(record?.Localize("Passive1")??"","被动");
        if(trait.Length>0)description=description.Length>0?description+"\n\n"+trait:trait;
        string List(IEnumerable<FamiliarBlessingOption> blessings)=>
            string.Join("\n\n",blessings.Select(b=>FamiliarHouse.BlessingName(b)+"　"+text.Plain(b.Description)));
        string progress=c.Pending!=null?"可选择 "+c.Pending.AtLevel+" 级"+(c.Pending.IsFinal?"最终":"成长")+"祝福。":
            c.Blessings.Count<3?"使魔在 2、4、6 级各可选择一项成长祝福。":
            c.Blessings.Count==3?"达到 8 级后，可选择一项最终祝福。":"已完成本轮祝福选择。";
        bool eligible=FamiliarHouse.Eligible(c);
        var values=new Dictionary<string,string>
        {
            ["ChoiceId"]=c.PendingUnavailable==null?c.Pending?.Id??"":"",["Eligible"]=eligible?"1":"0",
            ["Level"]="Lv. "+c.Level,
            ["Aptitude"]="资质    "+c.Aptitude,
            ["Experience"]=c.ExperienceNeeded==0?"已满级":"经验    "+c.Experience+" / "+c.ExperienceNeeded,
            ["Rebirths"]="重生    "+c.Rebirths+" 次",
            ["Description"]=description.Length==0?"使魔资料暂不可用":description,
            ["Progress"]=progress+(c.Blessings.Count<3?"达到 8 级后，可选择该使魔的最终祝福。":""),
            ["Blessings"]=c.Blessings.Count==0?"尚未获得祝福。达到 2 级后可选择首项成长祝福。":List(c.Blessings),
            ["Pending"]=c.PendingUnavailable??(c.Pending==null?"当前没有待选祝福。":List(c.Pending.Options)),
            ["Requirement"]=eligible?"已达到 10 级，并已完成所有祝福选择。":
                "达到 10 级并完成所有祝福选择    ·    当前 "+c.Level+" 级",
            ["Rebirth"]="保留使魔的名字，重新确定资质。等级回到 1 级，清空本轮经验与祝福，重生次数增加 1 次。"
        };
        for(int i=0;i<4;i++)
            values["Stage"+i]=c.Pending?.AtLevel==(i+1)*2?"待选择":
                i<c.Blessings.Count?"已获得":i==3?"最终祝福":"成长祝福";
        return new ArchiveDetails(values);
    }
}
