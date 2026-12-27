using Aura.Foundation.Storage;
using TMPro;
using UnityEngine;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    private static int lastTyping=-1;
    internal static bool ConversationFocus
    {
        get
        {
            if(current==null)return false;
            int frame=Time.frameCount;
            if(SelectedObject is {} selected&&selected.activeInHierarchy&&
                selected.GetComponentInParent<ConversationSurface>()!=null&&selected.GetComponentInParent<TMP_InputField>()!=null)
                lastTyping=frame;
            return lastTyping==frame;
        }
    }
    internal static bool BlockBattleShortcut=>current!=null&&(ConversationFocus||current.HasWindow||lastTyping==Time.frameCount);
    internal static bool AllowsGuidance(bool selecting=false)=>current!=null&&current.ConversationAllowed(selecting);
    internal static bool AllowsDeckSelection(Witch.UI.Window.DeckUI menu)=>current!=null&&menu!=null&&
        !ConversationFocus&&current.ConversationAllowed(false,menu);
    private bool ConversationAllowed(bool selecting=false,Witch.UI.Window.DeckUI? menu=null)
    {
        if(overlayOwnsInput||choices.Pending||modal!=null||Witch.UI.UIManager.Instance is not {} ui||BattleBlocked(ui,selecting,menu)||
            ui.GetUI<Witch.UI.Window.LineUI>("LineUI") is {isActiveAndEnabled:true})return false;
        foreach(var item in Witch.UI.Window.FightUI.cardItemList)
            if(item!=null&&(item.draging||item is AttackCardItem {isLine:true}))return false;
        return true;
    }
    private void SyncConversations()
    {
        foreach(var frame in mounted.Values)
        {
            if(frame.Conversation==null||frame.Root==null)continue;
            bool show=ConversationAllowed();
            if(frame.Root.activeSelf!=show)frame.Root.SetActive(show);
        }
    }
    private void MountConversation(Mounted frame)
    {
        var binding=frame.Instance;
        var font=frame.Container.GetComponentInParent<Canvas>()?.GetComponentInChildren<TMP_Text>(true)?.font;
        var key="Aura.Conversation."+AtomicFileStore.Key(binding.Owner.LocalPlayer.Id+"/"+binding.View.Id.Provider+"/"+binding.View.Id.LocalId);
        var layout=ConversationSurface.Default;
        for(int i=0;i<4;i++)
        {
            float saved=PlayerPrefs.GetFloat(key+i,layout[i]);
            if(!float.IsNaN(saved)&&!float.IsInfinity(saved))layout[i]=i<2?Mathf.Clamp01(saved):saved;
        }
        frame.Conversation=ConversationSurface.Create(frame.Root.transform,font,(action,value)=>
        {
            if(frame.Root!=null&&frame.Root.activeInHierarchy&&ConversationAllowed()&&views.IsCurrent(frame.Instance))
                Result(views.Input(frame.Instance,action,value));
        },layout,changed=>
        {
            if(!views.IsCurrent(frame.Instance)||!frame.Instance.Owner.HasLocalPlayer)return;
            for(int i=0;i<4;i++)PlayerPrefs.SetFloat(key+i,changed[i]);
        });
        if(frame.Conversation.GetComponentInChildren<TMP_InputField>(true) is {} composer)
        {
            composer.onSelect.AddListener(_=>lastTyping=Time.frameCount);
            composer.onDeselect.AddListener(_=>lastTyping=Time.frameCount);
            composer.onSubmit.AddListener(_=>lastTyping=Time.frameCount);
        }
        BindConversation(frame);
        frame.Root.SetActive(ConversationAllowed());
    }
    private static void BindConversation(Mounted frame)=>frame.Conversation!.Bind(frame.Instance.Root.Conversation!);
}
