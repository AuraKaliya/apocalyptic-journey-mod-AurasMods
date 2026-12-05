using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;

namespace AuraTools.Storage
{
    internal static partial class LegacySettings
    {
        private static Result<Unit> RegisterHistory(ISystemFileApi files)
        {
            for (int i=1; i<5; i++)
            {
                int version=i;
                var result=files.RegisterDataMigration("LoggingSettings",version,5,"AuraTools.Logging."+version+".To5",json=>UpgradeLogging(json,version));
                if (!result.IsSuccess) return result;
            }
            // The old aggregate reader normalized earlier versions to 33, preserving already supplied current-format sections.
            for (int i=1; i<33; i++)
            {
                int version=i;
                var result=files.RegisterDataMigration("MatchExperienceSettings",version,33,"AuraTools.Match."+version+".To33",json=>UpgradeMatch(json,version));
                if (!result.IsSuccess) return result;
            }
            return Result<Unit>.Success(Unit.Value);
        }

        private static XElement? Property(XElement obj, string key, string type)
        {
            var value=obj.Element(key);
            if (value!=null && (string?)value.Attribute("type")!=type) throw new InvalidDataException("Invalid "+key+" data type.");
            return value;
        }
        private static bool Flag(XElement obj,string key,bool fallback=false) =>
            Property(obj,key,"boolean") is XElement value ? bool.Parse(value.Value) : fallback;
        private static int Number(XElement obj,string key,int fallback) =>
            Property(obj,key,"number") is XElement value ? int.Parse(value.Value,CultureInfo.InvariantCulture) : fallback;
        private static string StringValue(XElement obj,string key,string fallback="") => Property(obj,key,"string")?.Value ?? fallback;
        private static void Put(XElement obj,string key,string type,string value)
        {
            var node = new XElement(key,new XAttribute("type",type),value);
            if (obj.Element(key) is XElement old) old.ReplaceWith(node); else obj.Add(node);
        }
        private static void PutNumber(XElement obj,string key,int value)=>Put(obj,key,"number",value.ToString(CultureInfo.InvariantCulture));
        private static void PutFlag(XElement obj,string key,bool value)=>Put(obj,key,"boolean",value?"true":"false");
        private static void Move(XElement source,string key,XElement destination,string name)
        {
            if (source.Element(key) is not XElement old) return;
            var value=new XElement(old){ Name=name }; destination.Element(name)?.Remove(); destination.Add(value); old.Remove();
        }
        private static string[] List(XElement obj,string key)
        {
            var node=Property(obj,key,"array");
            if(node==null) return Array.Empty<string>();
            return node.Elements().Select(item=>(string?)item.Attribute("type")=="string" ? item.Value.Trim() :
                throw new InvalidDataException("Invalid string in "+key)).Where(s=>s.Length>0).ToArray();
        }
        private static void PutList(XElement obj,string key,string[] values)
        {
            var list=new XElement(key,new XAttribute("type","array"),values.Select(s=>new XElement("item",new XAttribute("type","string"),s)));
            obj.Element(key)?.Remove(); obj.Add(list);
        }
        private static string Choice(string value,string fallback,params string[] options) =>
            options.FirstOrDefault(option=>string.Equals(option,value.Trim(),StringComparison.OrdinalIgnoreCase)) ?? fallback;
        private static int Clamp(int value,int min,int max)=>Math.Max(min,Math.Min(max,value));

        private static Result<string> UpgradeLogging(string json,int version)
        {
            var root=Read(json);
            var sources=List(root,"enabledSources");
            var types=List(root,"unityLogTypes");
            bool unity=Flag(root,"mirrorUnityLog"), commands=Flag(root,"mirrorCommandsLog");
            string level=StringValue(root,"minimumLevel","Info"), stack=StringValue(root,"stackTraceMode","ErrorsOnly");
            int queue=Number(root,"maxQueueLength",1024);
            var comparer=StringComparer.OrdinalIgnoreCase;
            bool high=version<2 && (unity || commands || sources.Contains("Unity",comparer) || sources.Contains("Command",comparer) ||
                types.Contains("Log",comparer) || comparer.Equals(stack,"All") || queue>=4096);
            bool warnings=version<3 && comparer.Equals(level,"Warning") && !unity && !commands &&
                (root.Element("enabledSources")==null || sources.Distinct(comparer).SequenceEqual(new[]{"AuraTools"},comparer)) &&
                !types.Contains("Log",comparer) && comparer.Equals(stack,"ErrorsOnly") && queue<=1024;
            if(high || warnings)
            {
                level="Info"; stack="ErrorsOnly"; unity=false; commands=false; queue=Math.Min(queue<=0?1024:queue,1024);
                PutList(root,"unityLogTypes",new[]{"Warning","Error","Exception","Assert"});
            }
            else if(root.Element("unityLogTypes")!=null) PutList(root,"unityLogTypes",types.Distinct(comparer).ToArray());
            if(sources.Length>0) { unity &= sources.Contains("Unity",comparer); commands &= sources.Contains("Command",comparer); }
            root.Element("enabledSources")?.Remove();
            level=Choice(level,"Info","Debug","Log","Info","Warn","Warning","Error","Exception","Assert");
            if(level=="Log")level="Debug"; else if(level=="Warn")level="Warning"; else if(level=="Exception"||level=="Assert")level="Error";
            stack=Choice(stack,"ErrorsOnly","None","Off","Always","All","ErrorsOnly");
            Put(root,"minimumLevel","string",level); Put(root,"stackTraceMode","string",stack=="None"?"Off":stack=="Always"?"All":stack);
            string name=StringValue(root,"fileNamePattern","AuraTools-{date}.log").Trim();
            Put(root,"fileNamePattern","string",name.Length==0?"AuraTools-{date}.log":name);
            PutFlag(root,"mirrorUnityLog",unity); PutFlag(root,"mirrorCommandsLog",commands);
            PutNumber(root,"maxQueueLength",Clamp(queue,128,65536)); PutNumber(root,"flushIntervalMs",Clamp(Number(root,"flushIntervalMs",1000),100,10000));
            PutNumber(root,"maxRetainedLogFiles",Clamp(Number(root,"maxRetainedLogFiles",10),1,50));
            foreach (string key in new[]{"includedCommandTags","excludedCommandTags"})
                if(root.Element(key)!=null) PutList(root,key,List(root,key).Distinct(comparer).ToArray());
            PutNumber(root,"schemaVersion",5);
            return Result<string>.Success(Write(root));
        }

        private static XElement Object(XElement parent,string key)
        {
            if(Property(parent,key,"object") is XElement found) return found;
            var result=new XElement(key,new XAttribute("type","object")); parent.Add(result); return result;
        }
        private static void Defaults(XElement instance,XElement defaults)
        {
            foreach(var field in defaults.Elements())
            {
                if(instance.Element(field.Name) is not XElement present) { instance.Add(new XElement(field)); continue; }
                if((string?)present.Attribute("type")!=(string?)field.Attribute("type")) throw new InvalidDataException("Invalid field "+field.Name);
                if((string?)field.Attribute("type")=="object") Defaults(present,field);
            }
        }
        private static void ClampField(XElement obj,string field,int fallback,int min,int max)
        {
            int value=Number(obj,field,fallback); PutNumber(obj,field,Clamp(value<=0?fallback:value,min,max));
        }
        private const string MatchDefaults =
            "{\"starterDeck\":{\"enabled\":false,\"mode\":\"Global\",\"globalProfile\":{\"roleId\":\"\",\"displayName\":\"全局自定义开局\",\"inheritCards\":false,\"inheritRelics\":false,\"cardIds\":[],\"relicIds\":[]},\"roles\":{}}," +
            "\"safeBox\":{\"enabled\":false},\"modSync\":{\"enabled\":false},\"cardRefresh\":{\"enabled\":false}," +
            "\"feast\":{\"enabled\":true,\"maxBatchCount\":64,\"cg\":{\"schemaVersion\":1,\"enabled\":true,\"roles\":{},\"defaultPresentation\":{\"mode\":\"fullscreenFade\",\"fit\":\"cover\",\"fadeIn\":0.35,\"hold\":1.5,\"fadeOut\":0.5,\"focusX\":0.5,\"focusY\":0.5,\"safeScale\":1}}}," +
            "\"matchRecords\":{\"enabled\":false,\"statistics\":{\"enabled\":true,\"displayMode\":\"Table\",\"displayScope\":\"Fight\",\"teamFilter\":\"All\",\"captureTeamAvatars\":false,\"maxAvatarEncodePixels\":262144,\"maxAvatarPngBytes\":262144,\"uiRefreshIntervalMs\":1000,\"submitBatchIntervalMs\":250,\"maxEventsPerBatch\":24},"+
            "\"replay\":{\"enabled\":false,\"autoRecordLimit\":20,\"chunkTargetBytes\":262144,\"video\":{\"quality\":\"720p\",\"framesPerSecond\":30,\"includeUi\":true,\"includeAudio\":true}}}}";

        private static Result<string> UpgradeMatch(string json,int version)
        {
            var root=Read(json);
            var oldMeter=Property(root,"damageMeter","object"); var records=Property(root,"matchRecords","object");
            if(records==null && oldMeter!=null)
            {
                records=Object(root,"matchRecords"); PutFlag(records,"enabled",Flag(oldMeter,"enabled"));
                var stats=new XElement(oldMeter){Name="statistics"}; PutFlag(stats,"enabled",true); records.Add(stats);
            }
            oldMeter?.Remove();
            var feast=Object(root,"feast"); var cg=Object(feast,"cg");
            bool oldCg=Number(feast,"schemaVersion",2)<2 || feast.Element("playCg")!=null || feast.Element("defaultPresentation")!=null || feast.Element("roles")!=null;
            if(oldCg)
            {
                PutFlag(cg,"enabled",Flag(feast,"playCg",true)); feast.Element("playCg")?.Remove();
                Move(feast,"defaultPresentation",cg,"defaultPresentation"); Move(feast,"roles",cg,"roles");
            }
            if(version<6) PutFlag(feast,"enabled",true);
            PutNumber(feast,"schemaVersion",2); PutNumber(feast,"maxBatchCount",Clamp(Number(feast,"maxBatchCount",64),1,128));
            NormalizeStarter(Object(root,"starterDeck"));
            Defaults(root,Read(MatchDefaults));
            var statistics=Object(Object(root,"matchRecords"),"statistics");
            if(Flag(statistics,"friendlyOnly")) Put(statistics,"teamFilter","string","Friendly");
            statistics.Element("friendlyOnly")?.Remove();
            Put(statistics,"displayMode","string",Choice(StringValue(statistics,"displayMode"),"Table","Bars"));
            Put(statistics,"displayScope","string",Choice(StringValue(statistics,"displayScope"),"Fight","Adventure"));
            Put(statistics,"teamFilter","string",Choice(StringValue(statistics,"teamFilter"),"All","Friendly","Enemy"));
            ClampField(statistics,"maxAvatarEncodePixels",262144,4096,1048576); ClampField(statistics,"maxAvatarPngBytes",262144,16384,1048576);
            ClampField(statistics,"uiRefreshIntervalMs",1000,100,2000); ClampField(statistics,"submitBatchIntervalMs",250,50,1000);
            ClampField(statistics,"maxEventsPerBatch",24,1,64);
            var replay=Object(Object(root,"matchRecords"),"replay");
            ClampField(replay,"autoRecordLimit",20,1,500); ClampField(replay,"chunkTargetBytes",262144,32768,1048576);
            var video=Object(replay,"video"); Put(video,"quality","string",Choice(StringValue(video,"quality"),"720p","1080p")); PutNumber(video,"framesPerSecond",30);
            PutNumber(root,"schemaVersion",33);
            return Result<string>.Success(Write(root));
        }

        internal static void NormalizeStarter(XElement starter,int envelopeVersion=2)
        {
            var global=Object(starter,"globalProfile");
            var roles=Object(starter,"roles");
            string[] oldFields={"cardIds","deckSize","preferRoleModProfile","selectedProfileByRole"};
            bool oldShape=oldFields.Any(k=>starter.Element(k)!=null) || new[]{global}.Concat(roles.Elements()).Any(p=>
                p.Element("enabled")!=null || p.Element("deckSize")!=null || p.Element("derivedFromProfileId")!=null);
            bool legacy=Number(starter,"schemaVersion",oldShape?1:envelopeVersion)<2;
            if(List(global,"cardIds").Length==0 && starter.Element("cardIds")!=null)Move(starter,"cardIds",global,"cardIds");
            foreach(string retired in oldFields)starter.Element(retired)?.Remove();
            PutNumber(starter,"schemaVersion",2);
            Put(starter,"mode","string",Choice(StringValue(starter,"mode"),"Global","RoleSpecific"));
            NormalizeProfile(global,false,false);
            var normalized=new System.Collections.Generic.Dictionary<string,XElement>(StringComparer.OrdinalIgnoreCase);
            foreach(var field in roles.Elements())
            {
                string fallback=(string?)field.Attribute("item")??field.Name.LocalName;
                bool empty=(string?)field.Attribute("type")=="null";
                if(!empty && (string?)field.Attribute("type")!="object")throw new InvalidDataException("职业开局需要对象 "+fallback);
                var role=empty?new XElement("profile",new XAttribute("type","object")):new XElement(field);
                string id=StringValue(role,"roleId").Trim();
                if(id.Length==0)id=fallback.Trim();
                if(id!="*")
                {
                    id=id.TrimStart('*');
                    string suffix=id.StartsWith("career_",StringComparison.OrdinalIgnoreCase)?id.Substring(7):id;
                    if(suffix.Length!=0&&suffix.All(c=>c>='0'&&c<='9'))id="career_"+suffix;
                }
                if(id.Length==0)continue;
                Put(role,"roleId","string",id);
                if(empty){PutFlag(role,"inheritCards",true);PutFlag(role,"inheritRelics",true);}
                NormalizeProfile(role,true,legacy);
                var entry=Read("{"+LegacyPresetReader.Quote(id)+":{}}").Elements().Single();
                entry.Add(role.Elements());normalized[id]=entry;
            }
            roles.ReplaceNodes(normalized.Values);
        }

        private static void NormalizeProfile(XElement profile,bool role,bool old)
        {
            var cards=List(profile,"cardIds"); var relics=List(profile,"relicIds");
            PutList(profile,"cardIds",cards.Take(15).ToArray()); PutList(profile,"relicIds",relics.Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToArray());
            PutFlag(profile,"inheritCards",role && (old?cards.Length==0:Flag(profile,"inheritCards")));
            PutFlag(profile,"inheritRelics",role && (old || Flag(profile,"inheritRelics")));
            foreach(string retired in new[]{"enabled","deckSize","derivedFromProfileId"}) profile.Element(retired)?.Remove();
        }
    }
}
