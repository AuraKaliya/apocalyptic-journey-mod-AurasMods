using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Inventory;

namespace Aura.Stage05.Tests;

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

        var batch=new LocalMealCursor(13,9);
        var seen=new List<int>();
        bool Eat(int index){seen.Add(index);return index!=0&&index!=2;}
        Require(!batch.Advance(9,Eat)&&seen.SequenceEqual(Enumerable.Range(0,10)),"A frame must skip unavailable food and take up to eight portions.");
        Require(batch.Advance(128,Eat)&&seen.SequenceEqual(Enumerable.Range(0,11)),"A changed setting expanded the original batch.");
        Require(batch.Advance(128,Eat)&&seen.Count==11,"A completed meal was replayed.");
        var interrupted=new LocalMealCursor(12,12);
        Require(!interrupted.Advance(12,_=>true)&&interrupted.Advance(0,Eat)&&interrupted.Advance(12,Eat)&&seen.Count==11,
            "A disabled meal resumed when the toggle was switched back on.");
        var failed=new LocalMealCursor(2,2);
        try{failed.Advance(2,_=>throw new ApplicationException("Native action failed."));}
        catch(ApplicationException){}
        Require(failed.Advance(2,Eat)&&seen.Count==11,"A failed meal was issued to the native action twice.");
    }
}
