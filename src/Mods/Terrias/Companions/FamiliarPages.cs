using System;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Terrias.Presentation;
using static Terrias.Presentation.BookActions;

namespace Terrias.Companions;

internal sealed class FamiliarPages:ArchivePages
{
    private const string Plan="Terrias/Familiars";
    private readonly IArchiveNavigation nav;
    private readonly IFamiliarTrainingApi training;
    private readonly ScopeRef scope;
    private readonly ArchiveText text;
    internal FamiliarPages(IArchiveNavigation nav,IFamiliarTrainingApi training,ScopeRef scope,ArchiveText text)
    {this.nav=nav;this.training=training;this.scope=scope;this.text=text;}
    internal static bool Eligible(TrainedFamiliar member)=>member.Level==10&&member.Pending==null&&member.Blessings.Count==4;
    private (FamiliarRosterSnapshot Roster,TrainedFamiliar Member) Current(string id)
    {
        var snapshot=Read(training.GetOwnRoster(scope,Plan));
        var member=snapshot.Members.FirstOrDefault(x=>x.Partner==id)??throw new InvalidOperationException("当前使魔已不可用。");
        return (snapshot,member);
    }
    private string Describe(FamiliarBlessingOption b)=>b.Name+"\n"+text.Plain(b.Description);
    public override void Bind(ArchiveSpread page)
    {
        string? id=page.Selected?.Key;
        if(page.Chapter is "Blessings" or "Rebirth")page.Button("Right/Confirm",null);
        if(page.Chapter=="Growth")for(int i=0;i<4;i++)page.Button("Right/Stage"+i,null);
        if(id==null)return;
        page.Tool("祝福图鉴",()=>Guide(id));
        page.Tool("往轮历程",()=>History(id));
        switch(page.Chapter)
        {
            case "Roster":page.Tool("修改名字",()=>Rename(id));break;
            case "Growth":
                page.Tool("成长路线",()=>Growth(id));
                for(int i=0;i<4;i++)
                {
                    int index=i;
                    page.Button("Right/Stage"+i,()=>Growth(id,index));
                }
                break;
            case "Blessings":
                bool pending=page.Details?.Fields["ChoiceId"].Length>0;
                page.Button("Right/Confirm",pending?()=>Choose(id,page.Details!.Fields["ChoiceId"]):null,pending?"选择祝福":"暂无待选");
                break;
            case "Rebirth":
                page.Button("Right/Confirm",page.Details?.Fields["Eligible"]=="1"?()=>Rebirth(id):null);
                break;
        }
    }
    private void Rename(string id)
    {
        var (snapshot,member)=Current(id);string name=member.Name,op=Intent();
        nav.Sheet(()=>{
            var s=new ArchiveSheet(member.Name,"修改名字");
            s.Left.Text("当前等级　"+member.Level+"\n重生次数　"+member.Rebirths);
            s.Right.Input(name,v=>name=v);
            s.Right.Button("保存名字",()=>nav.Finish(training.Rename(scope,Plan,id,name.Trim(),snapshot.Revision,op),"名字已保存。"),true);
            return s;
        });
    }
    private void Growth(string id,int selected=0)
    {
        nav.Sheet(()=>{
            var (_,member)=Current(id);
            var s=new ArchiveSheet(member.Name+" · 成长路线","节点详情");
            s.Left.Text("Lv.1　初始状态");
            for(int i=0;i<4;i++)
            {
                int index=i,level=(i+1)*2;
                string title=i<member.Blessings.Count?member.Blessings[i].Name:member.Pending?.AtLevel==level?"待选择":"未获得";
                s.Left.Button("Lv."+level+"　"+title,()=>{selected=index;nav.Refresh();});
            }
            s.Left.Text("Lv.10　完成四项选择后可以重生");
            int at=(selected+1)*2;
            s.Right.Text("Lv."+at+"　"+(at==8?"最终祝福":"成长祝福"));
            if(selected<member.Blessings.Count)s.Right.Text(Describe(member.Blessings[selected]));
            else if(member.Pending?.AtLevel==at&&member.PendingUnavailable!=null)s.Right.Text(member.PendingUnavailable);
            else if(member.Pending?.AtLevel==at)s.Right.Button("查看本次候选",()=>Choose(id,member.Pending.Id));
            else s.Right.Text("达到对应等级并完成之前的选择后开放。");
            return s;
        });
    }
    private void Choose(string id,string choiceId)
    {
        var (snapshot,member)=Current(id);
        var choice=member.Pending;
        if(choice==null||choice.Id!=choiceId){nav.ReturnToPage();nav.Message("候选已变化，请重新查看。");return;}
        string op=Intent();var selected=choice.Options.FirstOrDefault();
        nav.Sheet(()=>{
            var s=new ArchiveSheet(member.Name+" · "+choice.AtLevel+" 级祝福","本次选择");
            foreach(var option in choice.Options)
                s.Left.Button((selected==option?"◆　":"")+option.Name,()=>{selected=option;nav.Refresh();});
            if(selected!=null)
            {
                var original=selected;
                s.Right.Text(Describe(original));
                s.Right.Button("选择此项",()=>nav.Confirm("选择祝福",member.Name+" 将获得 "+original.Name+"。本轮无法重新选择。",()=>
                    nav.Finish(training.ChooseBlessing(scope,Plan,id,choice.Id,original.Id,snapshot.Revision,op),"已获得 "+original.Name)));
            }
            return s;
        });
    }
    private void Rebirth(string id)
    {
        var (snapshot,member)=Current(id);
        if(!Eligible(member)){nav.ReturnToPage();nav.Message("需达到 10 级并完成四项祝福选择。");return;}
        string op=Intent();
        nav.Confirm("重生",member.Name+"　资质 "+member.Aptitude+"　第 "+(member.Rebirths+1)+" 轮\n"
            +string.Join("、",member.Blessings.Select(x=>x.Name))+"\n以上祝福和本轮经验将清除。保留名字与本轮记录，重新确定资质，从 1 级开始。已封存的冒险出发资料保持不变。",()=>
            nav.Finish(training.Rebirth(scope,Plan,id,snapshot.Revision,op),"已重生，上一轮可在往轮历程查阅。"));
    }
    private IFamiliarHistoryApi Archive=>training as IFamiliarHistoryApi??throw new InvalidOperationException("当前来源不提供成长档案。");
    private void History(string id)
    {
        var (_,member)=Current(id);var rows=Read(Archive.History(scope,Plan,id));var chosen=rows.FirstOrDefault();int page=0;
        nav.Sheet(()=>{
            var s=new ArchiveSheet(member.Name+" · 往轮历程","本轮结束时");
            if(member.Rebirths>rows.Count)s.Left.Text("有 "+(member.Rebirths-rows.Count)+" 轮未留存明细。");
            Pages(s.Left,rows,ref page,n=>{page=n;nav.Refresh();},x=>s.Left.Button("第 "+x.Cycle+" 轮",()=>{chosen=x;nav.Refresh();}));
            if(chosen!=null)
            {
                s.Right.Text("第 "+chosen.Cycle+" 轮　等级 "+chosen.Level+"　资质 "+chosen.Aptitude);
                foreach(var blessing in chosen.Blessings)s.Right.Text(Describe(blessing));
            }
            return s;
        });
    }
    private void Guide(string id)
    {
        var (_,member)=Current(id);var entries=Read(Archive.Guide(scope,Plan,id));
        int page=0;string search="";bool only=false;string selected="";
        nav.Sheet(()=>{
            var s=new ArchiveSheet("祝福图鉴","祝福详情");
            s.Left.Input(search,x=>search=x);
            s.Left.Button("按名称或效果查找",()=>{page=0;nav.Refresh();});
            s.Left.Button(only?"显示全部":"仅看本种族适用项",()=>{only=!only;page=0;nav.Refresh();});
            var list=entries.Where(x=>(!only||x.SpeciesAllowed)&&SpiritArchive.Match(Describe(x.Blessing),search.Trim())).ToArray();
            Pages(s.Left,list,ref page,n=>{page=n;nav.Refresh();},x=>s.Left.Button(x.Blessing.Name,()=>{selected=x.Blessing.Id;nav.Refresh();}));
            var current=list.FirstOrDefault(x=>x.Blessing.Id==selected)??list.FirstOrDefault();
            if(current!=null)
            {
                var b=current.Blessing;
                s.Right.Text((current.Category switch{"growth"=>"成长祝福","final-generic"=>"通用最终祝福","final-tag"=>"标签最终祝福",_=>"种族最终祝福"})+"　阶位 "+current.Tier);
                s.Right.Text(Describe(b));
                s.Right.Text(member.Blessings.Any(x=>x.Id==b.Id)?"本轮已获得":current.SpeciesAllowed?"符合种族条件，实际候选仍受等级、资质和互斥规则影响。":"不符合当前种族条件。");
            }
            return s;
        });
    }
}
