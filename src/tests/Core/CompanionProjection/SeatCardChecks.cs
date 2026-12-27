using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Companions;
using Aura.Core.Companions;
using Aura.Core.Combat.Cards;

namespace Aura.Companions.Tests;

internal static class SeatCardChecks
{
    internal static void Run()
    {
        CheckTargetIntent();
        CheckRoleCards();
        CheckPartnerNames();
        var clock=new Dictionary<string,int>{{"tide",0},{"home",7}};
        var linked=new HashSet<string>();
        void Switch(int usedRound,string from)=>Aura.Core.Combat.Careers.CareerRuleService.LinkFormCooldown(
            usedRound,2,from,"Columbina",new[]{"tide","home"},clock,linked);
        Switch(-1,"");Switch(1,"Wuna");Switch(2,"Columbina");
        if(clock["tide"]!=0||linked.Count!=0)throw new InvalidOperationException("An unused or earlier skill blocked a ready form.");
        Switch(2,"Wuna");
        if(clock["tide"]!=1||clock["home"]!=7||!linked.SetEquals(new[]{"tide"}))
            throw new InvalidOperationException("The same-turn switch must only block ready skills.");
        CheckFormation();
        var config=(DataConfig)FormatterServices.GetUninitializedObject(typeof(DataConfig));
        config.Vars=new Dictionary<string,string>(StringComparer.Ordinal);
        var intent=new ObjectCard{dataConfig=config};
        CompanionProjectionService.SetNativeIntentFields(intent,7,3);
        if(intent.GetPriority()!=7||config.Vars["CD"]!="3")throw new InvalidOperationException("The host cannot queue the declared intent.");
        intent.nowCD=2;
        if(intent.GetPriority()!=-1)throw new InvalidOperationException("A cooling intent entered the host queue.");
        intent.nowCD=0;
        CompanionProjectionService.SetNativeIntentFields(intent,0,0);
        if(intent.GetPriority()!=0||config.Vars["priority"]!="0")throw new InvalidOperationException("Missing zero-priority intent.");
        // Read the actual package rows through the game's CSV and namespace expansion.
        var core=Assembly.Load("Witch.Core");
        var reader=FormatterServices.GetUninitializedObject(core.GetType("ExcelTableReader",true)!);
        var table=core.GetType("GameConfigData",true)!;
        string source=Path.Combine("src","resource","Terrias");
        var root=new DirectoryInfo(Directory.GetCurrentDirectory());
        if(!Directory.Exists(Path.Combine(root.FullName,source)))root=new DirectoryInfo(AppContext.BaseDirectory);
        while(root!=null&&!Directory.Exists(Path.Combine(root.FullName,source)))root=root.Parent;
        if(root==null)throw new DirectoryNotFoundException(source);
        const string prefix="Terrias_terrias_";
        object Read(string folder)
        {
            string path=Path.Combine(root.FullName,source,folder,"Card","terrias.csv");
            using var rows=(DataTable)reader.GetType().GetMethod("ReadCsvWindows")!.Invoke(reader,new object[]{path})!;
            return Activator.CreateInstance(table,new object[]{rows,"Terrias_terrias"})!;
        }
        var cards=table.GetMethod("Concat")!.Invoke(null,new[]{Read("Data"),Read("Text")})!;
        Dictionary<string,string> Row(string id)=>(Dictionary<string,string>)table.GetMethod("GetOneById")!.Invoke(cards,new object[]{prefix+id})!;
        void AssertCard(string id,CompanionCardEffectKind? effect,bool form,bool expected)
        {
            var row=Row(id);
            if(row==null||CompanionProjectionService.SupportsSeatDefinition(row,effect,form)!=expected)
                throw new InvalidOperationException("Unexpected seat card eligibility for "+id);
        }
        AssertCard("witch_projection",CompanionCardEffectKind.GrantRoleCard,false,true);
        AssertCard("projection_role_template",CompanionCardEffectKind.ProjectRole,false,true);
        AssertCard("heart_change",CompanionCardEffectKind.ControlTarget,false,true);
        AssertCard("spirit_card_template",CompanionCardEffectKind.DeployEntryCard,false,false);
        AssertCard("spirit_withdraw",CompanionCardEffectKind.RecallEntryCard,false,false);
        AssertCard("polymorph",null,true,true);
        AssertCard("polymorph_role_template",null,true,true);
        var altered=new Dictionary<string,string>(Row("witch_projection")){["UseScript"]="RoleTable.Instance.Money = 500"};
        if(CompanionProjectionService.SupportsSeatDefinition(altered,CompanionCardEffectKind.GrantRoleCard,false))
            throw new InvalidOperationException("A registered seat card must not admit a personal script.");
        const string choose=prefix+"polymorph",form=choose+"_role_template",carrier=choose+"_trait";
        var initial=new CareerRule(choose,"2",Array.Empty<string>(),new[]{choose,form},new[]{carrier},Array.Empty<string>());
        var configured=initial.WithBattleForms(choose,form,carrier);
        if(initial.FormTemplate!=null||configured.FormSource!=choose||configured.FormTemplate!=form||configured.FormCarrier!=carrier)
            throw new InvalidOperationException("Form declarations must retain their own immutable template binding.");
    }

    private static void CheckPartnerNames()
    {
        var template=new Dictionary<string,string>{{"Id","cat"},{"Name","使魔猫猫"},{"Name_en","Cat"},{"Name_ja","猫"},{"CardList","base"}};
        Partner Spawn()
        {
            var partner=(Partner)FormatterServices.GetUninitializedObject(typeof(Partner));
            partner.dataConfig=(DataConfig)FormatterServices.GetUninitializedObject(typeof(DataConfig));
            partner.dataConfig.data=template;
            partner.data=partner.dataConfig.data;
            return partner;
        }
        var familiar=Spawn();var first=Spawn();var second=Spawn();
        var species=new Dictionary<string,string>{{"Id","first"},{"Name","黄昏"},{"Name_en","Dusk"},{"Name_ja"," "},{"CardList","enemy"}};
        NativeCompanions.BindPartnerName(first,species);
        NativeCompanions.BindPartnerName(second,new Dictionary<string,string>{{"Name","星泥人偶"},{"Name_zh-Hant","星泥人偶"}});
        if(!ReferenceEquals(first.data,first.dataConfig.data)||!first.data.IsReadOnly||
            first.data["Name"]!="黄昏"||first.data["Name_en"]!="Dusk"||first.data.ContainsKey("Name_ja")||
            first.data["Id"]!="cat"||first.data["CardList"]!="base"||second.data.ContainsKey("Name_en")||
            second.data["Name_zh-Hant"]!="星泥人偶"||familiar.data["Name"]!="使魔猫猫"||template["Name_en"]!="Cat"||species["CardList"]!="enemy")
            throw new InvalidOperationException("Projected names must reach the native Name cache without leaking host translations or changing scripts.");
        var missing=Spawn();
        var blank=new Dictionary<string,string>{{"Id","untranslated"},{"Name"," "},{"Name_en",""}};
        NativeCompanions.BindPartnerName(missing,blank);
        var formats=new Dictionary<string,string>{{"Name","精灵·{name}"},{"Name_en","Spirit: {name}"},{"Description_ja","{name}を召喚"}};
        var card=new Dictionary<string,string>();
        CompanionNames.FormatEntry(card,formats,blank);
        if(card["Name"]!="精灵·"+missing.data["Name"]||card["Name_en"]!="Spirit: "+missing.data["Name_en"]||
            card["Description_ja"]!=missing.data["Name_ja"]+"を召喚")
            throw new InvalidOperationException("The spirit's entry card and nameplate disagree.");
        if(missing.data["Name"]!="未命名精灵"||missing.data["Name_en"]!="Unnamed Spirit"||missing.data["Name_ja"]=="猫")
            throw new InvalidOperationException("An unnamed spirit cannot inherit any of the carrier's translations.");
        NativeCompanions.BindPartnerName(missing,new Dictionary<string,string>{{"Name_ja","黄昏"}});
        if(missing.data["Name"]!="黄昏"||missing.data.ContainsKey("Name_en"))
            throw new InvalidOperationException("A translated name must replace the fallback even when the default is absent.");
    }

    private static void CheckRoleCards()
    {
        // Use the installed game's real data setter. It wraps each assignment in
        // a ReadOnlyDictionary immediately, even on a new instance.
        var template=new Dictionary<string,string>{{"Id","variant"},{"Name","template"},{"Icon","old"},{"UseScript","original"}};
        DataConfig Instance()
        {
            var value=(DataConfig)FormatterServices.GetUninitializedObject(typeof(DataConfig));
            value.data=template;
            return value;
        }
        var form=Instance();var projection=Instance();
        var role=new Dictionary<string,string>{{"Name","乌娜"},{"Name_en","Wuna"},{"Name_ja","ウナ"}};
        if(!form.data.IsReadOnly)throw new InvalidOperationException("Native row unexpectedly mutable.");
        RoleCardFace.Apply(form,"form",role,"fallback","first");
        RoleCardFace.Apply(projection,"summon",role,"fallback","second",new Dictionary<string,string>
            {[""]="投影：{role}",["_en"]="Projection: {role}",["_zh-Hant"]="投影：{role}"});
        if(!form.data.IsReadOnly||!projection.data.IsReadOnly||form.data["Id"]!="form"||form.data["Name"]!="乌娜"||
            form.data["Name_ja"]!="ウナ"||form.data["Icon"]!="first"||projection.data["Id"]!="summon"||
            projection.data["Name_en"]!="Projection: Wuna"||projection.data["Name_zh-Hant"]!="投影：乌娜"||
            projection.data["Icon"]!="second"||projection.data["UseScript"]!="original"||template["Name"]!="template"||
            template["Icon"]!="old"||template["Id"]!="variant"||role.ContainsKey("Icon"))
            throw new InvalidOperationException("Role labels or program leaked between the original, form and projection.");
        if(CompanionProjectionService.EffectKey("p",1,true)==CompanionProjectionService.EffectKey("p",2,true)||
            CompanionProjectionService.EffectKey("p",1,false)!=CompanionProjectionService.EffectKey("p",2,false))
            throw new InvalidOperationException("Grants must be per use, but summons only once per paid play.");
        var twin=new Dictionary<string,string>{{"Id",DataId.enchtag_3},{"PreUseScript","SetStatus(\"Self\");\r\n  ChangeDynamicVar(\"UseCount\",\"1\");"}};
        if(!CompanionProjectionService.SeatEnchantment(twin)||
            CompanionProjectionService.SeatEnchantment(new Dictionary<string,string>(twin){["Id"]="3"})||
            CompanionProjectionService.SeatEnchantment(new Dictionary<string,string>(twin){["DrawScript"]="RoleTable.Instance.Money=100;"})||
            CompanionProjectionService.SeatEnchantment(new Dictionary<string,string>(twin){["Id"]="other"})||
            CompanionProjectionService.SeatEnchantment(new Dictionary<string,string>(twin){["PreUseScript"]=twin["PreUseScript"].Replace("Self","Target")}))
            throw new InvalidOperationException("Unexpected projection enchantment eligibility.");
        if(!CompanionProjectionService.IsTimedTemplate(true,CompanionCardEffectKind.GrantRoleCard,false)||
            !CompanionProjectionService.IsTimedTemplate(true,null,true)||
            CompanionProjectionService.IsTimedTemplate(false,CompanionCardEffectKind.GrantRoleCard,false)||
            CompanionProjectionService.IsTimedTemplate(true,CompanionCardEffectKind.ProjectRole,false))
            throw new InvalidOperationException("Incorrect native time lock branch.");
        foreach(var item in new[]{(4f,10,4),(7.9f,10,7),(0f,8,0),(5f,2,2),(-1f,7,0),(float.NaN,9,0),(4f,0,0)})
            if(CompanionProjectionService.SeatCardCount(item.Item1,item.Item2)!=item.Item3)
                throw new InvalidOperationException("Invalid dynamic hand count.");
        if(CompanionProjectionService.SeatEndChoice(new[]{"Froze"},false)||
            !CompanionProjectionService.SeatEndChoice(new[]{"Froze"},true)||
            CompanionProjectionService.SeatEndChoice(new[]{"Retain"},true))
            throw new InvalidOperationException("Froze and Retain are distinct end-of-turn rules.");
        if(!CompanionProjectionService.UsesNativePlayerData("AddEvent(\"EndRound\",()=>{foreach(var c in HandCard)c.Vars[\"OnceExCost\"]=\"0\";});")||
            !CompanionProjectionService.UsesNativePlayerData("FightCardManager.Instance.DrawCard();")||
            !CompanionProjectionService.UsesNativePlayerData("PlayerInfo.SpecialVars[\"Soul\"]")||
            CompanionProjectionService.UsesNativePlayerData("ChangeDynamicVarPercent(\"PercentDamage\",\"1\");PlayerInfo.UpdateAch(\"example\",1);")||
            CompanionProjectionService.UsesNativePlayerData("AddEvent(\"BurnCard\",()=>{Self.AddBuff(\"HandCard\",1);}); // HandCard")||
            CompanionProjectionService.UsesNativePlayerData("CS.Aura.Core.Combat.Careers.CareerScriptBridge.Apply(self);"))
            throw new InvalidOperationException("A seat listener reached a human hand or rejected a holder-only effect.");
    }
    private static void CheckFormation()
    {
        var original=new CompanionAttributes(attack:3,defense:2,actions:1);
        var changed=new CompanionAttributes(attack:5,defense:1,actions:1);
        var late=NativeCompanions.LateAttributes(original,changed,8,4,2,true);
        if(late.Attack!=10||late.Defense!=3||late.Actions!=3)
            throw new InvalidOperationException("Late replica lost growth or overwrote a later stat change.");
        if(!NativeCompanions.AcceptBirthHealth(10,10,10,0)||NativeCompanions.AcceptBirthHealth(10,9,10,0)||
            NativeCompanions.AcceptBirthHealth(10,10,10,1)||NativeCompanions.AcceptBirthHealth(10,10,34,0))
            throw new InvalidOperationException("The late birth may only initialize the untouched placeholder health.");
        var ordinary=new CompanionRule("Deploy","Capture","Deploy",CompanionRuleKind.Deployment,
            new CompanionAttributes(),species:"*",partnerDefinition:"native",useCapturedForm:true);
        if(ordinary.AttachedToOwner||!ordinary.WithOwnerAttachment().AttachedToOwner)
            throw new InvalidOperationException("A captured form alone must not bypass capacity.");
        object first=new(),second=new(),ally=new(),last=new();
        var roster=new List<object>{first,ally,second,last};
        var attached=new Dictionary<object,string>{{first,"one"},{second,"two"}};
        int Count(int players)=>players+roster.Count-NativeCompanions.OutsideFormation(roster,attached);
        int Index(object unit)=>roster.IndexOf(unit)-NativeCompanions.OutsideFormation(roster,attached,unit);
        if(Count(2)!=4||Index(ally)!=0||Index(last)!=1||roster.Count!=4)
            throw new InvalidOperationException("A follower consumed an ordinary seat or changed turn order.");
        roster.Remove(ally);
        if(Count(2)!=3||Index(last)!=0)throw new InvalidOperationException("Partner removal did not free an ordinary seat.");
        roster.Remove(first);
        if(Count(2)!=3||Index(last)!=0)throw new InvalidOperationException("Retiring a follower moved another ally.");
    }
    private static void CheckTargetIntent()
    {
        static CareerBuffPolarity Polarity(string id)=>id switch
        {
            "buff_burn"=>CareerBuffPolarity.Negative,
            "buff_extraordinary" or "buff_rebirth"=>CareerBuffPolarity.Positive,
            _=>CareerBuffPolarity.Any
        };
        const string init="Vars[\"BaseScript\"]=\"AttackCardItem\";Vars[\"CanSelf\"]=\"True\";";
        if(CompanionProjectionService.TargetOption(init,"BaseScript")!="AttackCardItem"||
            CompanionProjectionService.TargetOption(init,"CanSelf")!="True"||
            CompanionProjectionService.TargetOption("self.Vars:set_Item(\"BaseScript\", \"CommonCardItem\");","BaseScript")!="CommonCardItem")
            throw new InvalidOperationException("Target metadata was lost before an uninitialized card was drawn.");
        const string select="SetStatus(\"Target\");";
        void Check(string code,AutoTargetUse expected)
        {
            if(CompanionProjectionService.TargetPurpose(select+code,Polarity)!=expected)
                throw new InvalidOperationException("Unexpected target preference: "+code);
        }
        Check("AddBuff(DataId.buff_burn,\"4\");",AutoTargetUse.Offence);
        Check("AddBuff(\"buff_extraordinary\",\"100\");",AutoTargetUse.Support);
        Check("AddBuff(\"buff_rebirth\",\"30\");",AutoTargetUse.Support);
        Check("AddBuff(\"unknown\",\"1\");",AutoTargetUse.Ordered);
        Check("AddBuff(\"buff_rebirth\",\"1\");AddBuff(DataId.buff_burn,\"2\");",AutoTargetUse.Ordered);
    }
}
