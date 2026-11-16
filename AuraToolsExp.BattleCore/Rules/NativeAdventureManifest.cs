using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;
public static class NativeAdventureManifest
{
    public const string Schema="aura.ordinary-campaign.v1";
    public static JObject EncodeValue(StateValue value)=>new(){["type"]=value.Kind.ToString(),["value"]=value.Kind switch{StateValueKind.Boolean=>(JToken)new JValue(value.AsBoolean()),StateValueKind.Int32=>new JValue(value.AsInt32()),StateValueKind.Int64=>new JValue(value.AsInt64()),StateValueKind.Float32=>new JValue(value.AsFloat32Bits().ToString("X8",System.Globalization.CultureInfo.InvariantCulture)),StateValueKind.Float64=>new JValue(value.AsFloat64Bits().ToString("X16",System.Globalization.CultureInfo.InvariantCulture)),StateValueKind.Text or StateValueKind.Symbol=>new JValue(value.AsText()),_=>throw new ArgumentException("Asset fields cannot capture live references.")}};
    public static StateValue DecodeValue(JObject row)=>((string)row["type"]!) switch{"Boolean"=>StateValue.Boolean((bool)row["value"]!),"Int32"=>StateValue.Int32((int)row["value"]!),"Int64"=>StateValue.Int64((long)row["value"]!),"Float32"=>StateValue.Float32Bits(unchecked((int)uint.Parse((string)row["value"]!,System.Globalization.NumberStyles.HexNumber))),"Float64"=>StateValue.Float64Bits(unchecked((long)ulong.Parse((string)row["value"]!,System.Globalization.NumberStyles.HexNumber))),"Text"=>StateValue.Text((string)row["value"]!),"Symbol"=>StateValue.Symbol((string)row["value"]!),_=>throw new NotSupportedException("Unknown adventure asset field.")};
    public static JObject Create(JObject assets)=>new(){["schema"]=Schema,["profile"]="ordinary-native",["developmentStatus"]="implemented-unverified",["qualified"]=false,["nativeWitch"]="17f9f212b1dfea9d075e43393b2e83a0da1f1c15f2a54cdb36a432c8a305566b",["nativeAllScripts"]=NativeDifficultyPrograms.AssemblyHash,["acquisition"]=NativeAcquisition.Manifest(),["assets"]=assets,["externalChoices"]=new JArray("map-layout","map-next","event","rewards","card-choice","bless-choice","shop","destiny","enchantment","deck-equip","relic-equip","rest-food","return-home"),["entropy"]=new JArray("BlessingChoiceGenerator.SelectBlessings:Guid.NewGuid","PlayerManager.SelectFoods:Guid.NewGuid"),["terminalRules"]=new JObject{["normalWinThresholdWithoutSix"]=30,["normalWinThresholdWithSix"]=32,["readyExitThreshold"]=32,["battleVictoryIsAdventureWin"]=false},["programs"]=new JArray(NativeAdventurePrograms.All.Concat(NativeAdventureScriptPrograms.All).Concat(NativeAdventureUiPrograms.All).Concat(NativeBattleEntryPrograms.All).Concat(NativeAdventureStoragePrograms.All).Concat(NativeAdventureRecoveryPrograms.All).Select(p=>new JObject{["id"]=p.Id,["fingerprint"]=p.Fingerprint}))};
    public static JObject Read(RuleArchiveCandidate archive)
    {
        var document=JObject.Parse(Encoding.UTF8.GetString(archive.Files["campaign.json"].ToArray()));if((string?)document["schema"]!=Schema||(string?)document["profile"]!="ordinary-native")throw new NotSupportedException("Re-export the ordinary-adventure campaign contract.");
        if(archive.NativeAssemblies["Witch"]!=(string?)document["nativeWitch"]||archive.NativeAssemblies["AllScripts"]!=(string?)document["nativeAllScripts"])throw new NotSupportedException("Campaign source identity differs.");
        var programs=((JArray)document["programs"]!).ToDictionary(p=>(string)p["id"]!,p=>(string)p["fingerprint"]!);foreach(var expected in NativeAdventurePrograms.All.Concat(NativeAdventureScriptPrograms.All).Concat(NativeAdventureUiPrograms.All).Concat(NativeBattleEntryPrograms.All).Concat(NativeAdventureStoragePrograms.All).Concat(NativeAdventureRecoveryPrograms.All))if(!programs.TryGetValue(expected.Id,out var fingerprint)||fingerprint!=expected.Fingerprint)throw new NotSupportedException("Frozen adventure program changed: "+expected.Id);return document;
    }
}
