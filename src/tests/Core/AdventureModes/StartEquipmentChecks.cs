#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Hosting.Modules;

namespace Aura.Adventure.Tests;

internal static class StartEquipmentChecks
{
    private static void Check(bool pass,string failure)
    {
        if(!pass)throw new Exception(failure);
    }

    internal static void Run(ScopeRef room,SessionAccess owner)
    {
        var initial=OrdinaryStartCatalog.BaseDeck;
        Check(initial.SequenceEqual(new[]{"card_1","card_2","card_1","card_2","card_1","card_2","card_2",
            "burningcard_1","card_4","card_3","burningcard_2"}),"世界推演基础卡组需保留固定顺序与张数，不提前加入属性奖励。");
        var skills=OrdinaryStartCatalog.CareerSkills(new[]{
            new Dictionary<string,string>{{"Skill1","*active, extra"},{"Skill10","another|other; final"},{"SkillScript","ordinary"}}});
        Check(skills.SetEquals(new[]{"active","extra","another","other","final"}),"职业技能槽必须按编号读取，排除脚本文本。");
        var row=new Dictionary<string,string>{{"Id","ordinary"},{"Type","技能牌"},{"PackBelong","inactive"}};
        Check(OrdinaryStartCatalog.EligibleCard(row,skills),"普通技能牌和未启用卡包仍可选择。");
        row["Type_en"]="Token Card";
        Check(!OrdinaryStartCatalog.EligibleCard(row,skills),"其他语言列的衍生标记也应生效。");
        row.Remove("Type_en");row["Id"]="active";
        Check(!OrdinaryStartCatalog.EligibleCard(row,skills),"职业技能误进开局目录。");
        var text=OrdinaryStartCatalog.Description("造成<color=red>{0}</color>点伤害({1})。<br>获得{buff}，{missing}。",
            new Dictionary<string,string>{{"DesVal1","5"}},id=>id=="buff"?"祝福":null);
        Check(text=="造成5点伤害。\n获得祝福，?。","静态预览应解析已知数值和术语，不能显示原始标记或执行表达式。");

        var cards=new[]{"a","missing","a","b"};
        var deck=OpeningEquipment.Resolve(cards,false,id=>id!="missing");
        cards[0]="mutated";
        Check(deck.Items.SequenceEqual(new[]{"a","a","b"})&&deck.OmittedIndices.SequenceEqual(new[]{1})&&
            !deck.Fallback&&deck.EquippedCount==0,"重复卡牌按原顺序保留，解析结果与草稿隔离。");
        var relics=OpeningEquipment.Resolve(new[]{"missing","A","A","B","C","D","E","F","G","G"},true,id=>id!="missing");
        Check(relics.Items.SequenceEqual(new[]{"A","B","C","D","E","F","G"})&&relics.OmittedIndices.SequenceEqual(new[]{0,2,9})&&
            relics.EquippedCount==6&&relics.Items.Skip(relics.EquippedCount).Single()=="G","缺失和重复项不占装备位，第七件有效遗物进入备用。");
        var empty=OpeningEquipment.Resolve(Array.Empty<string>(),true,_=>false);
        var missing=OpeningEquipment.Resolve(new[]{"gone","gone"},false,_=>false);
        Check(!empty.Fallback&&empty.Items.Count==0&&empty.EquippedCount==0&&missing.Fallback&&
            missing.OmittedIndices.SequenceEqual(new[]{0,1}),"整栏失效保留原生，明确留空才清空。");

        int reads=0;
        var profile=new ConfiguredOpening(1,career=>{reads++;return new OrdinaryStartChoice(deck:new[]{career});});
        var frozen=new AdventureModeService.OpeningLoadout();
        void Prepare()=>frozen.Capture(room,"save","local",owner,"start",profile);
        Prepare();
        Check(frozen.Frozen(room,"save","local")&&!frozen.Frozen(room,"save","other")&&reads==0,
            "准备后须等待实际职业，同一轮重试不重新读取配置。");
        Check(frozen.Take(room,"save","local","actual")?.Deck?.Single()=="actual"&&
            frozen.Take(room,"save","local","other")==null&&reads==1,"启程应按最终职业消费且仅应用一次。");
        Prepare();frozen.Discard();
        Check(frozen.Take(room,"save","local","actual")==null,"取消准备或离开房间后不得沿用上次配置。");
        Prepare();frozen.Retire(owner,"start");
        Check(frozen.Take(room,"save","local","actual")==null,"已卸载的配置来源不能再次发放。");
        Prepare();
        var next=new ScopeRef(ScopeKind.Lobby,room.InstanceId,room.Generation+1,room.Owner);
        Check(frozen.Take(next,"save","local","actual")==null,"同名房间重开后不得复用原快照。");
        Prepare();
        Check(frozen.Take(room,"new-save","local","actual")==null&&reads==1,"不同存档不能消费本人已准备的配置。");
        frozen.Capture(room,"save","local",null,null,null);
        Check(frozen.Frozen(room,"save","local")&&frozen.Take(room,"save","local","actual")==null&&reads==1,
            "本次选择原生也要冻结到准备结束。");
    }
}
