using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Aura.Core.Content.Catalog;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json.Linq;

namespace Aura.Stage08.Tests;

// Deserialized native inventories can retain only Vars.Id when the original table row
// is no longer installed. Exercise that representation without starting Unity.
internal static class InventoryMigrationChecks
{
    internal static void Run(SessionAccess owner)
    {
        var rules=new AdventureInventory();
        const string retired="AtlasA_Retired";
        if(rules.Register(owner,new[]{"AtlasB_Other"},Array.Empty<string>()).IsSuccess||
           !rules.Register(owner,new[]{retired},Array.Empty<string>()).IsSuccess||
           !rules.Register(owner,new[]{retired},Array.Empty<string>()).IsSuccess)
            throw new Exception("Retirement requires the declaring owner and idempotent registration.");
        var method=typeof(AdventureInventory).GetMethod("Reconcile",BindingFlags.NonPublic|BindingFlags.Instance)!;
        var native=method.GetParameters().Single().ParameterType;
        var role=FormatterServices.GetUninitializedObject(native);
        object New(string name)
        {
            var field=native.GetField(name)!;
            var item=Activator.CreateInstance(field.FieldType)!;field.SetValue(role,item);return item;
        }
        var deck=(IList)New("cardList");var reserve=(IList)New("UnCardList");
        var attached=(IDictionary)New("enchasedDict");var archive=(Dictionary<string,string>)New("SpecialVarMap");
        var row=deck.GetType().GetGenericArguments().Single();
        object Card(string id,string instance,bool missing=false)
        {
            var value=FormatterServices.GetUninitializedObject(row);
            if(!missing)row.GetProperty("data")!.SetValue(value,new Dictionary<string,string>{{"Id",id},{"Name","same name"}});
            row.GetProperty("Vars")!.SetValue(value,new Dictionary<string,string>{{"Id",id},{"InstanceID",instance},{"mod","preserved"}});
            return value;
        }
        var live=Card("AtlasA_Official","1");var unknown=Card("AtlasB_NotInstalled","2",true);
        deck.Add(live);deck.Add(Card(retired,"3",true));reserve.Add(Card(retired,"4"));reserve.Add(unknown);
        attached["3"]=Card("AtlasA_Enchantment","5");attached["1"]=Card("AtlasA_Enchantment","6");
        method.Invoke(rules,new[]{role});method.Invoke(rules,new[]{role});
        var copy=archive.Values.Select(JObject.Parse).Single(r=>(string?)r["instance"]=="3");
        if(deck.Count!=1||reserve.Count!=1||!ReferenceEquals(deck[0],live)||!ReferenceEquals(reserve[0],unknown)||
            attached.Count!=1||!attached.Contains("1")||archive.Count!=2||(string?)copy["zone"]!="deck"||
            (string?)copy["vars"]!["mod"]!="preserved"||(string?)copy["enchantment"]!["vars"]!["InstanceID"]!="5")
            throw new Exception("Only retired physical instances and their own enchantments may leave playable zones.");
        Console.WriteLine("pass retired inventory, stable identities, physical enchantments and repeat restoration");
    }
}
