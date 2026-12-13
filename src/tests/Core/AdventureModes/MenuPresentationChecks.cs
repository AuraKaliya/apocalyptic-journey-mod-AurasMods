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
        var row=GuiControls.SettingsRow("Field",label,action);
        Require(row.Children.Count==2&&label.Children.Select(n=>n.Text).SequenceEqual(new[]{"通用设置","管理本人的预设"})&&
            label.Text=="通用设置\n管理本人的预设"&&!action.Enabled&&action.Resource!=GuiControls.SettingsToggle("Enable",false).Resource,
            "The settings row lost its description or failed to distinguish the two toggle states.");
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
