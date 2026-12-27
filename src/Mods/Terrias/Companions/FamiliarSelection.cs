using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;

namespace Terrias.Companions;

internal sealed partial class FamiliarHouse
{
    private static readonly string[] Filters={"全部使魔","有待选祝福","可重生","已重生过"};
    private static readonly string[] Order={"默认顺序","等级从高到低","资质从高到低","名字顺序"};
    internal static bool Pending(TrainedFamiliar m)=>m.Pending!=null||m.PendingUnavailable!=null;
    internal static bool Eligible(TrainedFamiliar m)=>m.Level==10&&!Pending(m)&&m.Blessings.Count==4;
    private static string Level(int n)=>"Lv. "+n;
    private static string Turn(int n)=>"第 "+n+" 轮";
    private static string Stats(TrainedFamiliar m)=>Level(m.Level)+"　·　资质 "+m.Aptitude+"　·　"+Turn(m.Rebirths+1);
    private ContentSnapshot? Profile(TrainedFamiliar m)
    {
        if(profiles.TryGetValue(m.Partner,out var cached))return cached;
        var source=catalog.ResolveNative(ContentKind.Partner,m.Partner,scope);
        return profiles[m.Partner]=source.IsSuccess&&source.Value.IsAvailable?source.Value:null;
    }
    private string Species(TrainedFamiliar m)
    {
        string? name=Profile(m)?.Name;
        return string.IsNullOrWhiteSpace(name)||name==m.Partner?"":name!;
    }
    private string Name(TrainedFamiliar m)=>!string.IsNullOrWhiteSpace(m.Name)&&m.Name!=m.Partner?m.Name:
        Species(m) is {Length:>0} species?species:"未命名使魔";
    private static string Fit(string name,int count)
    {
        if(name.Length<=count)return name;
        int end=count-1;
        if(char.IsHighSurrogate(name[end-1]))end--;
        return name.Substring(0,end)+"…";
    }
    private void Glow(string path,TrainedFamiliar m,bool lit=false)
    {
        string tint=m.Partner switch{
            "Partner_10001"=>"A7B0EF","Partner_10002"=>"B98AFB","Partner_10003"=>"987DFA","Partner_10005"=>"CFB8DE",
            "Terrias_terrias_dusk"=>"FFA440","Terrias_terrias_star_clay_doll"=>"9CDAFF",
            "Terrias_terrias_sandrone_cat"=>"FFA68F",_=>"C3A6FF"};
        panel.Image(path+"/Glow","Light",lit?Gold+"F0":tint+"BA");
    }
    private void Search(string path,string key,string value,string hint,Action<string> change)
    {
        panel.Field(path,key,value,hint,32);fields.Add(key,change);
        panel.Visible(path+"/Icon",true);panel.Image(path+"/Icon","SearchLens","FFFFFF");
        panel.Visible(path+"/Clear",value.Length>0);
        if(value.Length>0)
        {
            panel.Visible(path+"/Clear/Label",false);
            panel.Visible(path+"/Clear/Icon",true);
            panel.Image(path+"/Clear/Icon","Close",Gold);
            panel.Rect(path+"/Clear/Icon",x:21,width:19,height:19);
            Button(path+"/Clear","Clear"+key,"清空",()=>change(""));
        }
    }
    private TrainedFamiliar? Selection(IReadOnlyList<TrainedFamiliar> all)
    {
        const string left="Selection/";
        string term=search.Trim();
        var matches=all.Where(m=>(filter switch{1=>Pending(m),2=>Eligible(m),3=>m.Rebirths>0,_=>true})&&
            (term.Length==0||Name(m).IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0||
             Species(m).IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0));
        var rows=(sort switch{1=>matches.OrderByDescending(m=>m.Level),2=>matches.OrderByDescending(m=>m.Aptitude),
            3=>matches.OrderBy(Name,StringComparer.CurrentCulture),_=>matches}).ToArray();
        int index=Array.FindIndex(rows,m=>m.Partner==selected);
        if(retain)
        {
            retain=false;
            if(index<0&&(filter!=0||term.Length!=0))
            {
                search="";filter=0;
                return Selection(all);
            }
        }
        if(index<0&&rows.Length>0){index=0;Select(rows[0]);}
        var member=index<0?null:rows[index];
        int pageSize=cards?9:8,start=Math.Max(0,index)/pageSize*pageSize,count=Math.Min(pageSize,rows.Length-start);
        bool paging=rows.Length>pageSize;
        Search(left+"Search","Search",search,"搜索昵称或种族",v=>search=v);
        panel.Rect(left+"Search",width:paging?285:503);
        if(paging)
        {
            int pages=(rows.Length+pageSize-1)/pageSize,at=start/pageSize;
            void Page(string key,string label,int x,int delta)
            {
                string path=left+key;
                panel.Repeat(path,left+"Sort",x,0);panel.Rect(path,width:98);
                panel.Rect(path+"/Rim",width:98);
                panel.Visible(path+"/Icon",false);panel.Rect(path+"/Label",x:3,width:92);
                panel.Text(path+"/Label",label);Style(path,false);
                Button(path,key,label,()=>Select(rows[((at+pages+delta)%pages)*pageSize]));
            }
            Page("Previous","‹ 上页",296,-1);Page("Next",(at+1)+" / "+pages+" ›",405,1);
        }
        void OptionButton(string key,string label,int glyph,bool active,Action run)
        {
            Caption(left+key,label,glyph,key=="Switch"?171:132);
            Style(left+key,active);Button(left+key,key,label,run);
        }
        OptionButton("Sort",new[]{"排序","等级 ↓","资质 ↓","名字"}[sort],7,sort!=0,()=>Options(true));
        OptionButton("Filter",new[]{"筛选","待选","可重生","已重生"}[filter],6,filter!=0,()=>Options(false));
        OptionButton("Switch",cards?"小屋视图":"名册视图",cards?9:8,false,()=>cards=!cards);
        bool list=cards&&count>0;
        panel.Visible(left+"Room",!list);panel.Visible(left+"Roster",list);panel.Visible(left+"Empty",count==0);
        if(count==0)
        {
            panel.Text(left+"Empty/Text",all.Count==0?"暂无可查看的使魔":"没有符合条件的使魔");
            panel.Visible(left+"Empty/Clear",all.Count>0);
            if(all.Count>0)Button(left+"Empty/Clear","ClearFilters","清空条件",()=>{filter=0;search="";});
        }
        else if(dialog==null)
        {
            Shortcut("PrevMember","上一个使魔",()=>Select(rows[(index+rows.Length-1)%rows.Length]));
            Shortcut("NextMember","下一个使魔",()=>Select(rows[(index+1)%rows.Length]));
        }
        if(list)
        {
            panel.Text(left+"Roster/Heading/Title",term.Length==0?Filters[filter]:"搜索结果");
            panel.Text(left+"Roster/Heading/Note",rows.Length+" / "+all.Count);
        }
        for(int i=0;i<(list?9:8);i++)
        {
            string path=left+(list?"Roster/Member":"Room/Resident")+i;
            panel.Visible(path,i<count);
            if(i>=count)continue;
            var m=rows[start+i];bool on=m==member,ready=Eligible(m),pending=Pending(m);
            Button(path,"Member"+i,Name(m),()=>Select(m));
            Portrait(path+"/Portrait",m,list?149:202,list?105:190);
            Glow(path,m,on);
            panel.Text(path+"/Name",Fit(Name(m),list?14:9),on?Gold:Ivory);
            if(list)
            {
                panel.Image(path,on?"CandidateSelected":"Candidate");
                panel.Text(path+"/Status",pending?"待选祝福":ready?"可重生":"",ready?Green:Gold);
                panel.Text(path+"/Level",Level(m.Level));
                panel.Text(path+"/Info","资质 "+m.Aptitude+"　·　"+Turn(m.Rebirths+1));
            }
            else
            {
                int cols=Math.Min(count-4*(i/4),4);
                bool outer=i%4 is 0 or 3;
                panel.Rect(path,24+i%4*235+(4-cols)*235/2,(i<4?(outer?38:29):(outer?342:350))+(count<=4?150:0));
                panel.Image(path+"/Base",on?"LitPad":"Pad");
                panel.Image(path+"/Plate",on?"LitPlate":"Plate");
                panel.Image(path+"/Pointer",on?"Pointer":"");
                panel.Text(path+"/Level",Level(m.Level)+(pending?"  |  待选":ready?"  |  可重生":""),ready?Green:pending?Gold:Muted);
            }
        }
        return member;
    }
    private void Options(bool sorting)
    {
        dialog=()=>{
            const string p="Overlay/Options/";
            Overlay("Options");panel.Text(p+"Title",sorting?"使魔排序":"筛选使魔");
            for(int i=0;i<4;i++)
            {
                int index=i;string key="Option"+i,label=(sorting?Order:Filters)[i];
                Style(p+key,i==(sorting?sort:filter));panel.Text(p+key+"/Label",label);
                Button(p+key,key,label,()=>{if(sorting)sort=index;else filter=index;dialog=null;});
            }
        };
    }
}
