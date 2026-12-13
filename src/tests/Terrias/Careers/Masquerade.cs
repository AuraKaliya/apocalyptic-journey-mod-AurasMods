using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Terrias.Masquerade;
using static Aura.Careers.Tests.Program;

namespace Aura.Careers.Tests;

internal static class Masquerade
{
    internal static void Run()
    {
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

    private sealed class RecordTurn : Turn,ICareerRecordTurn
    {
        internal RecordTurn(Registration registration):base(registration){}
        public int AvailableHandSlots {get;set;}=1;
        public string AdventureIdentity=>"adventure";
        public string? ReadRoleRecord(string field)=>null;
        public CareerStatusImage CaptureStatus(IReadOnlyCollection<string> excludedBuffs)=>new(Health,Energy,Shield);
        public string RecordAction=>throw new NotSupportedException();
        public CareerRecordReceipt GetRoleRecordReceipt(string field)=>throw new NotSupportedException();
        public void WriteRoleRecord(string field,string? expected,string value)=>throw new NotSupportedException();
        public bool SubmitRoleRecord(string originalAction,string field,string? expected,string value,CareerStatusImage? nextStatus,
            CareerStatusFields fields,IReadOnlyCollection<string> excludedBuffs,string? replaceBattleCards)=>throw new NotSupportedException();
        public bool RestoreStatus(CareerStatusImage image,CareerStatusFields fields,IReadOnlyCollection<string> excludedBuffs,
            string? replaceCurrentBattleCards)=>throw new NotSupportedException();
        public void Strike(int amount)=>throw new NotSupportedException();
    }
}
