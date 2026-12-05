using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions
{
    /// <summary>Observed from the original enemy when the host admitted this capture. Older individuals can lack this snapshot.</summary>
    public sealed class CapturedForm
    {
        public string Source {get;} public string Definition {get;} public string Variant {get;} public string OriginalUnit {get;}
        public string Name {get;} public string Description {get;} public string Animation {get;}
        public int BaseHp {get;} public int BaseAttack {get;} public int BaseDefense {get;} public int Rarity {get;}
        public IReadOnlyList<string> NativeCards {get;}
        internal CapturedForm(string source,string definition,string variant,string unit,string name,string description,string animation,
            int hp,int attack,int defense,int rarity,IEnumerable<string> cards)
        {Source=source;Definition=definition;Variant=variant;OriginalUnit=unit;Name=name;Description=description;Animation=animation;
         BaseHp=hp;BaseAttack=attack;BaseDefense=defense;Rarity=rarity;NativeCards=Array.AsReadOnly(cards.ToArray());}
    }

    public sealed class CompanionCarryRoster
    {
        public string Collection {get;} public Revision Revision {get;}
        /// <summary>Ordered slots. A null slot is empty. The individual ID belongs to the local owner.</summary>
        public IReadOnlyList<string?> Slots {get;}
        internal CompanionCarryRoster(string collection,long revision,IEnumerable<string?> slots)
        {Collection=collection;Revision=new Revision(revision);Slots=Array.AsReadOnly(slots.ToArray());}
    }
    public interface ICompanionCarryApi
    {
        /// <summary>A null adventure reads the personal default for new adventures. An adventure reads its own roster.</summary>
        Result<CompanionCarryRoster> GetRoster(string collection,ScopeRef? adventure);
        Result<CompanionDevelopmentReceipt> SetRoster(string collection,ScopeRef? adventure,Revision expected,IReadOnlyList<string?> slots,string intent);
    }
}
