using System;
using HarmonyLib;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class NativeModes
{
    private sealed class OpeningPage
    {
        internal AdventureModeService.StorySession Story=null!;
        internal AdventureModeService.ModeLifetime Lifetime=null!;
        internal ScopeRef Scope;
        internal RoleTable Owner=null!;
        internal DialogueUI Window=null!;
        internal DataConfig Body=null!;
        internal string Challenge="";
        internal string[] Pages=Array.Empty<string>();
        internal int Position;
    }
    private static readonly System.Reflection.FieldInfo DisplayedDialogue=AccessTools.Field(typeof(DialogueUI),"dataConfig");
    private static readonly System.Reflection.FieldInfo CurrentDialogue=AccessTools.Field(typeof(DialogueManager),"nowDialogue");
    private static readonly System.Reflection.FieldInfo BoxHidden=AccessTools.Field(typeof(DialogueManager),"dialogueBoxHidden");
    private OpeningPage? openingStoryPage;

    private void AttachOpeningStoryPages()
    {
        patches.Patch(AccessTools.Method(typeof(DialogueManager),nameof(DialogueManager.NextDialogue)),
            prefix:new HarmonyMethod(typeof(NativeModes),nameof(BeforeNextStoryPage)),
            postfix:new HarmonyMethod(typeof(NativeModes),nameof(AfterNextStoryPage)));
    }
    private bool SameOpening(OpeningPage p) => World.Owns(p.Lifetime) && p.Scope.Equals(World.ActiveScope) &&
        p.Story.Save==World.CurrentSave && p.Story.Mode==installedPlan?.ModeId && ReferenceEquals(p.Owner,RoleTable.Instance) &&
        p.Owner.Id==World.LocalMember && !DialogueManager.IsPreviewMode &&
        ReferenceEquals(p.Window,UIManager.Instance?.GetUI<DialogueUI>("DialogueUI"));
    private static DataConfig? OnScreen(DialogueUI page)=>DisplayedDialogue.GetValue(page) as DataConfig;
    private static string IdOf(DataConfig? item)=>item?.data!=null && item.data.TryGetValue("Id",out var id)?id:"";
    internal void ShowOpeningStory(AdventureModeService.StorySession s,string challenge,RouteDialogue story)
    {
        if(lifetime==null || !World.Owns(lifetime) || s.Mode!=installedPlan?.ModeId || s.Save!=World.CurrentSave ||
           RoleTable.Instance?.Id!=s.Player || s.Player!=World.LocalMember || DialogueManager.IsPreviewMode)return;
        var manager=Singleton<DialogueManager>.Instance;var ui=UIManager.Instance;
        if(manager==null || ui==null)return;
        var prior=openingStoryPage;
        if(prior!=null)
        {
            if(prior.Challenge==challenge && SameOpening(prior) && ReferenceEquals(prior.Body,OnScreen(prior.Window)))return;
            ReleaseOpeningStoryPage();
        }
        if(ui.GetUI<DialogueUI>("DialogueUI")!=null)return;
        var pages=EndingDefinition.Pages(story);
        if(pages==null || pages[0]!=s.First || pages[pages.Length-1]!=s.Last)return;
        manager.ShowDialogue(s.First);
        var window=ui.GetUI<DialogueUI>("DialogueUI");
        var body=window==null?null:OnScreen(window);
        if(window==null || body==null || IdOf(body)!=s.First)return;
        openingStoryPage=new OpeningPage { Story=s, Scope=World.ActiveScope, Owner=RoleTable.Instance, Window=window,
            Body=body,Lifetime=lifetime,Challenge=challenge,Pages=pages };
        if(!AdventureModeService.MatchesOpeningBody(body,pages[0],pages.Length==1))AbandonOpeningBody(openingStoryPage);
    }
    private void AbandonOpeningBody(OpeningPage page)
    {
        ReleaseOpeningStoryPage();
        World.ReplyToOpeningStory(page.Story,page.Challenge,"Unavailable");
    }
    private static bool BeforeNextStoryPage(out OpeningPage? __state)
    {
        var h=current;var p=h?.openingStoryPage;
        __state=null;
        if(p==null || !h!.SameOpening(p) || !ReferenceEquals(OnScreen(p.Window),p.Body) || IdOf(p.Body)!=p.Pages[p.Position])return true;
        if(!h.World.OpeningStoryStillOriginal(p.Story,p.Challenge))
        { h.ReleaseOpeningStoryPage();return false; }
        if(!AdventureModeService.MatchesOpeningBody(p.Body,p.Pages[p.Position],p.Position==p.Pages.Length-1))
        {h.AbandonOpeningBody(p);return false;}
        __state=p;return true;
    }
    private static void AfterNextStoryPage(OpeningPage? __state)
    {
        var h=current;var p=__state;
        if(p==null || h==null || !ReferenceEquals(h.openingStoryPage,p) || !h.SameOpening(p) || p.Position+1>=p.Pages.Length)return;
        var next=OnScreen(p.Window);
        if(next!=null && !ReferenceEquals(next,p.Body) && IdOf(next)==p.Pages[p.Position+1])
        {
            p.Position++;p.Body=next;
            if(!h.World.OpeningStoryStillOriginal(p.Story,p.Challenge))h.ReleaseOpeningStoryPage();
            else if(!AdventureModeService.MatchesOpeningBody(next,p.Pages[p.Position],p.Position==p.Pages.Length-1))h.AbandonOpeningBody(p);
        }
    }
    internal static bool OwnsDialogue(IScriptExecutor? script,DataConfig? displayed,string expected)=>
        script!=null&&displayed!=null&&displayed.Type==DataType.Dialogue&&IdOf(displayed)==expected&&
        ReferenceEquals(displayed,script.dataConfig)&&ReferenceEquals(displayed.scriptExecutor,script);
    internal static void FinishOpeningStory(IScriptExecutor? script)
    {
        var h=current;var p=h?.openingStoryPage;
        if(h==null || p==null || !h.SameOpening(p) || p.Position!=p.Pages.Length-1 ||
           !ReferenceEquals(OnScreen(p.Window),p.Body) || !OwnsDialogue(script,p.Body,p.Story.Last))return;
        try
        {
            if(!h.World.OpeningStoryStillOriginal(p.Story,p.Challenge))
            {h.ReleaseOpeningStoryPage();return;}
            if(!AdventureModeService.MatchesOpeningBody(p.Body,p.Story.Last,true))
            {h.AbandonOpeningBody(p);return;}
            if(h.World.ReplyToOpeningStory(p.Story,p.Challenge,"Seen"))
            {h.openingStoryPage=null;Singleton<DialogueManager>.Instance.EndDialogue();}
        }
        catch(Exception error){Diag.For(h.World.Log, "mode.opening-dialogue-pending")?.Write(("reason", error.GetBaseException()));}
    }
    internal void ReleaseOpeningStoryPage()
    {
        var page=openingStoryPage;openingStoryPage=null;
        var ui=UIManager.Instance;
        var manager=Singleton<DialogueManager>.Instance;
        if(page==null || ui==null || manager==null || !ReferenceEquals(page.Window,ui.GetUI<DialogueUI>("DialogueUI")) ||
            !ReferenceEquals(OnScreen(page.Window),page.Body) || (string?)CurrentDialogue.GetValue(manager)!=IdOf(page.Body))return;
        CurrentDialogue.SetValue(manager,null);
        BoxHidden.SetValue(manager,false);
        ui.CloseUI("DialogueUI");
    }
}
