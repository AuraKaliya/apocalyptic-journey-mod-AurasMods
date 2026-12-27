using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Presentation.Library;

internal sealed class ArchiveCatalog
{
    internal readonly SortedDictionary<string,LibraryArchive> Pages = new(StringComparer.Ordinal);
    private readonly Dictionary<string,SessionAccess> owners = new(StringComparer.Ordinal);
    internal event Action? Changed;
    internal SessionAccess Owner(string key)=>owners[key];
    internal static bool ValidSource(LibraryArchive source)=>source!=null && source.Open!=null &&
        source.Filters.Count is >0 and <=10 && source.Sorts.Count is >0 and <=10 &&
        !source.Filters.Concat(source.Sorts).Any(string.IsNullOrWhiteSpace);
    private static bool Equivalent(LibraryArchive a,LibraryArchive b)=>
        a.Title==b.Title && a.Id==b.Id && a.Placeholder==b.Placeholder && a.StripTitle==b.StripTitle &&
        a.EmptySlotImage==b.EmptySlotImage && a.Filters.SequenceEqual(b.Filters) && a.Sorts.SequenceEqual(b.Sorts) &&
        a.Open==b.Open && (a.Book==b.Book || a.Book!=null && b.Book!=null && a.Book.Bundle==b.Book.Bundle &&
            a.Book.OpenPanel==b.Book.OpenPanel&&a.Book.PanelVisible==b.Book.PanelVisible&&a.Book.DismissPanel==b.Book.DismissPanel&&
            Equals(a.Book.Entrance,b.Book.Entrance) && a.Book.Prefab==b.Book.Prefab && a.Book.Order==b.Book.Order && a.Book.OperationPrefab==b.Book.OperationPrefab && a.Book.Factory==b.Book.Factory && a.Book.Chapters.SequenceEqual(b.Book.Chapters));
    private static bool ValidBook(ArchiveBook book)
    {
        if(book.OperationPrefab is string path&&(string.IsNullOrWhiteSpace(path)||!path.EndsWith(".prefab",StringComparison.Ordinal)||
            path.Split('/').Any(x=>x.Length==0||x=="."||x=="..")||path.Contains('\\')))return false;
        if(book.OpenPanel==null?book.Factory==null:book.Entrance==null||book.Factory!=null||book.OperationPrefab!=null)return false;
        if(book.Entrance is {} e)
        {
            if(string.IsNullOrEmpty(e.Atlas)||!e.Atlas.EndsWith(".png",StringComparison.Ordinal)||e.Atlas.Length<=4||
                e.Atlas.Substring(0,e.Atlas.Length-4).Any(c=>!char.IsLetterOrDigit(c)&&c!='_'&&c!='-')||
                e.Columns is <1 or >32||e.Frames is <1 or >128||e.Frames%e.Columns!=0||
                e.FrameMilliseconds is <20 or >5000||e.Width is <32 or >320||e.Bottom is <-860 or >860||
                e.Left is <-1600 or >1600||e.Right is <-1600 or >1600)return false;
            if(e.Anchor switch {HouseAnchor.Shore=>e.Right-e.Left<2*e.Width,HouseAnchor.Gate=>e.Right!=e.Left,_=>true})return false;
        }
        return book.Chapters.Count>0 && book.Chapters.Distinct(StringComparer.Ordinal).Count()==book.Chapters.Count &&
            book.Chapters.All(id=>!string.IsNullOrWhiteSpace(id) && id.All(c=>char.IsLetterOrDigit(c)||c=='_'));
    }
    internal ILibraryArchiveApi Bind(SessionAccess access)=>new Service(this,access);
    private sealed class Service : ILibraryArchiveApi
    {
        private readonly ArchiveCatalog catalog;
        private readonly SessionAccess access;
        internal Service(ArchiveCatalog catalog,SessionAccess access){this.catalog=catalog;this.access=access;}
        public Result<Unit> Register(LibraryArchive page)
        {
            var check=access.CheckContentControl();
            if(!check.IsSuccess)return check;
            if(page==null || string.IsNullOrWhiteSpace(page.Id) || page.Id.Contains('/') || string.IsNullOrWhiteSpace(page.Title) ||
                !ValidSource(page))
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"需要有效的图书馆条目、筛选和排序选项。");
            if(page.Book is ArchiveBook volume && (!ValidBook(volume) ||
                string.IsNullOrWhiteSpace(volume.Bundle) || !volume.Bundle.EndsWith(".bundle",StringComparison.Ordinal) ||
                volume.Bundle.Any(c=>!char.IsLetterOrDigit(c) && c!='.' && c!='-' && c!='_') ||
                string.IsNullOrWhiteSpace(volume.Prefab) || !volume.Prefab.EndsWith(".prefab",StringComparison.Ordinal)))
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"档案册需要当前提供者的预制体包及有效的书签或仓库来源。");
            if((page.StripTitle==null)!=(page.EmptySlotImage==null) || page.EmptySlotImage is string image &&
                (string.IsNullOrWhiteSpace(page.StripTitle) || !image.EndsWith(".png",StringComparison.Ordinal) ||
                image.Length<=4 || image.Any(c=>!char.IsLetterOrDigit(c) && c!='_' && c!='-' && c!='.')))
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"档案栏需要标题与本 MOD 的 GUI 图片文件名。");
            string key=access.Provider.Value+"/"+page.Id;
            if(catalog.Pages.TryGetValue(key,out var old))
                return catalog.owners[key]==access && Equivalent(old,page)
                    ? Result<Unit>.Success(Unit.Value) : Result<Unit>.Failure(CoreErrorCode.Conflict,"重复的图书馆条目 "+key);
            if(page.Book?.Entrance is {} entry&&catalog.Pages.Values.Any(x=>x.Book?.Entrance?.Anchor==entry.Anchor))
                return Result<Unit>.Failure(CoreErrorCode.Conflict,"该主界面位置已有入口。");
            catalog.Pages.Add(key,page);
            catalog.owners.Add(key,access);
            access.OnClose(()=>{catalog.Pages.Remove(key);catalog.owners.Remove(key);catalog.Changed?.Invoke();});
            catalog.Changed?.Invoke();
            return Result<Unit>.Success(Unit.Value);
        }
    }
}
