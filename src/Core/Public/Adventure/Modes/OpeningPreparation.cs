using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;

namespace Aura.Core.Api.Adventure.Modes
{
    /// <summary>Per-member choices taken after the native career and starting attributes are fixed.</summary>
    public sealed class OpeningPreparation
    {
        public int DeckSize { get; }
        public int OriginPoints { get; }
        public IReadOnlyDictionary<int,int> BlessingsPerTier { get; }
        public IReadOnlyList<string> ExcludedCardMarkers { get; }
        public IReadOnlyList<string> ExcludedBlessings { get; }
        public OpeningStory? Story { get; private set; }
        public bool ShouldSerializeStory() => Story != null;
        public OpeningPreparation WithStory(OpeningStory story)
        { var copy=(OpeningPreparation)MemberwiseClone(); copy.Story=story; return copy; }
        public OpeningPreparation(int deckSize,int originPoints,IReadOnlyDictionary<int,int> blessingsPerTier,
            IEnumerable<string>? excludedCardMarkers=null,IEnumerable<string>? excludedBlessings=null)
        {
            DeckSize=deckSize;OriginPoints=originPoints;
            BlessingsPerTier=new ReadOnlyDictionary<int,int>(blessingsPerTier.OrderBy(p=>p.Key).ToDictionary(p=>p.Key,p=>p.Value));
            ExcludedCardMarkers=Array.AsReadOnly((excludedCardMarkers??Array.Empty<string>()).Distinct(StringComparer.Ordinal).OrderBy(s=>s,StringComparer.Ordinal).ToArray());
            ExcludedBlessings=Array.AsReadOnly((excludedBlessings??Array.Empty<string>()).Distinct(StringComparer.Ordinal).OrderBy(s=>s,StringComparer.Ordinal).ToArray());
        }

        [RegistrationConstructor]
        private OpeningPreparation(int deckSize,int originPoints,IReadOnlyDictionary<int,int> blessingsPerTier,
            IEnumerable<string>? excludedCardMarkers,IEnumerable<string>? excludedBlessings,OpeningStory? story)
            : this(deckSize,originPoints,blessingsPerTier,excludedCardMarkers,excludedBlessings)
        {Story=story;}
    }

    /// <summary>Numbered native dialogue pages shown after every present member has completed preparation.</summary>
    public sealed class OpeningStory
    {
        public RouteDialogue Pages { get; }
        public bool ContinueIfUnavailable { get; }
        public OpeningStory(RouteDialogue pages, bool continueIfUnavailable = false)
        { Pages = pages; ContinueIfUnavailable = continueIfUnavailable; }
    }

    public enum OpeningState { Editing, Authorized, Committed, Inherited }
    public sealed class OpeningCandidate
    {
        public string Id { get; }
        public string Name { get; }
        public int Tier { get; }
        public string Description { get; }
        public string Pack { get; }
        public string PackName { get; }
        public string Provider { get; }
        public string Type { get; }
        public string Tags { get; }
        public string Cost { get; }
        public int Rarity { get; }
        public string Summary { get; }
        public string Emphasis { get; }
        public string Explanation { get; }
        public string OtherFace { get; }
        public bool Curse { get; }
        internal OpeningCandidate(string id,string name,int tier):this(id,name,tier,"","","","","","","",0){}
        /// <summary>Static display data in the current game language. Pack and Provider are stable keys.</summary>
        public OpeningCandidate(string id,string name,int tier,string description,string pack,string packName,
            string provider,string type,string tags,string cost,int rarity,string summary="",string explanation="",string otherFace="",bool curse=false,string emphasis="")
        {
            Id=id;Name=name;Tier=tier;Description=description;Pack=pack;PackName=packName;
            Provider=provider;Type=type;Tags=tags;Cost=cost;Rarity=rarity;
            Summary=summary;Explanation=explanation;OtherFace=otherFace;Curse=curse;Emphasis=emphasis;
        }
    }
    public sealed class OpeningOrigin
    {
        public string Name { get; }
        public int Current { get; }
        public int Maximum { get; }
        public int Room=>Math.Max(0,Maximum-Current);
        internal OpeningOrigin(string name,int current,int maximum){Name=name;Current=current;Maximum=maximum;}
    }
    public sealed class OpeningForm
    {
        public string Mode { get; }
        public string Save { get; }
        public string Player { get; }
        public string Revision { get; }
        public string? Intent { get; }
        public string Detail { get; }
        public OpeningPreparation Rules { get; }
        public OpeningState State { get; }
        public bool ChooseDeck { get; }
        public bool ChooseOrigins { get; }
        public bool ChooseBlessings { get; }
        public IReadOnlyList<string> Packs { get; }
        public IReadOnlyList<OpeningCandidate> Cards { get; }
        public IReadOnlyList<OpeningCandidate> Blessings { get; }
        public IReadOnlyList<OpeningOrigin> Origins { get; }
        public int AvailablePoints=>ChooseOrigins?(int)Math.Min(Rules.OriginPoints,Origins.Sum(o=>(long)o.Room)):0;
        internal OpeningForm(string mode,string save,string player,string revision,string? intent,string detail,OpeningPreparation rules,
            OpeningState state,bool deck,bool origin,bool bless,IEnumerable<string> packs,IEnumerable<OpeningCandidate> cards,IEnumerable<OpeningCandidate> blessings,IEnumerable<OpeningOrigin> origins)
        {
            Mode=mode;Save=save;Player=player;Revision=revision;Intent=intent;Detail=detail;Rules=rules;State=state;
            ChooseDeck=deck;ChooseOrigins=origin;ChooseBlessings=bless;Packs=Array.AsReadOnly(packs.ToArray());Cards=Array.AsReadOnly(cards.ToArray());
            Blessings=Array.AsReadOnly(blessings.ToArray());Origins=Array.AsReadOnly(origins.ToArray());
        }
    }
    public sealed class OpeningSelection
    {
        public IReadOnlyList<string> Cards { get; }
        public IReadOnlyDictionary<string,int> OriginAdds { get; }
        public IReadOnlyList<string> Blessings { get; }
        public OpeningSelection(IEnumerable<string> cards,IReadOnlyDictionary<string,int> origins,IEnumerable<string> blessings)
        {Cards=Array.AsReadOnly(cards.ToArray());OriginAdds=new ReadOnlyDictionary<string,int>(origins.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal));
         Blessings=Array.AsReadOnly(blessings.ToArray());}
    }
    public interface IOpeningPreparationApi
    {
        Result<OpeningForm> GetOpening(ScopeRef adventure);
        /// <summary>Submits the local player's complete draft. GetOpening reports the host's durable outcome for this intent.</summary>
        Result<Unit> SubmitOpening(ScopeRef adventure,string originalRevision,OpeningSelection selection,string intent);
    }
}
