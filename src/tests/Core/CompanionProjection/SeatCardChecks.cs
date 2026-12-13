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

namespace Aura.Companions.Tests;

internal static class SeatCardChecks
{
    internal static void Run()
    {
        CheckTargetIntent();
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
