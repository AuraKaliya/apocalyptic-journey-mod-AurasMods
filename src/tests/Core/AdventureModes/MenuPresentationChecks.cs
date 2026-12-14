using System;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Presentation;
using Aura.Core.Registration;
using Newtonsoft.Json.Linq;

namespace Aura.Adventure.Tests;

internal static class MenuPresentationChecks
{
    private static void Require(bool ok,string reason)
    {
        if(!ok)throw new InvalidOperationException(reason);
    }
    internal static void Run()
    {
        var original=new ModeSpec("Sample","旅途","Normal",Array.Empty<ModeSectionSpec>());
        var name=new GuiText("旅途","旅途","Journey","旅");
        var detail=new GuiText("第一章\n挑战首领","第一章\n挑戰首領","Chapter 1\nFace a boss","第一章\nボス戦");
        var updated=original.WithMenuText(name,detail);
        var declaration=new AdventureModePoints.Declaration("Menu",updated);
        var snapshot=(AdventureModePoints.Declaration)RegistrationData.Thaw(RegistrationData.Freeze(declaration),typeof(AdventureModePoints.Declaration))!;
        Require(original.MenuTitle==null&&original.MenuDescription==null&&name.Equals(snapshot.Spec.MenuTitle)&&detail.Equals(snapshot.Spec.MenuDescription),
            "Menu art needs an independent, immutable title and description after registration.");
        Require(detail.Resolve("zh-CN")==detail.Chinese&&detail.Resolve("zh-Hant")==detail.Traditional&&
                detail.Resolve("zh-TW")==detail.Traditional&&detail.Resolve("en-US")==detail.English&&
                detail.Resolve("ja")==detail.Japanese&&detail.Resolve(null)==detail.Chinese,"The menu language was not resolved consistently.");
        Require(JToken.DeepEquals(AdventureModeService.GameplayFields(JObject.FromObject(original)),
            AdventureModeService.GameplayFields(JObject.FromObject(snapshot.Spec))),"Changing menu copy invalidated a gameplay snapshot.");
        var entry=new GuiEntry("Settings","妙妙工具",GuiArea.SettingsHome);
        var localized=entry.WithLocalizedTitle(new GuiText("妙妙工具","妙妙工具","AuraTools","AuraTools"));
        Require(entry.LocalizedTitle==null&&localized.LocalizedTitle?.Resolve("zh-CN")=="妙妙工具"&&
            localized.LocalizedTitle.Resolve("en")=="AuraTools"&&localized.Id==entry.Id,"Localization changed the registered settings identity.");
        var label=GuiControls.SettingsLabel("Label","通用设置\n管理本人的预设");
        var action=GuiControls.SettingsToggle("Enable",true,false);
        var off=GuiControls.SettingsToggle("Enable",false);
        var row=GuiControls.SettingsRow("Field",label,action);
        Require(row.Children.Count==2&&label.Children.Select(n=>n.Text).SequenceEqual(new[]{"通用设置","管理本人的预设"})&&
            label.Text=="通用设置\n管理本人的预设"&&!action.Enabled&&off.Enabled&&
            action.Resource==off.Resource&&action.ActionRole==GuiActionRole.Switch&&off.ActionRole==action.ActionRole&&
            action.Selected&&!off.Selected&&action.Text=="开启"&&off.Text=="关闭",
            "The settings row lost its description or failed to distinguish the two toggle states.");
        var all=GuiControls.Choice("All","全部",true);
        var store=GuiControls.Choice("Stored","仅仓库",false,false);
        var filter=GuiControls.Segments("Filter",all,store);
        Require(filter.Children.All(c=>c.ActionRole==GuiActionRole.Segment)&&filter.Children[0].Selected&&
            !filter.Children[1].Enabled&&all.ActionRole==GuiActionRole.Choice,"Segments lost scope or mutated the source controls.");
        foreach(var group in new[]{new[]{all},new[]{store,store},new[]{all,GuiControls.Choice("Other","其它",true)},new[]{all,off}})
        {
            try{GuiControls.Segments("Bad",group);throw new InvalidOperationException("Invalid segment group accepted.");}
            catch(ArgumentException){}
        }
        var check=GuiControls.CheckBox("Include","保留",true);
        var media=GuiControls.ResourceSelector("Portrait",label,GuiControls.Action("Show","预览"),GuiControls.Action("Change","更换"));
        Require(check.ActionRole==GuiActionRole.CheckBox&&check.Selected&&media.Children.Select(n=>n.Key)
            .SequenceEqual(new[]{"Label","Show","Change"}),"Checkbox inclusion or separate preview/change action was lost.");
        var request=new ChoiceRequest("Replace",default,"替换存档",
            new[]{new ChoiceOption("Keep","保留存档"),new ChoiceOption("Replace","替换并新开")},allowReselect:false,allowInspection:false);
        var dialog=request.AsDialog("无法撤销。",true);
        Require(request.DialogMessage==null&&dialog.DialogMessage=="无法撤销。"&&dialog.Destructive&&dialog.CanCancel&&
            !dialog.AllowInspection&&!dialog.AllowReselect&&dialog.Options.First().Id=="Keep","The dialog altered its actions or selected the destructive option first.");
        bool rejected=false;
        try{new ChoiceRequest("One",default,"单项",new[]{request.Options[0]},allowInspection:false).AsDialog("确认");}
        catch(ArgumentException){rejected=true;}
        Require(rejected,"Malformed dialogs cannot be rendered safely.");
        Console.WriteLine("menu: localized mode registration, gameplay identity, settings rows and confirmation actions");
    }
}
