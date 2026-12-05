using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;

namespace AuraTools.Storage;

internal sealed class ImportedPreset
{
    internal readonly Dictionary<string,PresetChange> Changes = new(StringComparer.Ordinal);
    internal readonly Dictionary<string,string> Origins = new(StringComparer.Ordinal);
    internal readonly List<string> Notices = new();
    internal readonly HashSet<string> Conflicts = new(StringComparer.Ordinal);
    internal PresetData Data => new PresetData(Changes.Values);

    internal void Map(string key,string? value,string from,bool managed=false)
    {
        if (managed) Conflicts.Remove(key);
        else if (Conflicts.Contains(key)) { Notices.Add(from+" 与另一旧字段指向同一设置，请单独选择。"); return; }
        if (Changes.TryGetValue(key,out var prior) && prior.ValueJson!=value && !managed)
        {
            Notices.Add(Origins[key]+" 与 "+from+" 对同一设置给出不同值。"); Conflicts.Add(key); Changes.Remove(key);Origins.Remove(key);return;
        }
        if (managed && Origins.TryGetValue(key,out string old) && old!=from) Notices.Add(old+" 的值采用本预设后来保存的 "+key+"。");
        Changes[key]=new PresetChange(key,value);Origins[key]=from;
    }
}

internal sealed class LegacyPresetReader
{
    private readonly ISettingsApi settings;
    private readonly IPresentationApi media;
    internal LegacyPresetReader(ICoreSession session)
    { settings=session.GetService<ISettingsApi>().Value;media=session.GetService<IPresentationApi>().Value; }
    // Versions refer to individual portable codecs. The adventure archive codec has a v1 envelope and a v2 payload.
    private static readonly Dictionary<string,(int Version,string Switch)> Modules=new(StringComparer.Ordinal) {
        ["gameplay.random-role"]=(1,"AuraTools/Tools.RandomRole"),["gameplay.starter-deck"]=(2,"AuraTools/Tools.StarterDeck"),
        ["gameplay.card-refresh"]=(1,"AuraTools/Tools.CardRefresh"),["gameplay.feast"]=(2,"AuraTools/Tools.Feast"),
        ["presentation.feast-cg"]=(1,"Core/Media.MealScene.Enabled"),["gameplay.safe-box"]=(1,"AuraTools/Tools.SafeBox"),
        ["presentation.skin"]=(5,"Core/Media.RoleSkin.Enabled"),["presentation.battle-bgm"]=(1,"Core/Media.BattleMusic.Enabled"),
        ["presentation.card-use-audio"]=(1,"Core/Media.CardSound.Enabled"),["presentation.pixel-emoji"]=(1,"Core/ShowWorkshopEmoji"),
        ["presentation.skill-cg"]=(10,"Core/Media.SkillScene.Enabled"),["presentation.card-use-cg"]=(1,"Core/Media.CardScene.Enabled"),
        ["presentation.event-cg"]=(3,"Core/Media.EventScene.Enabled"),["records.damage-statistics"]=(1,"AuraTools/Tools.Statistics"),
        ["records.battle-replay"]=(1,"Core/Records.NativeScene"),["multiplayer.mod-sync"]=(1,""),
        ["system.file-logging"]=(5,"Core/Diagnostics.Enabled"),["system.preset-library"]=(1,"AuraTools/Tools.Presets"),
        ["system.mod-health"]=(1,"AuraTools/Tools.Health"),["multiplayer.lobby-status"]=(1,"AuraTools/Tools.LobbyHealth"),
        ["records.adventure-archive"]=(1,"Core/Records.PersonalJournal")
    };
    private static readonly Dictionary<string,string> LogFields=new(StringComparer.Ordinal) {
        ["performanceDiagnostics"]="Performance",["fileNamePattern"]="FileName",["minimumLevel"]="Minimum",["mirrorUnityLog"]="Unity",
        ["mirrorCommandsLog"]="Commands",["stackTraceMode"]="Stack",["maxQueueLength"]="Capacity",["flushIntervalMs"]="Interval",
        ["maxRetainedLogFiles"]="Retained" };
    private static readonly Dictionary<string,(string Career,string Id)> OldSkins=new(StringComparer.OrdinalIgnoreCase) {
        ["AuraToolsExp.career_1.summer_cool"]=("career_1","Bundled.Skin.AmeliaSummer"),
        ["AuraToolsExp.Terrias_wuna_wuna.summer_cool"]=("Terrias_wuna_wuna","Bundled.Skin.WunaSummer"),
        ["AuraToolsExp.Terrias_columbina_columbina.restore_colors"]=("Terrias_columbina_columbina","Bundled.Skin.ColumbinaRestored") };
    private static string Key(XElement x)=>(string?)x.Attribute("item")??x.Name.LocalName;
    private static string Json(XElement field)=>LegacySettings.Write(new XElement("root",new XAttribute("type",(string?)field.Attribute("type")??"string"),field.Nodes()));
    private static string Type(XElement field)=>(string?)field.Attribute("type")??"string";
    internal static string Quote(string value)
    { using var b=new MemoryStream();new DataContractJsonSerializer(typeof(string)).WriteObject(b,value);return Encoding.UTF8.GetString(b.ToArray()); }
    private static int Version(XElement? field,int fallback) => field==null?fallback:Type(field)=="number" && int.TryParse(field.Value,out int v)&&v>=1?v:int.MaxValue;
    internal static bool ReadsSettings(XElement module)=>Version(module.Element("minimumReaderVersion"),1)==1 && Version(module.Element("schemaVersion"),1)==1;
    internal Result<ImportedPreset> Read(string json,ScopeRef scope)
    {
        try
        {
            var root=LegacySettings.Read(json);
            if((string?)root.Element("format")!="AuraTools.Preset" || Version(root.Element("schemaVersion"),1)!=1 || Version(root.Element("minimumReaderVersion"),1)>1)
                return Result<ImportedPreset>.Failure(CoreErrorCode.UnsupportedVersion,"不是可读的 AuraTools.Preset 第 1 版文档。");
            if(root.Element("modules") is not XElement modules || Type(modules)!="array")
                return Result<ImportedPreset>.Failure(CoreErrorCode.InvalidInput,"预设没有模块数组。");
            var schema=LegacySettings.ValidatePreset(json);if(!schema.IsSuccess)return Result<ImportedPreset>.Failure(schema.Error);
            var result=new ImportedPreset();
            foreach(var module in modules.Elements().OrderBy(m=>(string?)m.Element("moduleId")=="AuraTools.Settings"?1:0))
            {
                string id=module.Element("moduleId")!.Value;var payload=module.Element("payload")!;
                if(id=="AuraTools.Settings")
                {
                    if(!ReadsSettings(module))
                    {result.Notices.Add(id+" 需要更高版本的设置读写器。"); continue;}
                    if(payload.Element("settings") is not XElement items||Type(items)!="array"){result.Notices.Add(id+" 缺少 settings 数组。");continue;}
                    var seen=new HashSet<string>(StringComparer.Ordinal);
                    foreach(var item in items.Elements())
                    {
                        var key=item.Element("key");var value=item.Element("valueJson");
                        if(key==null||Type(key)!="string"||key.Value.Split('/').Length!=2||!seen.Add(key.Value)||value!=null&&Type(value) is not ("null" or "string"))
                            return Result<ImportedPreset>.Failure(CoreErrorCode.InvalidInput,"已保存的设置身份重复或结构损坏。");
                        result.Map(key.Value,TypeOrNull(value)=="string"?value!.Value:null,id+"/"+key.Value,true);
                    }
                    continue;
                }
                if(!Modules.TryGetValue(id,out var spec)){result.Notices.Add(id+" 没有登记的旧模块读写器。");continue;}
                if(Version(module.Element("minimumReaderVersion"),1)>spec.Version || Version(module.Element("schemaVersion"),1)>spec.Version ||
                    Version(payload.Element("schemaVersion"),1)>Math.Max(spec.Version,id=="records.adventure-archive"?2:1))
                {result.Notices.Add(id+" 的模块版本超出当前读取范围。");continue;}
                if(id=="gameplay.starter-deck")
                {
                    var converted=new XElement(payload);
                    try { LegacySettings.NormalizeStarter(converted,Version(module.Element("schemaVersion"),2)); }
                    catch(Exception e) {Note(result,id,payload,"旧开局格式无效："+e.GetBaseException().Message);continue;}
                    payload=converted;
                }
                foreach(var field in payload.Elements())
                {
                    string name=Key(field),from=id+"/"+name;
                    if(name=="schemaVersion")continue;
                    if(name=="enabled" && spec.Switch.Length!=0) {result.Map(spec.Switch,Json(field),from);continue;}
                    if(id=="system.file-logging" && ReadLog(field,from,result))continue;
                    if(id=="gameplay.feast"&&name=="maxBatchCount"){result.Map("AuraTools/Tools.FeastLimit",Json(field),from);continue;}
                    if(id=="presentation.skin" && name=="selectedSkins"){Skins(field,scope,result,from);continue;}
                    if((id=="presentation.battle-bgm"||id=="presentation.card-use-audio")&&name=="common"){Audio(field,id,scope,result,from);continue;}
                    if(id=="gameplay.starter-deck" && name is "globalProfile" or "roles" or "mode")
                    {
                        if(name=="mode" && (Type(field)!="string" || !new[]{"Global","RoleSpecific"}.Contains(field.Value,StringComparer.OrdinalIgnoreCase)) ||
                            name!="mode" && (Type(field)!="object" || name=="globalProfile" && !ValidProfile(field) || name=="roles" && field.Elements().Any(r=>!ValidProfile(r))))
                            Note(result,from,field,"职业模式或卡组、遗物的字段结构无效。");
                        else { result.Map("AuraTools/Tools.Start."+name,Type(field)=="string"?Json(field):Quote(Json(field)),from);
                            result.Notices.Add(from+" 将用于本人开局草稿，具体卡和遗物在大厅按当前目录核对。"); }
                        continue;
                    }
                    string reason=id=="multiplayer.mod-sync"?"联机准备按房主发布包和资源策略核对。":
                        "当前没有承接这个旧字段的可写项。";
                    Note(result,from,field,reason);
                }
            }
            return Result<ImportedPreset>.Success(result);
        }
        catch(Exception ex){return Result<ImportedPreset>.Failure(CoreErrorCode.InvalidInput,ex.GetBaseException().Message);}
    }
    private static bool ValidProfile(XElement profile)
    {
        if(Type(profile)!="object")return false;
        foreach(string name in new[]{"cardIds","relicIds"})
        {
            var list=profile.Element(name);if(list==null)continue;
            if(Type(list)!="array" || list.Elements().Count()>(name=="cardIds"?15:6) ||
                list.Elements().Any(e=>Type(e)!="string"||string.IsNullOrWhiteSpace(e.Value)) ||
                name=="relicIds" && list.Elements().Select(e=>e.Value).Distinct(StringComparer.Ordinal).Count()!=list.Elements().Count())return false;
        }
        return new[]{"inheritCards","inheritRelics"}.All(n=>profile.Element(n) is not XElement flag || Type(flag)=="boolean");
    }
    private static string? TypeOrNull(XElement? item)=>item==null?null:Type(item);
    private static void Note(ImportedPreset result,string path,XElement old,string reason)
    {
        // Keep opaque payloads in the source. A bounded summary remains readable even for large work libraries.
        string text=Json(old);if(text.Length>140)text=text.Substring(0,140)+"…";
        result.Notices.Add(path+"　"+text+"　"+reason);
    }
    private static bool ReadLog(XElement field,string from,ImportedPreset result)
    {
        string name=Key(field);
        if(LogFields.TryGetValue(name,out var target)){result.Map("Core/Diagnostics."+target,Json(field),from);return true;}
        if(name is not ("unityLogTypes" or "includedCommandTags" or "excludedCommandTags"))return false;
        if(Type(field)!="array"||field.Elements().Any(e=>Type(e)!="string")){Note(result,from,field,"需要字符串数组。");return true;}
        var values=field.Elements().Select(e=>e.Value).ToArray();
        if(name=="unityLogTypes")
        {
            var types=new[]{"Log","Warning","Error","Exception","Assert"};
            if(values.Except(types,StringComparer.OrdinalIgnoreCase).Any()){Note(result,from,field,"含有无法识别的引擎日志类别。");return true;}
            foreach(string type in types)result.Map("Core/Diagnostics.Unity"+type,values.Contains(type,StringComparer.OrdinalIgnoreCase)?"true":"false",from);
        }
        else if(values.Any(v=>v.IndexOfAny(new[]{',','，','|'})>=0))Note(result,from,field,"原标签含分隔符，需在日志设置中核对。");
        else result.Map("Core/Diagnostics."+(name=="includedCommandTags"?"IncludeCommands":"ExcludeCommands"),Quote(string.Join(",",values)),from);
        return true;
    }
    private void Skins(XElement selections,ScopeRef scope,ImportedPreset result,string from)
    {
        if(Type(selections)!="object"){Note(result,from,selections,"需要按职业索引的选择表。");return;}
        string? key=null;var rows=new XElement("root",new XAttribute("type","object"));bool changed=false;
        foreach(var choice in selections.Elements())
        {
            string career=Key(choice),refId=choice.Value,field=from+"/"+career;
            if(Type(choice)!="string"){Note(result,field,choice,"需要外观来源引用。");continue;}
            if(career.Length==0 || career.Length>180){Note(result,field,choice,"无有效职业身份。");continue;}
            var offered=media.GetPresentationChoices(scope,PresentationSlot.RoleSkin,career);if(!offered.IsSuccess){Note(result,field,choice,offered.Error.Message);continue;}
            if(key==null)
            {
                key=offered.Value.Setting;var old=settings.GetEffectiveSetting(key,scope);
                if(!old.IsSuccess){Note(result,from,selections,old.Error.Message);return;}
                if(old.Value.PlayerJson!=null)rows=LegacySettings.Read(LegacySettings.Read(old.Value.PlayerJson).Value);
            }
            string mapped=refId;
            if(refId.Length!=0)
            {
                var alias=OldSkins.FirstOrDefault(p=>string.Equals(p.Value.Career,career,StringComparison.OrdinalIgnoreCase) &&
                    (string.Equals(p.Key,refId,StringComparison.OrdinalIgnoreCase)||string.Equals("AuraToolsExp:"+p.Key,refId,StringComparison.OrdinalIgnoreCase)||
                     string.Equals("AuraToolsExp:"+career+":"+p.Key,refId,StringComparison.OrdinalIgnoreCase)));
                if(alias.Key!=null)mapped="AuraTools/"+alias.Value.Id;
                if(!offered.Value.Options.Any(o=>o.Available&&(o.Id==mapped||o.Resource==mapped)))
                {Note(result,field,choice,"原皮肤来源当前不可用。");continue;}
                mapped=offered.Value.Options.First(o=>o.Available&&(o.Id==mapped||o.Resource==mapped)).Id;
            }
            foreach(var old in rows.Elements().Where(e=>Key(e)==career).ToArray())old.Remove();
            if(mapped.Length!=0)
            {
                var entry=new XElement(choice);entry.Value=mapped;rows.Add(entry);
            }
            changed=true;result.Notices.Add(field+" → "+(mapped.Length==0?"恢复职业默认":mapped));
        }
        if(changed && key!=null)result.Map(key,rows.HasElements?Quote(LegacySettings.Write(rows)):null,from);
    }
    private void Audio(XElement common,string module,ScopeRef scope,ImportedPreset result,string from)
    {
        if(Type(common)!="object"){Note(result,from,common,"需要音频设置对象。");return;}
        var slot=module=="presentation.battle-bgm"?PresentationSlot.BattleMusic:PresentationSlot.CardSound;
        string bundled="AuraTools/Bundled."+(slot==PresentationSlot.BattleMusic?"BattleMusic":"CardSound");
        foreach(var field in common.Elements())
        {
            if(Key(field)!="relativePath"){Note(result,from+"/"+Key(field),field,"没有登记对应的资源参数。");continue;}
            string value=field.Value.Replace('\\','/');var world=media.GetPresentationChoices(scope,slot,"*");
            if(!world.IsSuccess){Note(result,from,field,world.Error.Message);continue;}
            string legacy=slot==PresentationSlot.BattleMusic?"Audio/Global/all/BattleBgm/AuraToolsExp/default-battle-bgm/content.mp3":"Audio/Global/all/CardUse/AuraToolsExp/default-card-use/content.mp3";
            var candidate=world.Value.Options.FirstOrDefault(o=>o.Available && (o.Id==value||o.Resource==value||
                string.Equals(value,legacy,StringComparison.OrdinalIgnoreCase)&&o.Resource==bundled));
            if(candidate==null){Note(result,from,field,"已登记来源中没有此音频。");continue;}
            result.Map(world.Value.Setting,Quote(candidate.Id),from+"/relativePath");
        }
    }
}
