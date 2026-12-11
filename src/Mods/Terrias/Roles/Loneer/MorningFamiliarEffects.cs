using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Operations;

namespace Terrias.Roles;

internal sealed partial class LoneerMorning
{
    private void WithOriginalEffects(ICareerBoardTurn t,string name,Action<ICareerBoardTurn,IReadOnlyList<FamiliarRunEffect>> apply)
    {
        if(t is not ICareerLocalBody body)return;
        IReadOnlyList<FamiliarRunEffect>? rows=null;
        body.ContinueWhenReady(name,next=>
        {
            var read=training.GetRunEffects(next.Battle,"Terrias/Familiars");
            if(!read.IsSuccess)
            {
                if(read.Error.Code==CoreErrorCode.SourceUnavailable)return false;
                throw new InvalidOperationException(read.Error.Message);
            }
            rows=read.Value;
            return true;
        },next=>apply(next,rows!));
    }

    private sealed class CycleBody
    {
        internal int Maximum;
        internal bool HadShape;
        internal CycleBody(ICareerBoardTurn t){Maximum=t.MaxHealth;HadShape=t.Buff(Row+"star_clay_body")>0;}
    }

    private void FirstActionResource(ICareerBoardTurn t)
    {
        var original=new CycleBody(t);
        WithOriginalEffects(t,"FamiliarFirstResource",(next,rows)=>
        {
            foreach(var e in rows.Where(e=>e.Kind=="FirstActionResource"&&e.Amount>0))
            {
                if(e.Value=="starlight"||e.Value==Light)Starlight(next,e.Amount,rows,original);
                else if(e.Value.Length!=0)next.AddBuff(e.Value,e.Amount);
            }
        });
    }

    private void CompleteFamiliarCadence(ICareerBoardTurn t)
    {
        WithOriginalEffects(t,"FamiliarCadence",(next,rows)=>
        {
            foreach(var e in rows.Where(e=>e.Kind=="StarScoreCadenceRandomOverture"))
                for(int i=0;i<e.Amount;i++)
                {
                    var pick=Pick(next,"FamiliarOverture/"+e.Blessing+"/"+e.Index+"/"+i,new[]{"S","U","T"});
                    if(pick.Length!=0)next.Give(NoteCard(pick[0]));
                }
        });
    }

    private static int Parameter(FamiliarRunEffect e,string key,int fallback)
        =>e.Parameters.TryGetValue(key,out var text)&&int.TryParse(text,NumberStyles.Integer,CultureInfo.InvariantCulture,out int value)?value:fallback;

    private static void ApplyStarlightCycle(ICareerBoardTurn t,CycleBody original,IReadOnlyList<FamiliarRunEffect> effects)
    {
        foreach(var e in effects)
        {
            if(e.Kind=="StarlightCycleBuffs")
            {
                t.AddBuff(Row+"solar_radiance",Parameter(e,"solarRadiance",2));
                t.AddBuff(Row+"moonlight",Parameter(e,"moonlight",1));
            }
            if(e.Kind=="StarlightCycleStarClayShape")
            {
                string clay=Row+"star_clay_body";
                if(original.Maximum>Parameter(e,"maxHpThreshold",50))
                {
                    if(!original.HadShape&&t.Buff(clay)==0)t.AddBuff(clay,Math.Max(1,e.Amount));
                    original.HadShape=original.HadShape||t.Buff(clay)>0;
                }
                else
                {
                    int gain=Parameter(e,"maxHpGain",100);
                    if(gain>0&&t is ICareerLocalBody body)
                    {int before=t.MaxHealth;body.IncreaseBodyMaximum(gain);original.Maximum=checked(original.Maximum+t.MaxHealth-before);}
                }
            }
        }
    }
}
