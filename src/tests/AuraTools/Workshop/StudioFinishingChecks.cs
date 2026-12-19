using System;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Core.Presentation;

namespace Aura.Content.Tests;

internal static class StudioFinishingChecks
{
    internal static void RestoreChains(IWorkshopApi api,Action enter,Func<ViewHost.Instance> current,
        Action<string,string?> act,Func<int> deposited)
    {
        static T Take<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new InvalidOperationException(result.Error.Message);
        static void Check(bool ok,string what){if(!ok)throw new InvalidOperationException(what);}
        var work=Take(api.OpenDraft(WorkKind.Card,"chain",true));
        work.Content.Name="初光";
        work.Content.Description="命中 3 点。";
        work.Content.Art=new PixelArt{Width=1,Height=1,Frames={new PixelFrame{Rgba=new byte[4]}}};
        work.Content.Nodes.Add(new WorkNode{Kind=WorkNodeKind.Damage,Id="hit",Amount=3});
        work.Content.Edges.Add(new WorkEdge{From="start",To="hit"});
        var history=(IWorkshopEditHistoryApi)api;
        var original=Take(history.OpenEditor(Take(api.SaveDraft(work))));
        original.Draft.Content.Nodes[1].Amount=8;
        original.Draft.Content.Description="命中 8 点。";
        Take(history.RecordEdit(original,original.Draft.Content,new WorkEditorView()));
        int baseline=deposited();
        enter();
        void Make(string description)
        {
            Check(current().Components["Proof"].Card!.Description==description&&current().Components["Save"].Enabled,
                "展开简单链后未标记待保存，或未保留手写正文。");
            act("Craft",null);
            act("ConfirmCraft",null);
            Check(deposited()==++baseline,"展开简单链后立即制作未使用同一修订。");
        }
        Make("命中 8 点。");
        act("WorkUndo",null);
        Check(!current().Components["WorkUndo"].Enabled&&current().Components["WorkRedo"].Enabled,
            "展开简单链创建了多余撤销点或清空了重做栈。");
        Make("命中 3 点。");
        Check(Take(api.OpenDraft(WorkKind.Card,"chain")).Content.Blueprint==null,"直接制作不应覆盖原始简单链。");
        act("WorkRedo",null);
        Check(current().Components["Proof"].Card!.Description=="命中 8 点。","重做未恢复蓝图。");
        act("Save",null);
        Check(Take(api.OpenDraft(WorkKind.Card,"chain")).Content.Blueprint!=null,"保存遗漏了展开后的执行图。");
        act("Close",null);
    }

    internal static void Run(Func<ViewHost.Instance> current,Action<string,string?> act,Func<int> deposited)
    {
        static void Check(bool ok,string what){if(!ok)throw new InvalidOperationException(what);}
        void Click(string key,string? value=null)=>act(key,value);
        bool Has(string key)=>current().Components.ContainsKey(key);
        string Read(string key)=>current().Components[key].Text;
        string Face()=>current().Components["Proof"].Card!.Description;
        Click("ToggleProof");
        Check(!Has("Proof")&&Has("ToggleProof"),"收起实时预览时丢失展开入口。");
        Click("ToggleProof");
        Click("Name","破晓之前的最后一道晨光壁垒");
        Check(Has("NameWarning")&&Read("Name")=="破晓之前的最后一道晨光壁垒","长名称被截断或没有排版提醒。");
        Click("Name","");
        Click("Validate");
        Check(Has("Name")&&Read("StudioMessage").Contains("名称"),"名称错误未定位到属性。");
        Click("Name","微光");
        Click("CustomCopy");
        Check(Read("Description").Contains("6"),"首次切换需要保留蓝图生成的正文。");
        Click("Description","打出 6 点伤害。");
        Click("AutoCopy");
        Check(Face().Contains("6")&&!Face().Contains("打出"),"自动模式错误使用手写缓冲。");
        Click("WorkUndo");
        Check(Read("Description")=="打出 6 点伤害。","撤销自动切换后丢失手稿。");
        Click("WorkRedo");
        Click("CustomCopy");
        Check(Face()=="打出 6 点伤害。","重新切换未恢复手稿。");
        Click("Graph");
        Click("B/Number/a","11");
        Click("Card");
        Check(Has("ReviewWarning")&&Read("AutomaticVersion").Contains("11")&&Read("ManualVersion")==Face()&&Face().Contains("6"),
            "效果改变后应保留牌面和手稿，同时展示新的自动说明。");
        Click("Craft");
        Check(Has("KeepCopy")&&deposited()==0,"未经复核的手写说明直接触发制作。");
        Click("Save");
        Click("More");
        Check(!Has("Craft"),"作品管理页不应允许制作当前编辑中的卡牌。");
        Click("Publish");
        Check(Has("KeepCopy")&&Has("ReviewWarning")&&Read("StudioMessage").Contains("保存"),
            "已保存的过期说明没有在发布前返回说明核对。");
        Click("KeepCopy");
        Click("More");
        Check(!current().Components["Publish"].Enabled,"手稿核对结果未保存就允许发布。");
        Click("Close");
        Click("CompareCopy");
        Click("UseGenerated");
        Check(current().Components["AutoCopy"].Selected&&Face().Contains("11")&&!Has("ReviewWarning"),
            "使用自动说明没有切回自动模式。");
        Click("WorkUndo");
        Check(Face().Contains("6"),"替换说明未按单次操作撤销。");
        Click("WorkRedo");
        Click("Graph");
        Click("B/Number/a","12");
        Click("Card");
        Check(current().Components["AutoCopy"].Selected&&Face().Contains("12"),"切换自动说明后没有跟随蓝图变化。");
        Click("CustomCopy");
        Check(Read("ManualVersion")=="打出 6 点伤害。"&&Read("AutomaticVersion").Contains("12")&&Has("ReviewWarning"),
            "使用自动说明覆盖了原手稿或其核对版本。");
        Click("UseGenerated");
        Click("CopyGenerated");
        Check(current().Components["CustomCopy"].Selected&&Read("Description").Contains("12"),
            "复制为自定义没有写入新的手稿。");
        Click("AutoCopy");
        Click("NoAim");
        Check(Has("LocateIssue")&&!current().Components["Craft"].Enabled,"无需目标的冲突稿还能制作。");
        Click("Enlarge");
        Check(!current().Components["Craft"].Enabled,"冲突稿的成品预览重新启用了制作。");
        Click("ReturnEditor");
        Click("Art");
        Check(!current().Components["Craft"].Enabled,"冲突稿的卡面编辑页重新启用了制作。");
        Click("Card");
        Click("LocateIssue");
        Check(Has("Diagram")&&Has("B/Number/a")&&!current().Components["Craft"].Enabled,
            "冲突未定位到对应的伤害节点或蓝图重新启用了制作。");
        Click("Card");
        Click("RestoreTarget");
        Click("Graph");
        Click("B/Number/a","6");
        Click("Card");
        Click("WorkBurnout");
        Click("WorkRetain");
        Click("Library");
        Check(!Has("Craft"),"作品库误提供了制作编辑稿的入口。");
        Click("Releases");
        Check(!Has("Craft"),"我的发布误提供了制作编辑稿的入口。");
        Click("ReturnLibrary");
        Click("Close");
        Click("Craft");
        Click("Close");
        Check(Has("Name")&&deposited()==0,"从卡牌属性取消制作跳转了页面。");
        Click("Art");
        Click("Craft");
        Click("Close");
        Check(Has("Paint")&&deposited()==0,"从卡面取消制作跳转了页面。");
        Click("Graph");
        Click("Craft");
        Click("Close");
        Check(Has("Diagram")&&deposited()==0,"从效果蓝图取消制作跳转了页面。");
        Click("Card");
        Click("Enlarge");
        var shown=Read("EffectBody");
        Check(Has("Keyword/Burnout")&&Has("Keyword/Retain")&&Read("FlavorText").Contains("星火")&&shown.Contains("6")&&
            !Has("ConfirmCraft")&&deposited()==0,"成品预览缺少完整内容或发生提前发牌。");
        Click("Craft");
        Check(Read("EffectBody")==shown&&Has("ReturnToCanvas")&&Has("ConfirmCraft")&&deposited()==0,
            "透明牌面确认应保留预览内容，允许选择继续或返回。");
        Click("Close");
        Check(Has("EffectBody")&&!Has("ConfirmCraft")&&deposited()==0,"返回成品预览时误制作或跳层。");
        Click("ReturnEditor");
        Click("WorkBurnout");
        Click("WorkRetain");
    }
}
