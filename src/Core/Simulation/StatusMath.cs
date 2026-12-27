using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Simulation;

namespace Aura.Core.Simulation;

// Build 27595138. The delayed effects below run at draw, death or round boundaries where this simulator stops.
internal static class StatusMath
{
    private static (int limit,string attribute,int adjustment,bool percent) Modifier(string id)=>id switch
    {
        "buff_elements"=>(9999,"",0,false),
        "buff_extraordinary"=>(99999,"PercentDamage",1,true),
        "buff_burn"=>(49,"",0,false),
        "buff_toxin"=>(999999,"",0,false),
        "buff_evergreen"=>(9999,"",0,false),
        "buff_rebirth"=>(9999,"",0,false),
        "buff_cycle"=>(5,"",0,false),
        "buff_SpellNextPower2Draw2"=>(10,"",0,false),
        "buff_keenedge"=>(9999,"DefaultDamage",1,false),
        "buff_weak"=>(9999,"DefaultDamage",-1,false),
        "buff_resilient"=>(9999,"AttackedDefaultDamage",-1,false),
        "buff_vulnerability"=>(999,"AttackedPercentDamage",10,true),
        "buff_impregnable"=>(8,"AttackedPercentDamage",-10,true),
        "buff_degrade"=>(6,"PercentDamage",-10,true),
        _=>(0,"",0,false)
    };

    // Only the audited queue that runs at EndRound may be ignored during a direct play.
    // This does not model adding the status, consuming its queue, or crossing a turn boundary.
    internal static bool DeferredQueue(string id,int upper,string script)=>
        id=="buff_timelock"&&upper==999&&script.Length<=4096&&
        string.Equals(Aura.Foundation.Storage.AtomicFileStore.Key(string.Concat(script.Where(c=>!char.IsWhiteSpace(c)))),
            "AD6EB00F556ECCAB18B006A610BB1FE9C7B3A3F05561CCEC507FD930E83B3391",StringComparison.OrdinalIgnoreCase);
    internal static bool Known(string id)=>Modifier(id).limit>0;
    internal static bool Supported(string id,int upper,int onUse,int onHit)=>
        Known(id)&&upper==Modifier(id).limit&&onUse==0&&onHit==0;
    internal static int Level(VisibleUnit unit,string id)=>unit.Buffs.FirstOrDefault(b=>b.Id==id)?.Stacks??0;
    // CommonCardItem and AttackCardItem both raise ActionAfter once, after the entire UseCount loop.
    internal static int ElementsGain(VisibleUnit actor)=>
        ElementsGain(Level(actor,"buff_elements"),Level(actor,"buff_extraordinary"));
    internal static int ElementsGain(int elements,int current)=>
        Math.Min(2*Math.Min(9999,elements),Math.Max(0,99999-current));
    internal static void Apply(Dictionary<string,VisibleUnit> units,Dictionary<string,UnitRule> factors,string id,
        string status,int amount,bool clear,int explicitLimit=0)
    {
        var unit=units[id];var spec=Modifier(status);
        int before=Level(unit,status);
        int limit=spec.limit>0?spec.limit:explicitLimit;
        int after=clear?0:(int)Math.Clamp((long)before+amount,0,Math.Max(before,limit));
        if(after==before)return;
        var buffs=unit.Buffs.Where(b=>b.Id!=status).ToList();
        if(after>0)buffs.Add(new VisibleBuff(status,after));
        units[id]=new VisibleUnit(id,unit.Name,unit.Side,unit.Health,unit.MaxHealth,unit.Shield,unit.Active,buffs,unit.SelectableByCard);
        if(spec.attribute.Length==0)return;
        // Captured variables already include the existing modifier. Replace just this contribution.
        var rule=factors[id];
        float Attribute(int level)=>spec.adjustment*level/(spec.percent?100f:1f);
        float next=rule.Get(spec.attribute,spec.percent?1:0)-Attribute(before)+Attribute(after);
        factors[id]=rule.WithValue(spec.attribute,next);
    }
}
