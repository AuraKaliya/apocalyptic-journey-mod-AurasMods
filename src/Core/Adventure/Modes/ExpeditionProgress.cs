using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;

namespace Aura.Core.Adventure.Modes;

// Projections carry counts, never another player's offers, physical inventory or drafts.
internal sealed class ExpeditionProgress
{
    public int Floor,Ready,Total;
    public string Stage="sync",Run="",ReadyKey="";
    public string[] Penalties=Array.Empty<string>();
    public ExpeditionDecision[] Rows=Array.Empty<ExpeditionDecision>();
    public ExpeditionDeferredCard[] Deferred=Array.Empty<ExpeditionDeferredCard>();
    public string DeferredKey="";
    public bool DeferredAllowed;
    internal bool Pending=>Stage!="map";
    internal static bool Outstanding(ExpeditionDecision d,string[] present,int floor)=>
        d.Accepted&&present.Any(id=>d.Members.Contains(id)&&!d.Proofs.ContainsKey(id))||
        !d.SharedApplied&&(d.Hazard||present.Contains(d.Owner)&&(d.Accepted||d.Reselect||d.Floor==floor));

    internal static ExpeditionDecision? Shock(IEnumerable<ExpeditionDecision> rows,string[] present,int floor)=>
        rows.Where(d=>d.Hazard&&Outstanding(d,present,floor)).OrderBy(d=>d.Floor).ThenBy(d=>d.Position).FirstOrDefault();

    internal static ExpeditionProgress Read(ExpeditionChoiceBook book,ExpeditionFloor floor,string[] members,bool opened,int endless,int milestone)
    {
        var result=new ExpeditionProgress{Run=floor.Run,Floor=floor.Floor,Total=members.Length};
        if(members.Length==0)return result;
        if(!opened){result.Stage="opening";return result;}
        var rows=book.Rows.Values;
        var shock=Shock(rows,members,floor.Floor);
        if(shock!=null)
        {
            result.Stage="shock";
            result.Ready=members.Count(p=>shock.Proofs.ContainsKey(p)||shock.Accepted&&!shock.Members.Contains(p));
            return result;
        }
        if(floor.Floor<endless&&!rows.Any(r=>r.Hazard&&r.Key=="floor"&&r.Floor==floor.Floor))return result;
        result.Ready=members.Count(p=>!rows.Any(r=>r.Owner==p&&Outstanding(r,members,floor.Floor))&&
            (floor.Floor<milestone||rows.Any(r=>r.Owner==p&&r.Floor==floor.Floor&&r.SharedApplied)));
        result.Stage=result.Ready==result.Total?"map":"milestone";
        return result;
    }
}

internal sealed partial class NativeModes
{
    private ExpeditionProgress remoteProgress=new();
    internal bool InitialExpeditionMap=>ActiveExpedition()!=this||ReadFloor()?.Floor is null or 1;
    internal ExpeditionProgress Progress(ExpeditionFloor f,ExpeditionChoiceBook book)
    {
        var policy=installedPlan!.Expedition!;
        var members=World.VerifiedFinaleMembers();
        var result=ExpeditionProgress.Read(book,f,members,World.CanTravelOpening(true,out _),policy.EndlessFloor,policy.Choices!.FirstMilestone);
        result.Deferred=book.DeferredFor(World.LocalMember);
        if(result.Stage=="opening")result.Ready=World.ReadyOpenings(members);
        if(result.Stage=="shock"&&ExpeditionProgress.Shock(book.Rows.Values,members,f.Floor) is {Accepted:false} row)
        {
            var roles=members.Select(AdventureModeService.OriginalExpeditionRole).ToArray();
            if(roles.Any(r=>!ReadyForCosts(row,r))) result.Penalties=new[]{"?"};
            else result.Penalties=row.Pool.Where(o=>o.Terms.Any(t=>t.MissingPressure>0)&&
                roles.Any(r=>ExpeditionGrant.MissingFor(r!,o.Terms)>0)).Select(o=>o.Id).ToArray();
        }
        return result;
    }
    private ExpeditionProgress LocalProgress(ExpeditionFloor f)
    {
        if(!World.IsRemote)return Progress(f,ChoiceBook(f));
        return replicaChoicesScope.Equals(World.ActiveScope)&&remoteProgress.Run==f.Run&&remoteProgress.Floor==f.Floor?remoteProgress:new ExpeditionProgress();
    }
}
