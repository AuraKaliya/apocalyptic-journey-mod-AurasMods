using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;

namespace Aura.Content.Tests;

internal static class HouseArchiveChecks
{
    internal static void Verify(ModuleRound round,string product)
    {
        var services=(RoundServices)typeof(ModuleRound).GetField("services",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(round)!;
        var catalog=services.Views.Archives;
        var selected=catalog.Pages.Where(p=>p.Value.Book?.Entrance!=null).ToDictionary(p=>p.Key,p=>p.Value);
        if(selected.Count!=(product=="Terrias"?2:0))throw new InvalidDataException("Unexpected home entrances "+product);
        if(product!="Terrias")return;
        Check("Spirits","精灵仓库",HouseAnchor.Shore,"Collection",24);
        Check("Familiars","使魔小屋",HouseAnchor.Gate,"Roster",4);
        void Check(string id,string title,HouseAnchor anchor,string initial,int frames)
        {
            string key="Terrias/"+id;
            var page=selected[key];var book=page.Book!;var entry=book.Entrance!;
            if(id=="Spirits"&&(book.Prefab!="Assets/Terrias/GUI/SpiritWarehouse/SpiritWarehouse.prefab"||
                book.Bundle!="spiritwarehouse.bundle"))
                throw new InvalidDataException("Expected the spirit warehouse panel.");
            if(id=="Familiars"&&(book.Prefab!="Assets/Terrias/GUI/FamiliarHouse/FamiliarHouse.prefab"||
                book.Bundle!="familiarhouse.bundle"))
                throw new InvalidDataException("Expected the personal familiar house panel.");
            if(page.Title!=title||entry.Anchor!=anchor||entry.Frames!=frames||book.Chapters[0]!=initial||
                !catalog.Owner(key).IsActive||catalog.Owner(key).Provider.Value!="Terrias")
                throw new InvalidDataException("Unexpected destination "+key);
            var image=services.Content.ReadArchiveAsset("Terrias",entry.Atlas);
            int Read(int at)=>(image[at]<<24)|(image[at+1]<<16)|(image[at+2]<<8)|image[at+3];
            if(Read(0)!=unchecked((int)0x89504e47)||Read(16)%entry.Columns!=0||Read(20)%(entry.Frames/entry.Columns)!=0)
                throw new InvalidDataException("Invalid atlas "+entry.Atlas);
            Console.WriteLine("pass house "+title+" -> "+book.Prefab+" / "+initial);
        }
    }
}
