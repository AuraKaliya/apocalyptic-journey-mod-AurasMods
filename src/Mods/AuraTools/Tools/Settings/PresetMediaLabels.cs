using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Xml;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using AuraTools.Storage;

namespace AuraTools.Presentation;

internal sealed partial class SettingsPanel
{
    private const string MaterialSettings="Core/Media.CardMaterial.Parameters";
    private readonly Dictionary<(string Key,string Value),GuiText> previewNames=new();
    private readonly Dictionary<string,(SettingSnapshot Field,string? Json,HashSet<PublishedResourceRef> Resources)> previewResources=new(StringComparer.Ordinal);
    private static bool IsMediaMap(string key)=>key==MaterialSettings||key.StartsWith("Core/Media.Subjects.",StringComparison.Ordinal);
    private static bool IsMediaOption(string key,out PresentationSlot slot)
    {
        const string prefix="Core/Media.";
        slot=default;
        return key.StartsWith(prefix,StringComparison.Ordinal)&&Enum.TryParse(key.Substring(prefix.Length),out slot)&&
            Enum.IsDefined(typeof(PresentationSlot),slot);
    }

    internal MediaPanel? MediaEditor;
    private static bool MediaSetting(SettingSnapshot field,out PresentationSlot slot)
    {
        const string subjects="Core/Media.Subjects.";
        slot=PresentationSlot.CardMaterial;
        if(field.Kind!=SettingValueKind.Text)return false;
        if(field.Key==MaterialSettings)return true;
        return IsMediaOption(field.Key.StartsWith(subjects,StringComparison.Ordinal)?
            "Core/Media."+field.Key.Substring(subjects.Length):field.Key,out slot);
    }
    private GuiSettingsTool? MediaTool()=>MediaEditor!=null&&menuItems.TryGetValue("tool:AuraTools/Media",out var route)
        &&string.IsNullOrEmpty(route.Tool?.Unavailable)?route.Tool:null;
    private Result<Unit> ManageMedia(SettingSnapshot field)
    {
        var editor=MediaEditor;
        var route=MediaTool();
        var live=settings.GetEffectiveSetting(field.Key,context);
        if(editor==null||route==null||!live.IsSuccess||!SameField(live.Value,field)||!MediaSetting(field,out var slot))
            return ResourceError(CoreErrorCode.StaleRevision);
        if(!live.Value.CanWrite||!live.Value.DeclarationAvailable)return ResourceError(CoreErrorCode.NotAuthorized);
        StopMedia();status="";focusItem="field:"+field.Key;
        return editor.OpenFromSetting(directory,route,context,slot);
    }
    private string MediaSummary(string key,PresentationSlot slot,string value)
    {
        if(IsMediaMap(key))return MapSummary(key,value);
        if(value.Length==0)return SettingValue(key,null);
        if(value=="native:card")return NativeText;
        if(ResolveOption(value) is {Published.Descriptor.DisplayName:not null} named)return ResourceTitle(named);
        var choices=presentation.GetPresentationChoices(context,slot,"*");
        if(!choices.IsSuccess)return SourceUnavailable;
        var option=choices.Value.Options.FirstOrDefault(o=>o.Id==value||o.Resource==value);
        if(option==null)return SourceUnavailable;
        if(option.Title!=option.Id&&option.Title!=option.Resource)return option.Title;
        return ResolveOption(option.Resource) is {} media?ResourceTitle(media):SourceUnavailable;
    }

    // Freeze the release that the proposed preference means here. A retry of an already submitted
    // intent bypasses this check, and a disconnected or unchecked group never blocks another one.
    private void FreezePreviewResources(PresetPlan plan,IReadOnlyDictionary<string,SettingSnapshot> current,bool replan)
    {
        if(!replan)previewResources.Clear();
        foreach(var row in plan.Rows)
        {
            if(row.Blocked!=null||!previewChanges.Contains(row.Key)||!current.TryGetValue(row.Key,out var field)||
                field.Kind!=SettingValueKind.Resource&&!MediaSetting(field,out _))continue;
            if(replan&&field.Writer==SettingWriter.Personal&&previewResources.ContainsKey(row.Key))continue;
            previewResources[row.Key]=(field,row.ProposedJson,ProposedResources(field,row.ProposedJson));
        }
    }
    private bool PreviewResourcesCurrent(IEnumerable<string> keys)=>keys.All(key=>
        !previewResources.TryGetValue(key,out var expected)||expected.Resources.SetEquals(ProposedResources(expected.Field,expected.Json)));
    private HashSet<PublishedResourceRef> ProposedResources(SettingSnapshot field,string? json)
    {
        var refs=new HashSet<PublishedResourceRef>();
        string value=Display(json??field.DefaultJson);
        if(field.Kind==SettingValueKind.Resource)
        {
            var option=ResolveOption(value);
            if(option==null&&json==null&&field.NativeResource!=null)option=ResolveOption(field.NativeResource);
            if(option?.Published!=null)refs.Add(option.Published.Identity);
            return refs;
        }
        if(!MediaSetting(field,out var slot)||value.Length==0)return refs;
        void Include(string selection,string subject)
        {
            if(selection.Length==0||selection=="native:card")return;
            if(!selection.StartsWith("resource:",StringComparison.Ordinal))
            {
                var choices=presentation.GetPresentationChoices(context,slot,subject);
                if(choices.IsSuccess)selection=choices.Value.Options.FirstOrDefault(o=>o.Id==selection)?.Resource??selection;
            }
            if(ResolveOption(selection)?.Published is {} resource)refs.Add(resource.Identity);
        }
        if(!IsMediaMap(field.Key))Include(value,"*");
        else try
        {
            foreach(var row in SettingsFiles.Read(value).Elements())
            {
                string id=(string?)row.Attribute("item")??row.Name.LocalName;
                if(field.Key==MaterialSettings)Include(id,"*");
                else if((string?)row.Attribute("type")=="string")Include(row.Value,id);
            }
        }
        catch(Exception error) when(error is XmlException or SerializationException or ArgumentException)
        { /* An unreadable map is already marked in the preview. Ordinary free-form text is never parsed. */ }
        return refs;
    }

    // 只有这两类 Core 字段在字符串中存放映射。玩家填写的普通文本即使形似 JSON 也照常显示。
    private string MapSummary(string key,string value)
    {
        try
        {
            var map=SettingsFiles.Read(value);
            if((string?)map.Attribute("type")!="object")return UnreadableText;
            if(key==MaterialSettings)
            {
                int parameters=map.Elements().SelectMany(style=>style.Elements()).Sum(subject=>subject.Elements().Count());
                return T($"{parameters} 个参数",$"{parameters} 個參數",$"Parameters: {parameters}",$"パラメータ {parameters} 件");
            }
            int subjects=map.Elements().Count();
            return T($"{subjects} 个对象",$"{subjects} 個對象",$"Targets: {subjects}",$"対象 {subjects} 件");
        }
        catch(Exception error) when(error is XmlException or SerializationException or ArgumentException)
        {return UnreadableText;}
    }

    // 在生成预览时按有差异的槽位取一次名称。只收录提供者声明的标题，排除仅以资源地址命名的候选。
    private void CollectPreviewNames(PresetPlan plan,IReadOnlyDictionary<string,SettingSnapshot> current)
    {
        previewNames.Clear();
        static GuiText Localize(Func<string,string> title)=>new(title("zh-CN"),title("zh-Hant"),title("en"),title("ja"));
        GuiText? RegisteredName(string address)
        {
            var resource=ResolveOption(address)?.Published;
            return resource?.Descriptor.DisplayName==null?null:Localize(locale=>GuiControls.ResourceTitle(resource,locale));
        }
        var names=new Dictionary<(PresentationSlot Slot,string Value),string>();
        var read=new HashSet<(PresentationSlot Slot,string Subject)>();
        void Collect(PresentationSlot slot,string subject)
        {
            if(!read.Add((slot,subject)))return;
            var choices=presentation.GetPresentationChoices(context,slot,subject);
            if(!choices.IsSuccess)return;
            foreach(var option in choices.Value.Options)
            {
                if(option.Id==option.Title||option.Resource==option.Title)continue;
                names.TryAdd((slot,option.Id),option.Title);
                names.TryAdd((slot,option.Resource),option.Title);
            }
        }
        foreach(var row in plan.Rows)
        {
            if(!previewChanges.Contains(row.Key)||row.Blocked!=null||!current.TryGetValue(row.Key,out var field))continue;
            if(!IsMediaOption(row.Key,out var slot))
            {
                if(field.Kind!=SettingValueKind.Resource)continue;
                slot=field.ResourceKinds.Contains(ResourceKind.Audio)||field.EffectiveResourceKind==ResourceKind.Audio
                    ?PresentationSlot.Voice:PresentationSlot.RoleSkin;
            }
            var values=new[]{row.CurrentJson,row.ProposedJson}.Where(v=>v!=null&&v!="null").Select(Display)
                .Where(v=>v.Length!=0&&v!="native:card"&&v!=field.NativeResource).Distinct(StringComparer.Ordinal).ToArray();
            if(values.Length==0)continue;
            var registered=values.Select(RegisteredName).ToArray();
            if(registered.Any(label=>label==null))Collect(slot,"*");
            if(slot==PresentationSlot.RoleSkin&&presentation is IRegisteredPresentationSubjects index&&
                values.Where((v,i)=>registered[i]==null).Any(v=>!names.ContainsKey((slot,v))))
            {
                var subjects=index.ListSubjects(context,slot);
                if(subjects.IsSuccess)foreach(var subject in subjects.Value.Keys)
                {
                    Collect(slot,subject);
                    if(values.Where((v,i)=>registered[i]==null).All(v=>names.ContainsKey((slot,v))))break;
                }
            }
            var titles=values.Select((v,i)=>registered[i]??(names.TryGetValue((slot,v),out var title)?
                new GuiText(title,title,title,title):null)).ToArray();
            for(int i=0;i<values.Length;i++)
            {
                string LabelFor(string locale)
                {
                    string? label=titles[i]?.Resolve(locale);
                    if(string.IsNullOrEmpty(label)||label==values[i])
                        return (slot==PresentationSlot.RoleSkin?new GuiText("立绘","立繪","Portrait","立ち絵"):
                            new GuiText("素材","素材","Asset","素材")).Resolve(locale)+" "+(i+1);
                    return titles.Count(t=>t?.Resolve(locale)==label)>1?label+" · "+(i+1):label!;
                }
                previewNames[(row.Key,values[i])]=Localize(LabelFor);
            }
        }
    }
}
