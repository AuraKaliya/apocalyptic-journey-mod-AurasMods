using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Presentation.Library;

// Compatibility for pre-0.1.146 authored prefab paths. New books always supply their own page bindings.
internal sealed class LegacyArchivePages:ArchivePages
{
    internal static readonly string[] OldSections={"Collection","Training","Inventory","Formation"};
    private readonly IArchiveNavigation nav;
    private readonly ArchiveBook book;
    private readonly Func<bool> canManage;
    private readonly Action<string> manage;
    private string target="";
    internal LegacyArchivePages(IArchiveNavigation nav,ArchiveBook book,Func<bool> canManage,Action<string> manage)
    {this.nav=nav;this.book=book;this.canManage=canManage;this.manage=manage;}
    public override LibraryArchive Source(string id,LibraryArchive primary)=>id=="Inventory"?book.Inventory??primary:primary;
    public override void Bind(ArchiveSpread p)
    {
        var row=p.Selected;
        Action? edit=row!=null&&canManage()?()=>manage(row.Key):null;
        if(book.Inventory==null)
        {
            if(p.Chapter=="Growth"&&edit!=null)p.Tool("培养管理",edit);
            return;
        }
        void Field(string key)=>p.Text("Right/"+key,p.Details?.Fields.GetValueOrDefault(key,"")??"");
        p.Text("Right/Name",row?.Name??"");
        if(p.Chapter=="Inventory")
        {
            p.Text("Left/Count","仓库    "+p.Records.Count+" 件");
            p.Text("Right/Context",p.Context.Length==0?book.Inventory.Title:target);
            p.Portrait("Right/Mount/Icon",row);
            foreach(var k in "Quality Wearer Primary Extra0 Extra1 Extra2 Extra3 Set Preset".Split(' '))Field(k);
            return;
        }
        p.Text("Right/Level",row?.Detail??"");
        if(p.Chapter!="Collection")
        {
            p.Text("Left/Focus",row?.Name??"");p.Text("Left/Count","共 "+p.Records.Count+" 只");
        }
        if(p.Chapter!="Formation")p.Portrait("Right/Showcase/Body",row,true);
        if(p.Chapter=="Training")
        {
            foreach(var k in "Experience Aptitude Origin0 Origin1 Origin2 Origin3 Skill0/Name Skill1/Name Skill2/Name Passive Element".Split(' '))Field(k);
            p.Button("Right/Manage",edit,write:true);return;
        }
        foreach(var k in new[]{"Health","Attack","Armor"})Field(k);
        bool formation=p.Chapter=="Formation";
        for(int i=0;i<6;i++)
        {
            var member=p.Records.FirstOrDefault(x=>x.Slot==i+1);
            string prefix=formation?"Right/Roster/Position"+i+"/Slot":"Left/Roster/Slot"+i;
            p.Show(prefix+"/Empty",member==null);p.Show(prefix+"/Filled",member!=null);
            p.Portrait(prefix+"/Filled/Portrait",member);
            if(formation)p.Text("Right/Roster/Position"+i+"/Name",member?.Name??"空位");
        }
        if(formation)
        {
            p.Text("Right/Capacity",p.Records.Count(x=>x.Slot.HasValue)+" / 6");
            p.Text("Right/Position",row?.Slot is int slot?"当前位于第 "+slot+" 位":"");
            return;
        }
        void Change(int category){target="为「"+row!.Name+"」更换装备";nav.Open("Inventory",row.Key,category,true);}
        p.Button("Right/Train",row==null?null:()=>nav.Open("Training"));
        p.Button("Right/Change",row==null?null:()=>Change(0));
        for(int i=0;i<5;i++)
        {
            string path="Right/Worn/Part"+i;int category=i+1;
            var icon=p.Details?.Icons.ElementAtOrDefault(i);
            p.Image(path+"/Icon",icon);p.Show(path+"/Symbol",icon==null);
            p.Button(path,row==null?null:()=>Change(category));
        }
    }
}
