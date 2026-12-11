using System;
using System.Collections.Generic;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Presentation;

internal static class BookActions
{
    internal const string OperationPrefab="Assets/Core/GUI/LibraryBook/Prefabs/ArchiveOperation.prefab";
    internal static string Intent()=>Guid.NewGuid().ToString("N");
    internal static T Read<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new InvalidOperationException(result.Error.Message);
    internal static void Finish<T>(this IArchiveOperations nav,Result<T> result,string success,bool origin=false)
    {
        nav.ReturnToPage(origin&&result.IsSuccess);
        nav.Message(result.IsSuccess?success:result.Error.Message);
    }
    internal static void Pages<T>(ArchiveColumn column,IReadOnlyList<T> rows,ref int page,Action<int> jump,Action<T> draw,int size=10)
    {
        int last=Math.Max(0,(rows.Count-1)/size);
        int current=page=Math.Clamp(page,0,last);
        if(rows.Count==0)column.Text("暂无符合条件的记录");
        if(last>0)column.Text("第 "+(current+1)+" / "+(last+1)+" 页");
        if(current>0)column.Button("上一页",()=>jump(current-1));
        for(int i=current*size;i<Math.Min(rows.Count,(current+1)*size);i++)draw(rows[i]);
        if(current<last)column.Button("下一页",()=>jump(current+1));
    }
}
