using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions
{
    /// <summary>The native Partner and its exact Bless row. A placeholder is removed from the original role only after the host has verified its source.</summary>
    public sealed class FamiliarSpecies
    {
        public string Id {get;}
        public string Partner {get;}
        public string Blessing {get;}
        public bool Placeholder {get;}
        public string? ArchivePlan {get;private set;}
        public string? ArchiveName {get;private set;}
        public FamiliarSpecies WithArchive(string localPlan,string displayName)=>
            new FamiliarSpecies(Id,Partner,Blessing,Placeholder){ArchivePlan=localPlan,ArchiveName=displayName};
        public FamiliarSpecies(string id,string partner,string blessing,bool placeholder=false)
        {Id=id;Partner=partner;Blessing=blessing;Placeholder=placeholder;}
    }

    public sealed class FamiliarChoice
    {
        public string Partner {get;}
        public string Blessing {get;}
        public OwnerRef Player {get;}
        public bool SourceAvailable {get;}
        public string OriginalOperation {get;}
        internal FamiliarChoice(string partner,string blessing,OwnerRef player,bool sourceAvailable,string original)
        {Partner=partner;Blessing=blessing;Player=player;SourceAvailable=sourceAvailable;OriginalOperation=original;}
    }

    /// <summary>Resolves the original player's real preparation selection in an adventure, including a restored adventure.</summary>
    public interface IFamiliarSelectionApi
    {
        Result<Revision> Register(FamiliarSpecies species);
        Result<Revision> Update(FamiliarSpecies species,Revision expected);
        Result<Unit> Withdraw(string id,Revision expected);
        Result<FamiliarChoice> GetOwnChoice(ScopeRef adventure);
    }
}
