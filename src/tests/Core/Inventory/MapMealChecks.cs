using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Inventory;

namespace Aura.Economy.Tests;

internal static class MapMealChecks
{
    private static void Require(bool condition,string message)
    {
        if(!condition)throw new InvalidOperationException(message);
    }

    internal static void Run()
    {
        // Equal definitions still represent distinct native objects.
        string Item()=>new string('a',3);
        string original=Item(),withdrawn=Item(),pending=Item(),duplicate=Item();
        var rows=new VaultRows<string>(new[]{withdrawn},Array.Empty<string>(),
            new[]{original,withdrawn,duplicate,duplicate},new[]{pending},new[]{withdrawn});
        Require(!rows.Removed(original)&&rows.Removed(withdrawn),"The vault hid a different copy of the same card.");
        Require(rows.Route(original,true,false)==("",false,true)&&rows.Route(withdrawn,false,false)==("",true,true),
            "The vault lost the transfer direction of a committed item.");
        Require(rows.Route(pending,true,false)==("",false,false)&&rows.Route(pending,true,true).Error.Length!=0,
            "The incoming reference bypassed the full-deck guard.");
        Require(rows.Route(duplicate,true,false).Error.Length!=0&&rows.Route(withdrawn,true,false).Error.Length!=0&&
            rows.Route(Item(),true,false).Error.Length!=0,"Ambiguous, already removed or stale inventory references were accepted.");

        foreach(bool entering in new[]{true,false,true})
        {
            var room=new LocalMealCursor(5,63);
            int portions=1;
            room.Advance(63,_=>{
                if(!NativeInventoryHost.MealAllowed(false,entering,entering,true))return false;
                portions++;return true;
            });
            Require(portions==6,"A click during the reveal must finish the same rest, including on re-entry.");
        }
        Require(!NativeInventoryHost.MealAllowed(false,true,true,false)&&
            !NativeInventoryHost.MealAllowed(false,true,false,true)&&!NativeInventoryHost.MealAllowed(true,false,false,true)&&
            !NativeInventoryHost.MealAllowed(true,true,true,true),"A new request or a departing room bypassed the curtain guard.");
        var batch=new LocalMealCursor(13,9);
        var seen=new List<int>();
        bool Eat(int index){seen.Add(index);return index!=0&&index!=2;}
        Require(batch.Advance(9,Eat)&&seen.SequenceEqual(Enumerable.Range(0,11)),"The whole batch must complete on the click, skipping missing portions.");
        Require(batch.Advance(128,Eat)&&seen.Count==11&&batch.Feedback()=="","A completed meal was replayed or misreported.");
        var partial=new LocalMealCursor(4,8);
        partial.Advance(8,i=>i%2==0);
        Require(partial.Feedback()=="已享用 3 份，未执行 2 份。","Skipped portions must not be presented as delivered.");
        var interrupted=new LocalMealCursor(12,12);
        Require(interrupted.Advance(0,Eat)&&interrupted.Advance(12,Eat)&&seen.Count==11,"A disabled batch resumed.");
        var failed=new LocalMealCursor(2,2);
        try{failed.Advance(2,_=>throw new ApplicationException("Native action failed."));}
        catch(ApplicationException){}
        Require(failed.Advance(2,Eat)&&seen.Count==11,"A failed meal was issued to the native action twice.");
        Require(failed.Feedback()=="已享用 1 份，未执行 1 份，另有 1 份结果待核对。","Unknown consumption must be distinct from a skipped portion.");
    }
}
