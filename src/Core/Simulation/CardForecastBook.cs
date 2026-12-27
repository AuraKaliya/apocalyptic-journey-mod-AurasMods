using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json;

namespace Aura.Core.Simulation;

internal sealed class ForecastProgram
{
    internal readonly string Source,Note;
    internal readonly SimEffect[] Effects;
    internal ForecastProgram(string source,string note,SimEffect[] effects)
    {Source=source;Note=note;Effects=effects;}
}

internal sealed class CardForecastBook
{
    private readonly Dictionary<string,(SessionAccess owner,string identity,ForecastProgram program)> entries=new(StringComparer.Ordinal);
    internal int Revision {get;private set;}
    internal Func<string,string,bool,bool>? OwnsDefinition;
    internal void OnDefinitionsChanged()=>Revision++;
    internal ICardForecastApi Bind(SessionAccess owner)=>new Publisher(this,owner);

    internal BattleRules Freeze(IReadOnlyList<VisibleHandCard> hand,BattleRules input)
    {
        Dictionary<string,CardRule>? updated=null;
        foreach(var card in hand)
        {
            if(!entries.TryGetValue(card.DefinitionId,out var found)||!found.owner.IsActive||
                OwnsDefinition?.Invoke(found.owner.Provider.Value,card.DefinitionId,false)==false)continue;
            var rule=input.Cards[card.InstanceId];
            // Never replace a parsed native program or execute provider code inside a branch.
            if(rule.Gap==null||rule.Gap==CardRule.Deferred||rule.Script.Trim()!="CS.Aura.Core.Combat.Careers.CareerScriptBridge.Use(self);")continue;
            updated??=input.Cards.ToDictionary(x=>x.Key,x=>x.Value,StringComparer.Ordinal);
            updated[card.InstanceId]=rule.WithForecast(found.program);
        }
        return updated==null?input:new BattleRules(input.Issuer,input.Strength,input.Perceive,input.FriendlyShieldFactor,
            updated,input.Units,input.WorkUseCount,input.Work,input.SeatPowerCap);
    }

    private sealed class Publisher:ICardForecastApi
    {
        private readonly CardForecastBook book;
        private readonly SessionAccess access;
        internal Publisher(CardForecastBook book,SessionAccess access){this.book=book;this.access=access;}

        public Result<Unit> Register(string version,IReadOnlyList<CardForecast> cards)
        {
            var ready=access.CheckContentControl();if(!ready.IsSuccess)return ready;
            string provider=access.Provider.Value;
            bool Owns(string key,bool status=false)=>!string.IsNullOrWhiteSpace(key)&&key.Length<=180&&
                key.StartsWith(provider+"_",StringComparison.Ordinal)&&book.OwnsDefinition?.Invoke(provider,key,status)!=false;
            bool Reference(string key)=>key!=null&&(key.Length==0||Owns(key,true)||StatusMath.Known(key));
            bool Valid(ForecastInstruction op)=>op!=null&&Enum.IsDefined(typeof(ForecastEffect),op.Effect)&&
                Enum.IsDefined(typeof(ForecastTarget),op.Target)&&op.BaseValue is >=0 and <=100000&&op.Divisor is >=1 and <=1000&&
                Reference(op.SourceStatus)&&Reference(op.SecondStatus)&&Reference(op.Status)&&
                (op.Effect is ForecastEffect.AddStatus or ForecastEffect.ClearStatus?op.Status.Length>0&&op.Limit is >=1 and <=1000000:op.Status.Length==0)&&
                (op.Effect!=ForecastEffect.Power||op.Target==ForecastTarget.Self);
            if(string.IsNullOrWhiteSpace(version)||version.Length>48||cards==null)
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"请提供有效的试算版本和牌面规则。");
            CardForecast[] frozen;
            using(ExecutionGuard.Restrict(access))frozen=cards.Take(513).ToArray();
            ready=access.CheckContentControl();if(!ready.IsSuccess)return ready;
            if(frozen.Length is <1 or >512)return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"一次请提供 1 到 512 条规则。");
            var additions=new Dictionary<string,(SessionAccess,string,ForecastProgram)>(StringComparer.Ordinal);
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var card in frozen)
            {
                if(card==null||!Owns(card.Definition)||!seen.Add(card.Definition)||string.IsNullOrWhiteSpace(card.Note)||
                   card.Note.Length>256||card.Instructions.Count is <1 or >24||!card.Instructions.All(Valid))
                    return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"牌面声明的来源、对象或数值无效。");
                string key=version+"\n"+JsonConvert.SerializeObject(card);
                if(book.entries.TryGetValue(card.Definition,out var old))
                {
                    if(old.owner!=access||old.identity!=key)return Result<Unit>.Failure(CoreErrorCode.Conflict,"该牌已有不同的试算规则。");
                    continue;
                }
                var program=new ForecastProgram(provider+" "+version,card.Note,card.Instructions.Select(Compile).ToArray());
                additions.Add(card.Definition,(access,key,program));
            }
            if(additions.Count==0)return ready;
            foreach(var item in additions)book.entries.Add(item.Key,item.Value);
            book.Revision++;
            access.OnClose(()=>{foreach(var id in additions.Keys)book.entries.Remove(id);book.Revision++;});
            return ready;
        }

        private static SimEffect Compile(ForecastInstruction op)
        {
            var kind=op.Effect switch
            {
                ForecastEffect.Damage=>SimEffectKind.Damage,ForecastEffect.Heal=>SimEffectKind.Heal,
                ForecastEffect.Shield=>SimEffectKind.Shield,ForecastEffect.Power=>SimEffectKind.Power,
                ForecastEffect.AddStatus=>SimEffectKind.Stack,_=>SimEffectKind.Clear
            };
            return new SimEffect(kind,op.BaseValue,op.Target==ForecastTarget.Selected?SimulationTarget.Selected:SimulationTarget.Self,
                group:op.Target==ForecastTarget.Enemies?SimGroup.Enemies:SimGroup.One,status:op.Status,
                scale:op.SourceStatus.Length==0?SimScale.Flat:SimScale.Stacks,sourceStatus:op.SourceStatus,
                secondStatus:op.SecondStatus,divisor:op.Divisor,fromTarget:op.FromSelected,limit:op.Limit);
        }
    }
}
