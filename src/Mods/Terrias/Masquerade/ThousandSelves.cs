using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Masquerade;

internal static class ThousandSelves
{
    private const string File="thousand_selves",Prefix=MasqueradeIds.Prefix,Carrier=MasqueradeIds.RecordBuff,Archive=MasqueradeIds.ArchiveKey;
    private static readonly string[] Ids={"initial","trace","smile","faces","sorrow","switch","encore","borrow","other","cleanse","gild","change","unity","staff"};
    private static readonly string[] Excluded={Carrier};
    private static readonly CareerStatusFields Vitals=CareerStatusFields.Health|CareerStatusFields.Shield;
    private static readonly CareerStatusFields[] Single={CareerStatusFields.Health,CareerStatusFields.Power,CareerStatusFields.Shield,CareerStatusFields.Buffs};
    internal static Result<Unit> Register(ICoreSession session,ScopeRef runtime)
    {
        var rules=session.GetService<ICareerRuleApi>();if(!rules.IsSuccess)return Result<Unit>.Failure(rules.Error);
        var catalog=session.GetService<IContentApi>();if(!catalog.IsSuccess)return Result<Unit>.Failure(catalog.Error);
        var rows=Ids.Select(id=>(ContentKind.Card,id)).Concat(new[]{(ContentKind.CardPack,"pack"),(ContentKind.Buff,"record")});
        foreach(var (kind,id) in rows)
        {
            var result=catalog.Value.RegisterContent(new ContentDefinition("ThousandSelves."+kind+"."+id,kind,packageRow:new NativeTableRow(File,id)));
            if(result.IsSuccess)continue;
            if(result.Error.Code==CoreErrorCode.SourceUnavailable)
            {
                var table=catalog.Value.GetCardTable(new ContentQuery(runtime,ContentKind.Card));
                if(table.IsSuccess&&table.Value.Rows.Count==0)break;
            }
            return Result<Unit>.Failure(result.Error);
        }
        var registration=rules.Value.Register(new CareerRule(MasqueradeIds.Pack,"1",Array.Empty<string>(),Ids.Select(x=>Prefix+x),Excluded,Excluded,Array.Empty<string>()).WithPersonalRecords(Archive),Run);
        return registration.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(registration.Error);
    }
    private static MasqueradeState? Load(ICareerRecordTurn turn,out string? original,out int layer)
    {
        original=turn.ReadRoleRecord(Archive);layer=0;
        if(original==null)return new MasqueradeState();
        return MasqueradeArchiveCodec.TryDecode(original,turn.AdventureIdentity,turn.Player.Id,out var state,out layer)?state:null;
    }
    private static bool Save(ICareerRecordTurn turn,string? previous,MasqueradeState state,int layer,string? action=null,CareerStatusImage? next=null,
        CareerStatusFields changes=CareerStatusFields.None,string? replacement=null)
    {
        var data=MasqueradeArchiveCodec.Encode(state,turn.AdventureIdentity,turn.Player.Id,layer);
        if(!turn.SubmitRoleRecord(action??turn.RecordAction,Archive,previous,data,next,changes,Excluded,replacement))return false;
        var receipt=turn.GetRoleRecordReceipt(Archive);
        turn.WriteText("面相存档",receipt.Pending==0?"原冒险与玩家角色已核实":"待房主核对 "+receipt.Pending+" 笔");
        turn.WriteText("面相记录","生命 "+(state.Record.Health?.ToString()??"—")+"　能量 "+(state.Record.Power?.ToString()??"—")+
            "　护盾 "+(state.Record.Shield?.ToString()??"—")+"　状态 "+state.Record.BuffCount);
        return true;
    }
    private static void Run(ICareerTurn raw)
    {
        if(raw is not ICareerRecordTurn t)return;
        if(t.Moment==CareerMoment.PersonalRecordSettled&&t.Definition==Archive)
        {var ack=t.GetRoleRecordReceipt(Archive);t.WriteText("面相存档",ack.Pending==0?"原冒险与玩家角色已核实":"待房主核对 "+ack.Pending+" 笔");return;}
        if(t.Moment==CareerMoment.Victory||t.Moment==CareerMoment.Escape){t.SetBattleValue("RecordOpen",0);return;}
        if(t.Moment!=CareerMoment.PersonalRecordReady&&t.Moment!=CareerMoment.BuffChanged&&t.Moment!=CareerMoment.BuffCleared&&
            t.Moment!=CareerMoment.ActionStarted&&t.Moment!=CareerMoment.Card&&t.Moment!=CareerMoment.CardPrepared)return;
        if(t.Moment==CareerMoment.PersonalRecordReady)
        {
            t.SetBattleValue("RecordOpen",1);
            var existing=Load(t,out _,out int level);
            if(existing!=null&&level>0&&t.Buff(Carrier)==0)
            {
                t.SetBattleValue("RestoringRecord",1);
                try{t.AddBuff(Carrier,level);}finally{t.SetBattleValue("RestoringRecord",0);}
            }
            return;
        }
        if(t.Moment==CareerMoment.ActionStarted)
        {
            var play=t.PlayId;
            if(play==null||!t.CardTags.Contains(MasqueradeIds.FacesTag)&&!t.CardTags.Contains(MasqueradeIds.SelvesTag)||
                t.ReadBattleValue("Keywords/"+play)!=0)return;
            t.SetBattleValue("Keywords/"+play,1);
            if(t.CardTags.Contains(MasqueradeIds.FacesTag))t.AddBuff(Carrier,1);
            if(t.CardTags.Contains(MasqueradeIds.SelvesTag))t.Give(MasqueradeIds.Staff,t.AvailableHandSlots>0?CardZone.Hand:CardZone.Discard);
            return;
        }
        if(t.Moment==CareerMoment.BuffChanged||t.Moment==CareerMoment.BuffCleared)
        {
            if(t.Definition!=Carrier||t.ReadBattleValue("RestoringRecord")!=0||t.ReadBattleValue("RecordOpen")==0)return;
            var saved=Load(t,out var rawArchive,out int before);
            if(saved==null)return;
            int level=t.Moment==CareerMoment.BuffCleared?0:t.Buff(Carrier);
            if(level!=before)Save(t,rawArchive,level>0?saved:new MasqueradeState(),level);
            return;
        }
        if(!t.Definition.StartsWith(Prefix,StringComparison.Ordinal))return;
        string id=t.Definition.Substring(Prefix.Length);
        var state=Load(t,out var previous,out int savedLayers);
        int layers=t.Moment==CareerMoment.CardPrepared&&t.ReadBattleValue("RecordOpen")==0?savedLayers:t.Buff(Carrier);
        if(id=="staff")
        {
            int damage=MasqueradeCardRules.StaffDamage(layers,state?.Record);
            if(t.Moment==CareerMoment.CardPrepared)t.SetDamageDisplay(damage);else t.Strike(damage);
            return;
        }
        if(state==null){if(t.Moment==CareerMoment.CardPrepared)t.SetUsable(false);else t.Notice("面相原档无法解析。");return;}
        var live=t.CaptureStatus(Excluded);
        bool Can(string key)=>key switch{
            "switch"=>state.Record.Health.HasValue||state.Record.Shield.HasValue,
            "encore"=>state.Record.Power.HasValue,"borrow"=>state.Record.BuffsRecorded&&Positive(live,state.Record).Any(),
            "other"=>state.Record.BuffsRecorded,"cleanse"=>state.Record.NegativeCount>0,"gild"=>state.CanEnhanceVitals(10)||state.CanEnhancePositiveBuffs,
            "change"=>state.Record.Has(Vitals),"unity"=>t.ReadBattleValue("PeakUsed")==0&&state.Maximum.Has(CareerStatusFields.All),_=>true};
        if(t.Moment==CareerMoment.CardPrepared){t.SetUsable(Can(id));return;}
        if(layers<=0||!Can(id)){t.Notice("当前面相无法执行此操作。");return;}
        string originalAction=t.RecordAction;
        CareerStatusImage? nextStatus=null;CareerStatusFields changes=CareerStatusFields.None;string? replacement=null;
        bool Exchange(ICareerRecordTurn owner,CareerStatusFields f,string? one=null)=>state.Exchange(owner.CaptureStatus(Excluded),f,
            value=>{nextStatus=value;changes=f;return true;},one);
        bool Store(ICareerRecordTurn owner,bool changed,int draw=0)
        {
            if(!changed)return false;
            if(!Save(owner,previous,state,owner.Buff(Carrier),originalAction,nextStatus,changes,replacement))return false;
            if(draw>0)owner.Draw(Math.Min(draw,owner.AvailableHandSlots));
            return true;
        }
        void Pick(IEnumerable<ChoiceOption> options,Func<ICareerRecordTurn,string,bool> selected,int draw=0)
        {
            var choices=options.ToArray();if(choices.Length==0)return;
            t.Choose("选择面相",choices,false,(next,choice)=>{
                if(next is not ICareerRecordTurn owner||choice==null||!choices.Any(c=>c.Id==choice)||owner.Buff(Carrier)<=0)return;
                if(owner.ReadRoleRecord(Archive)!=previous){owner.Notice("面相记录已变化，请重新选择。");return;}
                Store(owner,selected(owner,choice),draw);
            });
        }
        string Compare(CareerStatusFields field,bool swap)
        {
            string Show(CareerStatusImage image)=>field switch
            {
                CareerStatusFields.Health=>image.Health?.ToString()??"—",
                CareerStatusFields.Power=>image.Power?.ToString()??"—",
                CareerStatusFields.Shield=>image.Shield?.ToString()??"—",
                _=>image.BuffsRecorded?image.Buffs.Count+" 种":"—"
            };
            var current=Show(live);var saved=Show(state.Record);
            return Label(field)+(swap?"　自身 "+current+" → "+saved+"　记录 "+saved+" → "+current:
                "　记录 "+saved+" → "+current);
        }
        switch(id)
        {
            case "initial":Store(t,state.Capture(live,CareerStatusFields.All));break;
            case "trace":Pick(Single.Select(f=>new ChoiceOption(f.ToString(),Compare(f,false))),(owner,s)=>state.Capture(owner.CaptureStatus(Excluded),Parse(s)));break;
            case "smile":Store(t,state.CaptureVitals(live,MasqueradeCardRules.SmilePeakIncrease));break;
            case "faces":Store(t,state.CaptureBuffs(live,MasqueradeCardRules.BuffIncrease));break;
            case "sorrow":if(state.Capture(live,CareerStatusFields.Power))Store(t,true,state.Maximum.Power??0);break;
            case "switch":Pick(Single.Where(f=>(f&Vitals)!=0&&state.Record.Has(f)).Select(f=>new ChoiceOption(f.ToString(),Compare(f,true))),(owner,s)=>Exchange(owner,Parse(s)));break;
            case "encore":Store(t,Exchange(t,CareerStatusFields.Power));break;
            case "borrow":Pick(Positive(live,state.Record).Select(b=>new ChoiceOption(b.Id,b.Name+"　当前 "+live.BuffLevel(b.Id)+"　记录 "+state.Record.BuffLevel(b.Id))),
                (owner,s)=>Exchange(owner,CareerStatusFields.Buffs,s),2);break;
            case "other":Store(t,Exchange(t,CareerStatusFields.Buffs));break;
            case "cleanse":Pick(state.Record.Buffs.Values.Where(b=>!b.Positive&&b.Level>0).Select(b=>new ChoiceOption(b.Id,b.Name+"　"+b.Level)),(_,s)=>state.Cleanse(s));break;
            case "gild":var choices=new List<ChoiceOption>();if(state.CanEnhanceVitals(10))choices.Add(new ChoiceOption("Vital","记录生命和护盾提高 10%"));
                if(state.CanEnhancePositiveBuffs)choices.Add(new ChoiceOption("Buff","记录的正面状态增加一层"));
                Pick(choices,(_,s)=>s=="Vital"?state.EnhanceVitals(10):state.EnhancePositiveBuffs(1));break;
            case "change":Store(t,Exchange(t,Vitals),2);break;
            case "unity":if(state.RestorePeak(value=>{nextStatus=value;changes=CareerStatusFields.All;replacement=MasqueradeIds.Staff;return true;})&&
                Store(t,true,t.AvailableHandSlots))t.SetBattleValue("PeakUsed",1);break;
        }
    }
    private static IEnumerable<CareerBuffImage> Positive(CareerStatusImage a,CareerStatusImage b)=>
        a.Buffs.Values.Concat(b.Buffs.Values).Where(x=>x.Positive&&x.Level>0).GroupBy(x=>x.Id,StringComparer.Ordinal).Select(g=>g.First());
    private static CareerStatusFields Parse(string key)=>(CareerStatusFields)Enum.Parse(typeof(CareerStatusFields),key);
    private static string Label(CareerStatusFields field)=>field switch{CareerStatusFields.Health=>"生命",CareerStatusFields.Power=>"能量",CareerStatusFields.Shield=>"护盾",_=>"状态"};
}
