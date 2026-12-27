using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Data.Save;

namespace Aura.Core.Adventure.Modes;

internal enum NativeWriteOutcome { NotWritten, Written, Conflict, Unreadable }

// Orders keep their own asset and script evidence. This check answers a narrower question:
// did the original save persist this exact set of markers, or is it still at the prior revision?
internal sealed class NativeWriteReceipt
{
    private readonly string name,created;
    private readonly (string Key,string? Before,string After)[] fields;
    private readonly Action undo;
    private Action? onRecovered;
    private static readonly ConditionalWeakTable<SaveInfo,NativeWriteReceipt> pending=new();
    private NativeWriteReceipt(SaveInfo save,Action rollback,(string Key,string Value)[] changes)
    {
        name=save.Name;created=save.CreatedTime;
        fields=new (string,string?,string)[changes.Length];
        for(int i=0;i<changes.Length;i++)
        {
            var (key,value)=changes[i];
            save.GameVars.TryGetValue(key,out string? prior);
            fields[i]=(key,prior,value);
        }
        undo=rollback;
    }
    internal static NativeWriteOutcome Read(string name,string created,Func<string,SaveInfo?> read,
        IReadOnlyList<(string Key,string? Before,string After)> fields,out Exception? failure)
    {
        failure=null;
        SaveInfo? disk;
        try{disk=read(name);}
        catch(Exception e){failure=e;return NativeWriteOutcome.Unreadable;}
        if(disk?.GameVars==null)return NativeWriteOutcome.Unreadable;
        if(disk.Name!=name||disk.CreatedTime!=created||fields.Count==0)return NativeWriteOutcome.Conflict;
        bool before=true,after=true;
        foreach(var (key,old,value) in fields)
        {
            bool present=disk.GameVars.TryGetValue(key,out var recorded);
            after&=present&&recorded==value;
            before&=old==null?!present:present&&recorded==old;
        }
        return after?NativeWriteOutcome.Written:before?NativeWriteOutcome.NotWritten:NativeWriteOutcome.Conflict;
    }

    internal static void Check(SaveInfo save)=>Check(save,SaveInfo.Load);
    internal static bool CanSave(SaveInfo save,Func<string,SaveInfo?> read,out Exception? reason)
    {
        try{Check(save,read);reason=null;return true;}
        catch(Exception error){reason=error;return false;}
    }
    internal static void Check(SaveInfo save,Func<string,SaveInfo?> read)
    {
        if(!pending.TryGetValue(save,out var check))return;
        if(save.Name!=check.name||save.CreatedTime!=check.created||save.GameVars==null)
            throw new InvalidDataException("原冒险身份已改变，暂不能继续存档。");
        var result=Read(check.name,check.created,read,check.fields,out var error);
        if(result==NativeWriteOutcome.Unreadable)throw new IOException("原冒险暂时无法读取，保留原单等待核对。",error);
        if(result==NativeWriteOutcome.Conflict)throw new InvalidDataException("原冒险存档与本次记录冲突，请重新核对原档。");
        foreach(var f in check.fields)
            if(!save.GameVars.TryGetValue(f.Key,out var actual)||actual!=f.After)
                throw new InvalidDataException("原操作的内存记录已经改变，请重新核对原档。");
        if(result==NativeWriteOutcome.NotWritten)check.Rollback(save);
        pending.Remove(save);
        if(result==NativeWriteOutcome.Written)check.onRecovered?.Invoke();
    }

    private void Rollback(SaveInfo save)
    {
        foreach(var f in fields)
            if(f.Before==null)save.GameVars.Remove(f.Key);else save.GameVars[f.Key]=f.Before;
        undo();
    }

    internal static void StoreField(SaveInfo save,string key,string body)=>Commit(save,()=>{},()=>{},(key,body));
    internal static void Commit(SaveInfo save,Action apply,Action rollback,params (string Key,string Value)[] changes)
        =>Commit(save,apply,rollback,NativeAdventureSave.Write,SaveInfo.Load,changes);
    internal static void Commit(SaveInfo save,Action apply,Action rollback,Action<SaveInfo> write,Func<string,SaveInfo?> read,
        params (string Key,string Value)[] changes)
        =>Commit(save,apply,rollback,write,read,null,changes);
    internal static void Commit(SaveInfo save,Action apply,Action rollback,Action<SaveInfo> write,Func<string,SaveInfo?> read,
        Action? onRecovered,params (string Key,string Value)[] changes)
    {
        if(changes.Length==0)throw new ArgumentException("缺少存档凭据。",nameof(changes));
        // Resolve any earlier uncertain action before changing another field on this same native save.
        if(pending.TryGetValue(save,out _))
        {
            Check(save,read);
            throw new InvalidOperationException("上次存档已核对，请重新读取最新状态后再提交。");
        }
        NativeModes.EnsureRunBaseline(save);
        var check=new NativeWriteReceipt(save,rollback,changes);
        try
        {
            apply();
            foreach(var change in changes)save.GameVars[change.Key]=change.Value;
        }
        catch{check.Rollback(save);throw;}
        try{write(save);}
        catch(Exception original)
        {
            var result=Read(check.name,check.created,read,check.fields,out var error);
            if(result==NativeWriteOutcome.Written)return;
            if(result==NativeWriteOutcome.NotWritten){check.Rollback(save);throw;}
            // Do not replay apply or discard a possibly committed receipt when even a fresh read fails.
            check.onRecovered=onRecovered;
            pending.Add(save,check);
            if(result==NativeWriteOutcome.Conflict)
                throw new InvalidDataException("原冒险存档与本次记录冲突，请重新核对原档。",original);
            throw new IOException("原冒险暂时无法读取，保留原单等待核对。",
                error==null?original:new AggregateException(original,error));
        }
    }
}
