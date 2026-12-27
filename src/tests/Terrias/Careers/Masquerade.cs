using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Combat.Careers;
using Terrias.Masquerade;
using static Aura.Careers.Tests.Program;

namespace Aura.Careers.Tests;

internal static class Masquerade
{
    internal static void Run()
    {
        Staff();
        var turn=new RecordTurn(new Registration("Masquerade.ThousandSelves"));
        const string card=MasqueradeIds.Prefix+"initial";
        (int Layers,int Cards) Effects()=>(turn.Buff(MasqueradeIds.RecordBuff),turn.Hand.Count);
        void Start(string? play,params string[] tags)
        {
            turn.PlayId=play;
            turn.CardTags=tags;
            turn.Send(CareerMoment.ActionStarted,card);
        }

        turn.CardTags=new[]{"千面","诸我"};
        turn.Send(CareerMoment.CardPrepared,card);
        Equal((0,0),Effects(),"准备卡牌不会提前结算关键词");
        Start(null,"千面","诸我");
        Equal((0,0),Effects(),"缺少原行动凭据不触发");
        Start("both","千面","诸我");
        Equal((1,1),Effects(),"同一张实牌同时持有千面和诸我时两种效果各一次");
        var staff=turn.Hand.Single();
        Equal((MasqueradeIds.Staff,CardZone.Hand),(staff.NativeId,staff.Zone),"有空位时法杖敲头进手牌");
        Start("both","诸我","千面");
        Equal((1,1),Effects(),"同一原行动的重复回调不重复叠层或生成");

        Start("only-faces","千面");
        Equal((2,1),Effects(),"同一张牌再次付费且只剩千面时仅叠层");
        Start("only-faces","千面","诸我");
        Equal((2,1),Effects(),"原行动已经结算，迟到的附魔不能补领诸我");
        turn.AvailableHandSlots=0;
        Start("only-selves","诸我");
        Equal((2,2),Effects(),"移除印刷的千面并保留诸我时仅生成法杖");
        staff=turn.Hand.Last();
        Equal((MasqueradeIds.Staff,CardZone.Discard),(staff.NativeId,staff.Zone),"满手时法杖敲头进入弃牌堆");

        turn.CardTags=new[]{"Burnout"};
        turn.Send(CareerMoment.CardPrepared,card);
        Equal("Burnout",turn.CardTags.Single(),"再次准备不会恢复已移除的关键词");
        turn.PlayId="stripped";
        turn.Send(CareerMoment.ActionStarted,card);
        Equal((2,2),Effects(),"移除两种关键词后不再触发");
    }

    private static void Staff()
    {
        var turn=new RecordTurn(new Registration("Masquerade.ThousandSelves"));
        void CheckDamage(int expected,string reason)
        {
            turn.Preview=turn.Struck=-1;
            turn.Send(CareerMoment.CardPrepared,MasqueradeIds.Staff);
            Equal((expected,-1),(turn.Preview,turn.Struck),reason+" · 预览不得命中");
            turn.Send(CareerMoment.Card,MasqueradeIds.Staff);
            Equal(expected,turn.Struck,reason+" · 打出");
        }
        turn.CardTags=new[]{"诸我"};turn.PlayId="alone";
        turn.Send(CareerMoment.ActionStarted,MasqueradeIds.Prefix+"initial");
        Equal(MasqueradeIds.Staff,turn.Hand.Single().NativeId,"没有诸相时仍生成法杖");
        turn.CardTags=new[]{"Burnout"};
        CheckDamage(1,"没有诸相和记录");
        turn.Send(CareerMoment.PersonalRecordReady);
        turn.AddBuff(MasqueradeIds.RecordBuff,2);
        CheckDamage(1,"诸相有层数但未记录状态");
        var image=new CareerStatusImage(buffs:new[]{
            new CareerBuffImage("A","A",true,4,9),new CareerBuffImage("B","B",true,1,9),new CareerBuffImage("C","C",false,2,9)});
        turn.Saved=MasqueradeArchiveCodec.Encode(new MasqueradeState(image,image,image),turn.AdventureIdentity,turn.Player.Id,2);
        CheckDamage(7,"基础 1 加两层乘三种状态");
        Equal(1,MasqueradeCardRules.StaffDamage(0,image),"失去诸相后只保留基础伤害");
        var vars=new Dictionary<string,string>{{"DesVal1","-3"},{"DesVal2","-2"}};
        CareerRuleService.NormalizeDamagePreview(vars);
        Equal(("0","-2"),(vars["DesVal1"],vars["DesVal2"]),"无力导致的负预览归零，保留其他描述");
        foreach(var text in new[]{"0","7","<color=red>0</color>","<color=green>9</color>"})
        {
            vars["DesVal1"]=text;
            CareerRuleService.NormalizeDamagePreview(vars);
            Equal(text,vars["DesVal1"],"保留目标修正和原生颜色");
        }
    }

    private sealed class RecordTurn : Turn,ICareerRecordTurn
    {
        internal RecordTurn(Registration registration):base(registration){}
        public int AvailableHandSlots {get;set;}=1;
        public string AdventureIdentity=>"adventure";
        internal string? Saved;
        internal int Struck;
        public string? ReadRoleRecord(string field)=>Saved;
        public CareerStatusImage CaptureStatus(IReadOnlyCollection<string> excludedBuffs)=>new(Health,Energy,Shield);
        public string RecordAction=>throw new NotSupportedException();
        public CareerRecordReceipt GetRoleRecordReceipt(string field)=>throw new NotSupportedException();
        public void WriteRoleRecord(string field,string? expected,string value)=>throw new NotSupportedException();
        public bool SubmitRoleRecord(string originalAction,string field,string? expected,string value,CareerStatusImage? nextStatus,
            CareerStatusFields fields,IReadOnlyCollection<string> excludedBuffs,string? replaceBattleCards)=>throw new NotSupportedException();
        public bool RestoreStatus(CareerStatusImage image,CareerStatusFields fields,IReadOnlyCollection<string> excludedBuffs,
            string? replaceCurrentBattleCards)=>throw new NotSupportedException();
        public override void SetDamageDisplay(int amount)=>Preview=amount;
        public void Strike(int amount)=>Struck=amount;
    }
}
