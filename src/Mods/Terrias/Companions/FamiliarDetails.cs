using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using static Terrias.Presentation.BookActions;

namespace Terrias.Companions;

internal sealed partial class FamiliarHouse
{
    private const string Body="Detail/Scroll/Viewport/Content/",Actions="Detail/Actions/";
    private static string Kind(int index)=>index==3?"最终祝福":"成长祝福";
    private static string Category(FamiliarGuideEntry entry)=>entry.Category switch{
        "growth"=>"成长","final-generic"=>"通用最终","final-tag"=>"标签最终",_=>"种族最终"};
    private static string Caption(FamiliarGuideEntry? entry)=>entry==null?"祝福":Category(entry)+"祝福 · "+entry.Tier+" 阶";
    private static readonly (string Key,string File,string Digest)[] Icons={
        ("Dusk","Terrias/huanghun_1","5ab9e9ffe02ef60f4b5b9e43b7126175fe767f66a67a7cb6ead63c5ec01aa114"),
        ("StarClay","Loneer/renkui_1","b3e59d528299191a1bc51904f228141cab1c85fa3d9eaef9694f652afce27db6"),
        ("SandroneCat","GenshinImpact/哥！伦！比！娅！","eb188e93872e7e59d4c241641e2e03def7086ab9e85107cb8c81ac913f49618c")};
    internal static string BlessingName(FamiliarBlessingOption b)=>string.IsNullOrWhiteSpace(b.Name)||b.Name==b.Id?"祝福资料暂缺":b.Name;
    private readonly Dictionary<string,PublishedResourceRef> registeredIcons=new(StringComparer.Ordinal);
    private readonly Dictionary<string,bool> resolvedIcons=new(StringComparer.Ordinal);
    internal void RegisterIcons(ICoreSession session)
    {
        foreach(var icon in Icons)
        {
            string key="Archive."+icon.Key+"Trait";
            var descriptor=new ResourceDescriptor(key,ResourceKind.Image,new Version(1,0,0),
                "ModResource/Images/Buff/"+icon.File+".png",icon.Digest,ResourceSyncPolicy.SyncFromHost)
                .WithUsage(ResourceUse.BlessingIcon,"*",ResourceVisibility.Internal);
            if(!resources.RegisterResource(descriptor).IsSuccess)continue;
            var id=new ResourceId(session.Provider,key);
            registeredIcons.Add(id.ToString(),new PublishedResourceRef(id,descriptor.Version,icon.Digest));
        }
    }
    private void Badge(string path,string address)
    {
        if(address.StartsWith("Icon/Blessing/",StringComparison.Ordinal)||address.StartsWith("Icon/Buff/",StringComparison.Ordinal))
        {panel.Resource(path,address);return;}
        if(!resolvedIcons.TryGetValue(address,out bool valid)&&registeredIcons.TryGetValue(address,out var pin))
        {
            var image=resources.ResolveResource(pin.Id,scope);
            valid=image.IsSuccess&&image.Value.Identity.Equals(pin)&&image.Value.Descriptor.Kind==ResourceKind.Image&&
                image.Value.Descriptor.HasUsage(ResourceUse.BlessingIcon,"*");
            resolvedIcons[address]=valid;
        }
        if(valid)panel.Resource(path,address);else panel.Image(path,"Mark2");
    }
    private void Icon(string path,FamiliarBlessingOption b)
    {
        // Current native table names differ from several historical labels embedded in training rules.
        string address=b.Icon switch{
            "Icon/Blessing/规则律法"=>"Icon/Blessing/规训律法","Icon/Blessing/统治手腕"=>"Icon/Blessing/统治手谕",
            "Icon/Blessing/乌鸦"=>"Icon/Blessing/随从-乌鸦","Icon/Blessing/黑猫"=>"Icon/Blessing/随从-黑猫",
            "Icon/Blessing/噩梦原型"=>"Icon/Blessing/随从-触手","Icon/Blessing/小克莉斯娜"=>"Icon/Blessing/小克莉斯那",
            "Icon/Blessing/血魂"=>"Icon/Buff/流血","Icon/Blessing/灵魂"=>"Icon/Buff/灵魂",
            _=>b.Icon};
        foreach(var icon in Icons)
            if(address=="Mods/Terrias/ModResource/Images/Buff/"+icon.File)address="Terrias/Archive."+icon.Key+"Trait";
        Badge(path,address);
    }
    private void Trait(TrainedFamiliar m,string icon,string title,string description)
    {
        string raw=Profile(m)?.Localize("Passive1")??"";
        string Part(string tag)=>Regex.Match(raw,"<"+tag+">(.*?)</"+tag+">",RegexOptions.Singleline).Groups[1].Value;
        string name=Part("name"),effect=Part("des");
        panel.Text(title,name.Length!=0?text.Plain(name):"天生特性");
        panel.Effect(description,raw.Length==0?"暂未收录特性说明。":text.Effect(effect.Length==0?raw:effect));
        string resource=m.Partner switch{
            "Partner_10001"=>"Icon/Blessing/随从-乌鸦","Partner_10002"=>"Icon/Blessing/随从-黑猫","Partner_10003"=>"Icon/Blessing/随从-触手",
            "Partner_10004"=>"Icon/Blessing/使魔猫猫","Partner_10005"=>"Icon/Blessing/小克莉斯那",
            "Terrias_terrias_dusk"=>"Terrias/Archive.DuskTrait","Terrias_terrias_star_clay_doll"=>"Terrias/Archive.StarClayTrait",
            "Terrias_terrias_sandrone_cat"=>"Terrias/Archive.SandroneCatTrait",_=>""};
        Badge(icon,resource);
    }
    private void Detail(TrainedFamiliar m,Revision revision)
    {
        bool compact=chapter>1;
        if(dialog==null)panel.Viewport("Detail/Scroll",m.Partner+"/"+chapter);
        panel.Visible(Body+"Profile",!compact);panel.Visible(Body+"Summary",compact);
        string p=Body+(compact?"Summary/":"Profile/"),name=Name(m),species=Species(m);
        Portrait(p+"Portrait/Art",m,compact?125:252,compact?106:232);
        Glow(p+"Background",m);panel.Image(p+"Background/Fade","Fade");
        Button(p+"Portrait","Portrait","使魔档案",()=>Inspect(m));
        panel.Text(p+"Name",Fit(name,compact?11:13),Gold);
        panel.Tag(p+"Edit",p+"Name",compact?172:301,compact?343:365,true);
        panel.Image(p+"Edit/Icon","Mark10");
        Button(p+"Edit","Rename","修改名字",()=>Rename(m,revision));
        panel.Text(p+"Species",species!=""&&species!=name?"种族　"+species:"");
        panel.Text(p+"Level",Level(m.Level));panel.Text(p+"Aptitude","资质 "+m.Aptitude);
        panel.Text(p+"Round",Turn(m.Rebirths+1));
        if(!compact)
        {
            panel.Text(p+"Points",m.ExperienceNeeded==0?"已满级":m.Experience+" / "+m.ExperienceNeeded);
            panel.Rect(p+"Progress",width:m.ExperienceNeeded==0?363:363*m.Experience/m.ExperienceNeeded);
        }
        for(int i=0;i<Tabs.Length;i++)panel.Visible(Body+Tabs[i],i==chapter);
        string page=Body+Tabs[chapter]+"/";
        switch(chapter)
        {
            case 0:
                Trait(m,page+"TraitIcon",page+"TraitName",page+"Description");
                Button(page+"Trait/More","Inspect","使魔档案",()=>Inspect(m));
                panel.Text(page+"Current/Note","已获   "+m.Blessings.Count+" / 4");
                Route(page,m,false);break;
            case 1:Route(page,m,true);break;
            case 2:Blessings(page,m);break;
            case 3:Rebirth(page,m);break;
        }
        bool archive=training is IFamiliarHistoryApi;
        Caption(Actions+"History","往轮历程",4,199,archive);
        Caption(Actions+"Guide","祝福图鉴",5,199,archive);
        Button(Actions+"History","History","往轮历程",()=>History(m),archive);
        Button(Actions+"Guide","Guide","祝福图鉴",()=>Guide(m),archive);
        void Primary(string label,int mark,Action action,bool enabled=true)
        {
            Caption(Actions+"Primary",label,mark,271,enabled);
            Style(Actions+"Primary",enabled);Button(Actions+"Primary","Primary",label,action,enabled);
        }
        if(chapter==3)Primary("确认重生",3,()=>Restart(m,revision),Eligible(m));
        else if(chapter==2&&Pending(m))
        {
            var choice=m.Pending;var b=choice?.Options.FirstOrDefault(x=>x.Id==option);
            Primary("确认选择",12,()=>Confirm(m,revision,choice!,b!),b!=null&&m.PendingUnavailable==null);
        }
        else if(chapter==1&&stage<m.Blessings.Count)Primary("查看祝福",2,()=>Explain(m,m.Blessings[stage]));
        else if(Pending(m))Primary("选择"+Kind(m.Blessings.Count),2,()=>Navigate(2));
        else if(Eligible(m))Primary("查看重生",3,()=>Navigate(3));
        else if(chapter==1)Primary("查看本轮祝福",2,()=>Navigate(2));
        else Primary("查看成长",1,()=>Navigate(1));
    }
    private void Route(string p,TrainedFamiliar m,bool growth)
    {
        for(int i=0;i<4;i++)
        {
            int index=i;string node=p+"Route/Node"+i;
            var b=m.Blessings.ElementAtOrDefault(i);
            bool wait=m.Pending?.AtLevel==2*i+2,lit=growth?stage==i:wait;
            panel.Image(node+"/Base","Seal");panel.Image(node+"/Glow",lit?"Light":"","F6BE7380");
            panel.Image(node+"/Highlight",lit?"Ring":"");
            if(b!=null)Icon(node+"/Icon",b);
            else panel.Image(node+"/Icon",wait?"Mark13":"Mark11");
            int size=b!=null?58:wait?42:32;
            panel.Rect(node+"/Icon",width:size,height:size);
            panel.Tint(node+"/Icon",b!=null?"FFFFFF":wait?Gold:Muted);
            panel.Visible(node+"/Final",i==3);
            string label=b!=null?BlessingName(b):wait?"待选择":Kind(i);
            panel.Text(node+"/Label",label,lit?Gold:b!=null?Ivory:Muted);
            panel.Text(node+"/Note",Level(2*i+2)+(i==3?" · 最终":""));
            Button(node,"Node"+i,label,()=>{
                if(growth)stage=index;
                else if(b!=null)Explain(m,b);
                else if(wait)Navigate(2);
                else {Navigate(1);stage=index;}
            });
        }
        if(!growth)return;
        int level=2+stage*2;
        var owned=m.Blessings.ElementAtOrDefault(stage);
        bool pending=m.Pending?.AtLevel==level;
        panel.Text(p+"Milestone/Note","普通战斗胜利    经验 +3",Gold);
        panel.Text(p+"Info/Title",Level(level)+"　"+Kind(stage));
        panel.Text(p+"Info/State",owned!=null?"已获得":pending?"待选择":"尚未获得",owned!=null?Green:pending?Gold:Muted);
        panel.Effect(p+"Info/Text",owned!=null?BlessingName(owned)+"　"+text.Effect(owned.Description):
            pending?(m.PendingUnavailable!=null?"原候选资料暂不可用，恢复资料后可继续选择。":"本次候选已确定，请从 "+m.Pending!.Options.Count+" 项祝福中选择 1 项。"):
            "达到 "+Level(level)+" 后，可从最多 "+(m.Aptitude>=70?3:2)+" 项"+Kind(stage)+"中选择 1 项。"+(stage==0?"":"需依次完成前面的选择。"));
        panel.Text(p+"Next",m.Level==10?"已达到最高等级":"距 "+Level(m.Level+1)+" 还需 "+(m.ExperienceNeeded-m.Experience)+" 经验");
    }
    private void Owned(string p,TrainedFamiliar m,bool interactive)
    {
        for(int i=0;i<4;i++)
        {
            string path=p+"Owned"+i;
            panel.Visible(path,i<m.Blessings.Count);
            if(i>=m.Blessings.Count)continue;
            var b=m.Blessings[i];Icon(path+"/Icon",b);panel.Text(path+"/Name",BlessingName(b));
            if(interactive)Button(path,"Owned"+i,BlessingName(b),()=>Explain(m,b));
        }
    }
    private void Blessings(string p,TrainedFamiliar m)
    {
        int n=m.Blessings.Count;
        panel.Text(p+"Current/Note",n+" / 4");panel.Visible(p+"None",n==0);Owned(p,m,true);
        bool unavailable=m.PendingUnavailable!=null;
        var options=unavailable?null:m.Pending?.Options;
        int count=options?.Count??0;
        panel.Text(p+"Pending/Title",Pending(m)?"待选 · "+Level(m.Pending?.AtLevel??2*n+2)+" "+Kind(n):n==4?"本轮选择已完成":"下一次选择");
        panel.Text(p+"Pending/Note",count>0?count+" 选 1":"",Gold);
        panel.Visible(p+"Empty",count==0);
        if(count==0)
        {
            panel.Image(p+"Empty/Icon",n==4?"Mark2":"Mark11");
            panel.Text(p+"Empty/Title",Pending(m)?"原候选资料暂不可用":n==4?"本轮四项祝福已集齐":Level(2*n+2)+" 解锁"+Kind(n));
            panel.Text(p+"Empty/Note",Pending(m)?"保留原选择，恢复资料后再试。":Eligible(m)?"可以开始新的轮次":"随使魔参加普通战斗，胜利后可积累经验");
        }
        var guide=count>0?Entries(m):Array.Empty<FamiliarGuideEntry>();
        for(int i=0;i<3;i++)
        {
            string path=p+"Choice"+i;panel.Visible(path,i<count);
            if(i>=count)continue;
            var b=options![i];bool on=option==b.Id;
            var entry=guide.FirstOrDefault(x=>x.Blessing.Id==b.Id);
            panel.Rect(path,y:count==2?224+i*139:191+i*113);
            panel.Image(path,on?"CandidateSelected":"Candidate");
            Icon(path+"/Icon",b);panel.Text(path+"/Name",b.Name);panel.Effect(path+"/Text",text.Effect(b.Description));
            panel.Text(path+"/Category",entry==null?Kind(n):entry.Category=="growth"?entry.Tier+" 阶":Category(entry));
            panel.Image(path+"/Ring",on?"ChosenBall":"EmptyBall");panel.Image(path+"/Tick",on?"DarkCheck":"");
            Button(path,"Choice"+i,b.Name,()=>option=b.Id);
        }
    }
    private void Rebirth(string p,TrainedFamiliar m)
    {
        bool ready=Eligible(m);
        panel.Text(p+"Requirement/Note",ready?"已满足全部条件":"尚未满足",ready?Green:Muted);
        panel.Text(p+"Changes/Note","保留名字与往轮历程");
        int[] have={m.Level,Math.Min(3,m.Blessings.Count),m.Blessings.Count==4?1:0},need={10,3,1};
        for(int i=0;i<3;i++)
        {
            string path=p+"Condition"+i;bool done=have[i]==need[i];
            panel.Image(path+"/Icon",done?"Mark12":"Mark11");
            panel.Text(path+"/Count",have[i]+" / "+need[i],done?Green:Muted);
            panel.Tint(path,done?"9BF4E6":"FFFFFF");
        }
        string[] before={Turn(m.Rebirths+1),Level(m.Level)+"   "+m.Experience+" 经验",m.Aptitude.ToString(),m.Blessings.Count+" 项"};
        string[] after={Turn(m.Rebirths+2),"Lv. 1   0 经验","重新确定","全部清除"};
        for(int i=0;i<4;i++)
        {
            panel.Text(p+"Field"+i+"/Before",before[i]);panel.Text(p+"Field"+i+"/After",after[i]);
        }
    }
}
