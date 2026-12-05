using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Adventure.Modes
{
    /// <summary>A personal new-game request. Null inherits the original slot. An empty list explicitly clears it.</summary>
    public sealed class OrdinaryStartChoice
    {
        public const string Random="?";
        public string? Career {get;}
        public string? Familiar {get;}
        public IReadOnlyList<string>? Deck {get;}
        public IReadOnlyList<string>? Relics {get;}
        public OrdinaryStartChoice(string? career=null,string? familiar=null,IEnumerable<string>? deck=null,IEnumerable<string>? relics=null)
        {
            Career=career;Familiar=familiar;Deck=deck==null?null:Array.AsReadOnly(deck.ToArray());
            Relics=relics==null?null:Array.AsReadOnly(relics.ToArray());
        }
    }

    public sealed class OrdinaryStartForm
    {
        public string Save {get;}
        public long Revision {get;}
        public bool Editable {get;}
        public OrdinaryStartChoice Accepted {get;}
        public IReadOnlyDictionary<StartSlot,IReadOnlyList<OpeningCandidate>> Catalog {get;}
        internal OrdinaryStartForm(string save,long revision,bool editable,OrdinaryStartChoice accepted,
            IReadOnlyDictionary<StartSlot,IReadOnlyList<OpeningCandidate>> catalog)
        {Save=save;Revision=revision;Editable=editable;Accepted=accepted;Catalog=catalog;}
    }

    /// <summary>Only affects a new player in the ordinary adventure. Each player controls their own draft and random reveal.</summary>
    public interface IOrdinaryStartApi
    {
        bool IsAvailable(ScopeRef lobby);
        Result<IDisposable> Observe(ScopeRef lobby,Action changed);
        Result<OrdinaryStartForm> GetOwnStart(ScopeRef lobby);
        Result<NetworkTicket?> Submit(ScopeRef lobby,string save,long expected,OrdinaryStartChoice choice,string intent);
    }
}
