using System;
using System.Linq;
using System.Globalization;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Records;

namespace AuraTools.Presentation;

internal sealed partial class RecordsPanel
{
    private static long Damage(ContributionRow r)=>r.HealthLost+r.ShieldAbsorbed;
    private static string Amount(long n)=>n.ToString("N0",CultureInfo.CurrentCulture);
    private static string Percent(long n,long total)=>total==0?"—":((double)n/total).ToString("0.#%");
    private string PlayerTitle(RecordInfo info,string id,string? battle)=>id==readerPlayer?.Id
        ?SafeText(info.Role,"本人"):RecordMember(info.Id,id,battle,info.Temporary);

    private Aura.Core.Api.Operations.Result<ContributionSummary> Scores(string id,ContributionRange query,ContributionGroup group=ContributionGroup.Player)=>
        records is IRecordActivityApi live?live.ReadScore(id,query,group):records.QueryContributions(id,query,group);

    private SceneSheet ScoreSheet(RecordInfo item,bool combat,bool live)
    {
        bool eventScore=lobbyBattle!="",fight=combat&&!eventScore;
        bool temp=item.Temporary;
        if(temp&&range=="Run")range="Fight";
        bool historyScore=!live&&!eventScore;
        bool round=fight&&range=="Round";
        bool runTotal=!eventScore&&(historyScore||range=="Run");
        bool canPin=fight&&range=="Fight";
        string? battleKey=runTotal?null:eventScore?lobbyBattle:item.CurrentBattle;
        string label="";
        if(!eventScore&&!combat&&range=="Latest")
        {
            var summary=Overview(item);
            var last=summary.IsSuccess?summary.Value.Battles.LastOrDefault():null;
            battleKey=last?.Id??"";
            if(last!=null)label=Known(last.Stage)+"   "+BattleResultLabel(last.Result);
        }
        var tabs=temp?new[]{("Fight","本场"),("Round","回合")}:
            fight?new[]{("Fight","本场"),("Run","本局"),("Round","回合")}:
            new[]{("Run","本局累计"),("Latest","最近战斗")};
        foreach(var pair in tabs)readerActions[pair.Item1]=()=>
        {
            range=pair.Item1;pinned=false;member="";roundKey="";memberPage=0;
        };
        readerActions["Pin"]=()=>pinned=!pinned;
        SceneSheet Empty(string message)
        {
            var blank=new SceneSheet(480,280,"DPT 统计","Dpt",back:eventScore||historyScore);
            if(!eventScore&&!historyScore)blank.Tabs(70,tabs,range);
            blank.Label(message,22,119,436,87,20,SceneInk.Soft,0);
            if(temp)blank.Footer("StopTemp","停止统计");
            else if(live&&!combat&&!eventScore)blank.Footer("History","查看历史");
            else blank.Footer("Refresh","重新读取");
            return blank;
        }
        if(battleKey=="")return Empty(combat?"等待当前战斗记录同步":"本局还没有战斗记录");
        int roundIndex=0,rounds=0;
        string? selectedRound=null;
        if(round)
        {
            var read=Scores(item.Id,new ContributionRange(battleKey),ContributionGroup.Round);
            if(!read.IsSuccess)return Empty("回合记录暂不可用");
            var prefix=battleKey+"/";
            var ids=read.Value.Rows.Where(r=>r.Id.StartsWith(prefix,StringComparison.Ordinal)).Select(r=>r.Id.Substring(prefix.Length))
                .Where(id=>long.TryParse(id,out _)).OrderBy(id=>long.Parse(id,CultureInfo.InvariantCulture)).ToArray();
            rounds=ids.Length;
            if(rounds==0)return Empty("尚未记录完整回合起点");
            roundIndex=Array.IndexOf(ids,roundKey==""?item.CurrentRound:roundKey);
            if(roundIndex<0){roundKey="";roundIndex=rounds-1;}
            selectedRound=ids[roundIndex];
            readerActions["Earlier"]=()=>{roundKey=ids[Math.Max(0,roundIndex-1)];memberPage=0;};
            readerActions["Later"]=()=>{roundKey=roundIndex+2>=rounds?"":ids[roundIndex+1];memberPage=0;};
        }
        var result=Scores(item.Id,new ContributionRange(battleKey,selectedRound));
        if(!result.IsSuccess)return Empty("当前统计不可读取，请稍后重试。");
        var data=result.Value;
        long total=Damage(data.Team);
        int count=data.Team.StartedRounds;
        string dpt=Rate(data.Team.OutputDpt);
        string roundLabel=(temp?"已记 ":"第 ")+count+" 回合";
        var people=data.Rows;
        if(member!=""&&people.FirstOrDefault(r=>r.Id==member) is {} detailRow)
            return ContributionSheet(item,detailRow,total,battleKey);
        if(canPin&&pinned)
        {
            string list=people.Count<=1?"":string.Join("    ",people.Take(4).Select(p=>PlayerTitle(item,p.Id,battleKey)+" "+Amount(Damage(p))));
            return SceneSheet.PinnedScore(roundLabel,Amount(total),dpt,list);
        }
        bool solo=canPin&&!temp&&people.Count==1&&!data.Gaps.Any(g=>g.AffectsRoundCount);
        bool tall=people.Count>2;
        int width=solo?536:510;
        int h=solo?210:(tall?526:410);
        var s=new SceneSheet(width,h,"DPT 统计","Dpt",solo?ScenePlace.Side:ScenePlace.Normal,
            back:eventScore||historyScore,pin:canPin);
        if(canPin)s.Label(roundLabel,width-264,9,135,42,19,SceneInk.Gold,1);
        if(!eventScore&&!historyScore)s.Tabs(69,tabs,range);
        int y=eventScore||historyScore?77:113;
        if(round)
        {
            s.Button("Earlier","‹",22,y,43,35,enabled:roundIndex>0,size:27);
            s.Label(temp?$"已记录的回合  {roundIndex+1} / {rounds}":$"第 {roundIndex+1} 回合   /   {rounds}",70,y,width-140,35,19,SceneInk.Gold,0);
            s.Button("Later","›",width-65,y,43,35,enabled:roundIndex+1<rounds,size:27);y+=39;
        }
        else if(!solo)
        {
            string heading=temp?"临时统计 · 仅含开启后采集的数据":eventScore?"战斗统计":label!=""?label:
                historyScore?TimeLabel(item.UpdatedUtc):runTotal?"本局累计":"本场统计";
            s.Label(heading,24,y,width-170,37,19,SceneInk.Gold);
            s.Label("已记 "+count+" 回合",width-148,y,124,37,18,SceneInk.Soft,1);y+=36;
        }
        s.ScoreLine(y,Amount(total),dpt);y+=43;
        memberPage=Math.Min(memberPage,Math.Max(0,(people.Count-1)/4));
        int j=0;
        foreach(var person in people.Skip(memberPage*4).Take(4))
        {
            long value=Damage(person);
            string key="Member."+person.Id;
            s.Contribution(y,key,PlayerTitle(item,person.Id,battleKey),Amount(value),Percent(value,total),total>0?(double)value/total:0,j++%2==1);
            readerActions[key]=()=>member=person.Id;
            y+=56;
        }
        if(people.Count==0)s.Label(count==0?"等待首个可核实的回合起点":"本场暂时没有成员数据",23,y,width-46,48,19,SceneInk.Soft,0);
        if(!solo)
        {
            bool gaps=data.Gaps.Any(g=>g.AffectsRoundCount);
            string note=notice!=""?notice:gaps?"回合起点不完整，缺失区间不补算。":
                temp?"收起后继续统计，战斗结束即清除。":"实扣生命 "+Amount(data.Team.HealthLost)+"   ·   破盾 "+Amount(data.Team.ShieldAbsorbed);
            s.Label(note,20,h-95,width-40,38,18,gaps?SceneInk.Coral:SceneInk.Soft,0);
            if(people.Count>4)Pages(s,h-55,memberPage,(memberPage+1)*4<people.Count,n=>memberPage=n);
            if(temp)s.Button("StopTemp","停止统计",width-204,h-55,127,38);
            else if(!eventScore&&live)s.Button("History","查看历史",77,h-55,123,38);
            else if(historyScore&&readerScope?.Kind==ScopeKind.Lobby)s.Button("Details","完整记录",77,h-55,123,38);
            if(!temp&&people.Count<=4)s.Button("Refresh","刷新",width-155,h-55,124,38);
        }
        return s;
    }

    private SceneSheet ContributionSheet(RecordInfo item,ContributionRow row,long total,string? battle)
    {
        var s=new SceneSheet(492,415,"成员贡献","Dpt",back:true);
        long value=Damage(row);
        s.Contribution(74,"",PlayerTitle(item,row.Id,battle),Amount(value),Percent(value,total),total>0?(double)value/total:0,false);
        string peak=row.HighestHit.HasValue?Amount(row.HighestHit.Value):"—";
        int y=136;
        foreach(var (key,text) in new[]{("实扣生命",Amount(row.HealthLost)),("实际破盾",Amount(row.ShieldAbsorbed)),
            ("最高一击",peak),("成员 DPT",Rate(row.OutputDpt))})
        {
            s.Row(y,46);s.Label(key,33,y,236,46,20,SceneInk.Soft);
            s.Label(text,280,y,178,46,22,SceneInk.Gold,1);y+=51;
        }
        s.Label("成员合计含已归属的伙伴伤害。",18,353,456,40,19,SceneInk.Soft,0);
        return s;
    }
}
