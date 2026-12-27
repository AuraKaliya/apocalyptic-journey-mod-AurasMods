using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Operations;
using static Terrias.Presentation.BookActions;

namespace Terrias.Companions;

internal sealed partial class FamiliarHouse
{
    private void Overlay(string page)
    {
        foreach(string item in new[]{"Portrait","Options","Prompt","Guide","Restart","History"})
            panel.Visible("Overlay/"+item,page==item);
        Button("Overlay/"+page+"/Close","Dismiss","返回",Back);
    }
    private void Inspect(TrainedFamiliar m)
    {
        dialog=()=>{
            const string p="Overlay/Portrait/";
            Overlay("Portrait");Glow(p+"Stage/Interior",m);
            Portrait(p+"Stage/Art",m,406,450);panel.Text(p+"Name",Name(m));
            string species=Species(m);
            panel.Text(p+"Info",(species==""||species==Name(m)?"":species+"　·　")+Stats(m));
            panel.Text(p+"Story",text.Plain(Profile(m)?.Description??""));
            Trait(m,p+"Trait/Icon",p+"Trait/Name",p+"Trait/Description");
        };
    }
    private const string PromptPath="Overlay/Prompt/";
    private void Prompt(string title,string heading,string sub,string? description,string label,Action apply,bool allowed,bool danger=false)
    {
        const string p=PromptPath;
        bool edit=description==null;
        Overlay("Prompt");
        panel.Text(p+"Title",title);panel.Text(p+"Heading",heading);panel.Text(p+"Sub",sub);
        panel.Visible(p+"Input",edit);panel.Visible(p+"Help",edit);panel.Visible(p+"Warning",danger);
        panel.Visible(p+"Body",!edit);
        if(description!=null)panel.Effect(p+"Body",description);
        panel.Text(p+"Cancel/Label",danger?"再想想":edit?"取消":"返回");
        panel.Text(p+"Apply/Label",label,allowed?Gold:Muted);
        Button(p+"Cancel","Cancel","返回",Back);Button(p+"Apply","Apply",label,apply,allowed);
    }
    private void Rename(TrainedFamiliar m,Revision revision)
    {
        string draft=Name(m),intent=Intent();
        dialog=()=>{
            string name=draft.Trim();
            bool valid=name.Length is >0 and <=24&&!name.Any(char.IsControl);
            Prompt("修改名字",Species(m),"使魔种族",null,"保存名字",
                ()=>Save(training.Rename(scope,Plan,m.Partner,name,revision,intent),"名字已保存。"),valid&&name!=Name(m));
            Portrait(PromptPath+"Icon",m,114,107);
            panel.Field(PromptPath+"Input","Nickname",draft,"输入使魔昵称",24);fields.Add("Nickname",v=>draft=v);
            panel.Text(PromptPath+"Help",(valid?"最多 24 个字符":"请输入有效名字")+"　　　 "+draft.Length+" / 24",valid?Muted:Red);
        };
    }
    private void Explain(TrainedFamiliar m,FamiliarBlessingOption b)
    {
        var entry=Entries(m).FirstOrDefault(x=>x.Blessing.Id==b.Id);
        dialog=()=>{
            Prompt("祝福详情",BlessingName(b),Caption(entry),text.Effect(b.Description),"祝福图鉴",()=>Guide(m,b.Id),entry!=null);
            Icon(PromptPath+"Icon",b);
        };
    }
    private void Confirm(TrainedFamiliar m,Revision revision,FamiliarGrowthChoice choice,FamiliarBlessingOption blessing)
    {
        string intent=Intent();
        dialog=()=>{
            Prompt("确认选择",blessing.Name,Name(m)+"  ·  "+Level(choice.AtLevel)+" "+Kind(m.Blessings.Count),
                text.Effect(blessing.Description),"确认获得",()=>{
                    Save(training.ChooseBlessing(scope,Plan,m.Partner,choice.Id,blessing.Id,revision,intent),"已获得「"+blessing.Name+"」。");
                    stage=Math.Min(3,m.Blessings.Count+1);
                },true,true);
            Icon(PromptPath+"Icon",blessing);
        };
    }
    private void Restart(TrainedFamiliar m,Revision revision)
    {
        string intent=Intent();
        dialog=()=>{
            const string p="Overlay/Restart/";
            Overlay("Restart");Portrait(p+"Portrait",m,139,129);panel.Text(p+"Name",Name(m));
            panel.Text(p+"Info",Stats(m));Owned(p,m,false);
            Button(p+"Cancel","Cancel","取消",Back);
            Button(p+"Apply","Apply","确认重生",()=>{
                Save(training.Rebirth(scope,Plan,m.Partner,revision,intent),"已重生，上一轮可在往轮历程查阅。");
                stage=0;Navigate(1);
            },Eligible(m));
        };
    }
    private IFamiliarHistoryApi Archive=>training as IFamiliarHistoryApi??throw new InvalidOperationException("当前来源不提供成长档案。");
    private IReadOnlyList<FamiliarGuideEntry> Entries(TrainedFamiliar m)
    {
        if(training is not IFamiliarHistoryApi archive)return Array.Empty<FamiliarGuideEntry>();
        var result=archive.Guide(scope,Plan,m.Partner);
        return result.IsSuccess?result.Value:Array.Empty<FamiliarGuideEntry>();
    }
    // Keep the number of live slots bounded even for a very old save or a larger future catalogue.
    private void More(string parent,int top,int width,int page,int pages,Action<int> go)
    {
        string path=parent+"Page";
        panel.Repeat(path,"Overlay/History/Rounds/Scroll/Viewport/Content/Round0",0,top);
        panel.Rect(path,width:width);
        string label=(page+1)+" / "+pages+"　下一页 ›";
        panel.Text(path+"/Label",label);
        Button(path,"More",label,()=>go((page+1)%pages));
    }
    private void History(TrainedFamiliar m)
    {
        var lives=Read(Archive.History(scope,Plan,m.Partner));
        int selectedLife=0;
        dialog=()=>{
            const string p="Overlay/History/",list=p+"Rounds/Scroll/Viewport/Content/";
            Overlay("History");Portrait(p+"Portrait",m,190,182);panel.Text(p+"Name",Name(m));
            panel.Visible(p+"Empty",lives.Count==0);panel.Visible(p+"Record",lives.Count!=0);
            int missing=m.Rebirths-lives.Count;
            panel.Text(p+"Title",missing>0?"往轮历程 · "+missing+" 轮未留存":"往轮历程");
            panel.Text(p+"Empty",missing>0?"此前的轮次没有留存明细。":"首次重生后，可在这里查阅上一轮的祝福与资质。");
            const int size=32;
            int page=selectedLife/size,start=page*size,count=Math.Min(size,lives.Count-start);
            bool more=lives.Count>size;
            panel.Rect(list.TrimEnd('/'),height:Math.Max(1,(count+(more?1:0))*67));
            panel.Viewport(p+"Rounds/Scroll",m.Partner+"/"+page);
            if(more)More(list,0,219,page,(lives.Count+size-1)/size,i=>selectedLife=i*size);
            for(int i=0;i<Math.Max(2,count);i++)
            {
                int at=start+i,y=(i+(more?1:0))*67;string path=list+"Round"+i;
                if(i>=2)panel.Repeat(path,list+"Round0",0,y);
                else {panel.Visible(path,i<count);panel.Rect(path,y:y);}
                if(i>=count)continue;
                string label=Turn(lives[at].Cycle);
                Style(path,selectedLife==at);panel.Text(path+"/Label",label);
                Button(path,"Round"+i,label,()=>selectedLife=at);
            }
            if(count==0)return;
            var life=lives[selectedLife];
            panel.Text(p+"Record/Heading/Title",Turn(life.Cycle));
            panel.Text(p+"Record/Heading/Note",Level(life.Level)+"　　 资质 "+life.Aptitude);
            for(int i=0;i<4;i++)
            {
                string path=p+"Record/Entry"+i;
                panel.Visible(path,i<life.Blessings.Count);
                if(i>=life.Blessings.Count)continue;
                var b=life.Blessings[i];
                Icon(path+"/Icon",b);panel.Text(path+"/Name",BlessingName(b));
                panel.Text(path+"/Kind",Level(i*2+2)+" · "+Kind(i));panel.Effect(path+"/Effect",text.Effect(b.Description));
            }
        };
    }
    private int guideVisit;
    private void Guide(TrainedFamiliar m,string? entry=null)
    {
        var source=Read(Archive.Guide(scope,Plan,m.Partner));
        var descriptions=source.ToDictionary(x=>x.Blessing.Id,x=>text.Effect(x.Blessing.Description),StringComparer.Ordinal);
        string term="",reading=entry??m.Blessings.FirstOrDefault()?.Id??"";
        int kind=0,visit=++guideVisit;bool only=false;
        dialog=()=>{
            const string p="Overlay/Guide/",list=p+"List/Scroll/Viewport/Content/",info=p+"Info/Details/";
            Overlay("Guide");
            Search(p+"Search","Lookup",term,"搜索祝福名称或效果",v=>term=v);
            for(int i=0;i<3;i++)
            {
                int index=i;string key="Kind"+i;
                Style(p+key,kind==i);Button(p+key,key,new[]{"全部","成长","最终"}[i],()=>kind=index);
            }
            Style(p+"Species",only);Caption(p+"Species","仅看本种族",only?12:6,221);
            Button(p+"Species","Species","仅看本种族",()=>only=!only);
            string query=term.Trim();
            var entries=source.Where(x=>(kind==0||(kind==1)==(x.Category=="growth"))&&(!only||x.SpeciesAllowed)&&
                (x.Blessing.Name.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0||
                descriptions[x.Blessing.Id].IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)).ToArray();
            int selectedItem=Math.Max(0,Array.FindIndex(entries,x=>x.Blessing.Id==reading));
            reading=entries.ElementAtOrDefault(selectedItem)?.Blessing.Id??"";
            panel.Visible(p+"List/Empty",entries.Length==0);panel.Visible(p+"Info/Details",entries.Length>0);
            panel.Text(p+"Info/Heading/Note","共 "+entries.Length+" 项");
            const int size=50;
            int page=selectedItem/size,start=page*size,n=Math.Min(size,entries.Length-start);
            int extra=entries.Length>size?65:0;
            panel.Rect(list.TrimEnd('/'),height:Math.Max(1,((n+4)/5)*158+extra));
            int initialTop=extra+Math.Max(0,(selectedItem-start)/5-2)*158;
            panel.Viewport(p+"List/Scroll",visit+"/"+kind+"/"+only+"/"+page+"/"+query,initialTop);
            if(extra>0)More(list,0,219,page,(entries.Length+size-1)/size,i=>reading=entries[i*size].Blessing.Id);
            for(int i=0;i<Math.Max(47,n);i++)
            {
                string path=list+"Item"+i;
                if(i<47)
                {
                    panel.Visible(path,i<n);
                    if(i>=n)continue;
                    panel.Rect(path,y:extra+2+158*(i/5));
                }
                else panel.Repeat(path,list+"Item0",2+162*(i%5),extra+2+158*(i/5));
                var b=entries[start+i].Blessing;
                Icon(path+"/Icon",b);panel.Text(path+"/Name",b.Name);
                panel.Image(path+"/Tick",m.Blessings.Any(x=>x.Id==b.Id)?"Mark12":"");
                panel.Image(path,b.Id==reading?"CandidateSelected":"Candidate");
                Button(path,"Item"+i,b.Name,()=>reading=b.Id);
            }
            if(n==0)return;
            var current=entries[selectedItem];var trait=current.Blessing;
            Icon(info+"Icon",trait);panel.Text(info+"Name",trait.Name);
            panel.Text(info+"Kind",Caption(current));panel.Effect(info+"Text",descriptions[reading]);
            Portrait(info+"Portrait",m,83,76);panel.Text(info+"Owner",Name(m));
            bool owned=m.Blessings.Any(x=>x.Id==reading);
            panel.Text(info+"State",owned?"本轮已获得":current.SpeciesAllowed?"符合种族条件":"不符合当前种族条件",owned||current.SpeciesAllowed?Green:Red);
        };
    }
}
