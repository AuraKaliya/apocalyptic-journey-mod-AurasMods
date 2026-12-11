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
            a.Book.Prefab==b.Book.Prefab && a.Book.Order==b.Book.Order && a.Book.OperationPrefab==b.Book.OperationPrefab && a.Book.Factory==b.Book.Factory && a.Book.Chapters.SequenceEqual(b.Book.Chapters) &&
            (a.Book.Inventory==b.Book.Inventory || a.Book.Inventory!=null && b.Book.Inventory!=null && Equivalent(a.Book.Inventory,b.Book.Inventory)));
    private static bool ValidBook(ArchiveBook book)
    {
        if(book.OperationPrefab is string path&&(string.IsNullOrWhiteSpace(path)||!path.EndsWith(".prefab",StringComparison.Ordinal)||
            path.Split('/').Any(x=>x.Length==0||x=="."||x=="..")||path.Contains('\\')))return false;
        if(book.Inventory!=null)return ValidSource(book.Inventory) && book.Inventory.Book==null;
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
            var check=access.CheckControl();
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
            catalog.Pages.Add(key,page);
            catalog.owners.Add(key,access);
            access.OnClose(()=>{catalog.Pages.Remove(key);catalog.owners.Remove(key);catalog.Changed?.Invoke();});
            catalog.Changed?.Invoke();
            return Result<Unit>.Success(Unit.Value);
        }
    }
}
