using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using Data.Save;
using Aura.Core.Adventure.Modes;
using Aura.Core.Hosting;
using Aura.Core.Records;
using System.Reflection;
using Aura.Core;

namespace Aura.Tests;

// Real host assemblies, in-memory tables. No Steam session, actual data edits or unlock changes.
internal static class HostCatalogChecks
{
    // The real DataConfig constructor starts a script executor and loads Unity Addressables.
    private sealed class FaceFields:IDataConfig
    {
        public IDictionary<string,string> data {get;set;}=new Dictionary<string,string>();
        public IDictionary<string,string> Vars {get;}=new Dictionary<string,string>{{"Face","Back"}};
        public string InstanceID=>"face";
        public DataType Type=>DataType.Card;
        public IScriptExecutor scriptExecutor=>throw new InvalidOperationException("A preview executed a script");
        public bool isCompiling=>false;
    }

    internal static void Run(string root)
    {
        var kinds=new[]{DataType.BuyItems,DataType.Career,DataType.Card,DataType.Relic,DataType.Bless,DataType.EnchTag};
        var tables=kinds.ToDictionary(k=>k,k=>(GameConfigData)Activator.CreateInstance(typeof(GameConfigData),true)!);
        void Row(DataType kind,string id,params (string key,string value)[] fields)
        {
            var row=tables[kind].dataDic[id]=new Dictionary<string,string>{{"Id",id}};
            foreach(var pair in fields)row[pair.key]=pair.value;
        }
        Row(DataType.BuyItems,"outsideshop_46",("Toid","career_*19;cardpack_*21"));
        Row(DataType.Career,"career_19",("Skill1","skill_1"),("Skill2","skill_2"));
        Row(DataType.Career,"alias",("Skill1","skill_1"),("Skill2","skill_3"));
        foreach(var kind in kinds.Skip(2))Row(kind,kind+"_locked",("PackBelong","cardpack_21"));
        Row(DataType.Card,"ordinary",("PackBelong","pack"));
        var cards=tables[DataType.Card];
        var unavailable=new DlcContent(false,tables);
        var installed=new DlcContent(true,tables);
        unavailable.ApplyToLists(tables.Values);
        var hidden=cards.GetOneById("Card_locked");
        if(hidden==null||cards.Getlines().Count!=1||HostContentAccess.Allows(null,"ordinary")||
            !HostContentAccess.Allows(unavailable,"ordinary",cards.GetOneById("ordinary"))||
            HostContentAccess.Allows(unavailable,"redirect",hidden)||
            HostContentAccess.Allows(unavailable,"mod",new Dictionary<string,string>{{"PackBelong","cardpack_*21"}}))
            throw new InvalidOperationException("Hidden definition escaped the native catalog boundary");
        foreach(var id in new[]{"career_19","career_*19","CaRdPaCk_21","alias","skill_2","Card_locked","Relic_locked","Bless_locked","EnchTag_locked"})
            if(HostContentAccess.Allows(unavailable,id)||!HostContentAccess.Allows(installed,id))
                throw new InvalidOperationException("Host DLC admission mismatch "+id);

        foreach(var name in new[]{"SetCardStyleImage","SetCardStyleMesh","SetCardCostVisual"})
        {
            var method=typeof(ICard).GetMethod(name,BindingFlags.NonPublic|BindingFlags.Static);
            if(method==null||method.GetParameters().Length!=2||method.ReturnType!=typeof(void))
                throw new InvalidOperationException("Native card presentation changed "+name);
        }
        var face=new FaceFields{data=new Dictionary<string,string>{{"BackIcon","reverse"},{"BackName","other"},{"BackDescription",""}}};
        if(face.FaceKey("Icon")!="BackIcon"||face.FaceKey("Name")!="BackName"||face.FaceKey("Description")!="Description")
            throw new InvalidOperationException("Alternate face must resolve each field independently");
        var back=ReplayCaptureCatalog.Face(face);
        face.Vars.Remove("Face");
        if(ReplayCaptureCatalog.Face(face).Prefix==back.Prefix||back.Name!="BackName"||back.Icon!="BackIcon"||back.Description!="Description")
            throw new InvalidOperationException("A face change reused the front replay descriptor");
        if(HostContentAccess.SkillId("careercard_*27")!="careercard_27"||ReviewedHost.RecordBuild!=ReviewedHost.SteamBuild)
            throw new InvalidOperationException("Native identity differs from the reviewed build");
        var preview=new Dictionary<string,string>{{"DesVal3","6"}};
        if(OrdinaryStartCatalog.Description("造成{2}点伤害",null,_=>null,preview)!="造成6点伤害"||
           typeof(GameConfigManager).GetMethod("CreateKeywordPreviewDataConfig",BindingFlags.NonPublic|BindingFlags.Static,
               null,new[]{typeof(IDictionary<string,string>)},null)?.ReturnType!=typeof(DataConfig))
            throw new InvalidOperationException("Reverse-only keyword preview missing");
        var text=new Dictionary<string,string>{{"Summary","摘要"},{"Summary_ja","要約"}};
        string Summary(string language)=>Aura.Core.Adventure.Modes.OrdinaryStartCatalog.Summary(text,language);
        if(Summary("zh-CN")!="摘要"||Summary("ja")!="要約"||Summary("en")!="")
            throw new InvalidOperationException("Summary fell back to the wrong language");
        if(typeof(ICard).GetMethod("BuildOtherFaceTip",BindingFlags.Public|BindingFlags.Static,null,
                new[]{typeof(DataConfig),typeof(List<string>)},null)?.ReturnType!=typeof(string)||
           typeof(RoleTable).GetMethod("GetVarUpperBound",new[]{typeof(string)})==null||
           typeof(GameApp).GetMethod("ReturnToMenu",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance,null,new[]{typeof(bool)},null)==null)
            throw new InvalidOperationException("Host lifecycle contracts changed");
        Saves(Path.Combine(root,"host-saves"));
    }
    private static void Saves(string root)
    {
        Directory.CreateDirectory(root);
        const string name="Normal12345",first="{\"Name\":\"Normal12345\",\"roleTable\":{},\"mapTree\":{}}";
        var file=Path.Combine(root,name+".sav");
        var second=first.Replace("{}", "{ }");
        NativeAdventureSave.Store(file,name,first);
        NativeAdventureSave.Store(file,name,second);
        var backup=SaveFileStorage.BackupPath(file);
        if(SaveFileStorage.ReadJson(backup)!=first||SaveFileStorage.GetSavePaths(root).Single()!=file)
            throw new InvalidOperationException("Native backup was not retained as one slot");
        try
        {
            NativeAdventureSave.Store(file,name,first.Replace(name,"Other"));
            throw new InvalidOperationException("Invalid run replaced a valid save");
        }
        catch(InvalidDataException){}
        if(SaveFileStorage.ReadJson(file)!=second||SaveFileStorage.ReadJson(backup)!=first)
            throw new InvalidOperationException("Validation rejection affected committed data");
        var recovered=Path.Combine(root,"Normal12346.sav");
        File.Copy(backup,SaveFileStorage.BackupPath(recovered));
        if(!NativeModes.Occupied(recovered)||!SaveFileStorage.GetSavePaths(root).Contains(recovered))
            throw new InvalidOperationException("Backup-only slot omitted");
    }
}
