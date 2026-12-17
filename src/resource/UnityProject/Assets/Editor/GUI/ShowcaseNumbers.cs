using System;
using System.Collections.Generic;
using Aura.Core.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        sealed partial class Showcase
        {
            readonly Dictionary<string,int> counts=new();
            GameObject confirmation;
            Action cancelPending;
            Action<Action> ShowFormDialog(GameObject window,string name)
            {
                var shade=Box(content,name,0,0,1920,1080);
                confirmation=shade.gameObject;
                shade.gameObject.AddComponent<Image>().color=new Color(0,0,.04f,.68f);
                window.SetActive(true);
                Skin(window,shade);
                var host=nodes.TryGetValue("SettingsColumns",out var directory)?directory.gameObject:
                    nodes["PageTitle"].GetComponentInParent<DetailLayout>().gameObject;
                var group=host.AddComponent<CanvasGroup>();
                group.interactable=group.blocksRaycasts=false;
                return finish=>
                {
                    if(!shade||confirmation!=shade.gameObject)return;
                    cancelPending=null;
                    group.interactable=group.blocksRaycasts=true;
                    Object.DestroyImmediate(group);
                    Object.DestroyImmediate(confirmation);
                    confirmation=null;
                    finish();
                };
            }
            void ConfirmRetention(int value,Action accept,Action cancel,FormField log=null,bool reset=false)
            {
                if(confirmation)return;
                var window=Object.Instantiate(library.Prefab("ConfirmDialog"),staging,false);
                window.name="ConfirmDialog";
                void Write(string key,string text)=>window.transform.Find(key).GetComponent<TMP_Text>().text=text;
                Write("Title",log==null?"降低保留上限":"更改日志保留上限 · 模拟");
                Write("Message",log==null?"上限将改为 "+value+"，超出的旧记录可能被清理。\n本次模拟只修改示例数值。":
                    log.Title+" → "+(reset?"恢复默认":value.ToString())+"\n"+log.LogWarning);
                Write("Cancel/Label","取消");Write("Confirm/Label",reset?"确认恢复":"确认降低");
                var end=ShowFormDialog(window,"ConfirmChanges");
                cancelPending=()=>end(cancel);
                var back=Bind(window.transform.Find("Cancel"),cancelPending);
                Bind(window.transform.Find("Confirm"),()=>end(accept));
                if(Application.isPlaying)back.Select();
            }

            void WireValue(Transform row,int current,int minimum,int maximum,Transform limit,
                Action<int> changed=null,bool retention=false,FormField log=null)
            {
                var step=row.GetComponent<DetailStepper>();
                var field=(RectTransform)row.GetChild(1);
                var input=Input(field,current.ToString());
                input.contentType=InputField.ContentType.IntegerNumber;
                var viewport=(RectTransform)input.transform;
                GameObject Draft(bool accept)
                {
                    var item=Object.Instantiate(library.Prefab("TextButton"),staging,false);
                    item.name=accept?"ConfirmValue":"CancelValue";
                    Theme(library).Bind(item.GetComponent<Image>(),accept?ControlFace.AcceptEdit:ControlFace.CancelEdit);
                    RemoveHostText(item);
                    item.transform.SetParent(field,false);
                    DetailStepper.AnchorDraft((RectTransform)item.transform,accept);
                    return item;
                }
                var ok=Draft(true);var undo=Draft(false);
                void Edit(bool editing)
                {
                    ok.SetActive(editing);undo.SetActive(editing);
                    step.Edit(field,viewport,editing);
                    input.GetComponent<StepLimitDisplay>()?.Edit(editing);
                }
                Button minus=null,plus=null;
                GameObject reset=null;
                minus=Bind(row.GetChild(0),()=>Change(current-1));
                plus=Bind(row.GetChild(2),()=>Change(current+1));
                if(limit)Bind(limit,()=>Change(current==0?1:0));
                if(log!=null)
                {
                    string number="Stepper/"+log.Key;
                    int initial=int.Parse(sample[number].Children[1].Text);
                    reset=Object.Instantiate(library.Prefab("TextButton"),staging,false);
                    reset.name="RestoreLimit";
                    ToolCardSurface.Symbol(reset.GetComponent<Image>(),reset.transform.Find("Label").GetComponent<TMP_Text>(),
                        "tool.restore",false,Theme(library));
                    RemoveHostText(reset);
                    reset.transform.SetParent(row.parent,false);
                    reset.SetActive(counts.ContainsKey(number));
                    Bind(reset.transform,()=>ConfirmRetention(initial,()=>
                    {
                        counts.Remove(number);current=initial;reset.SetActive(false);Restore();
                    },Restore,log,true));
                }
                void Restore()
                {
                    input.SetTextWithoutNotify(current.ToString());
                    Edit(false);
                    Enable(minus,current>Mathf.Max(1,minimum));
                    Enable(plus,current<maximum);
                    if(limit)
                    {
                        limit.GetComponent<CommonSkin>().SetCheck(current==0);
                        StepLimitDisplay.Set(input,input.textComponent,current==0);
                    }
                }
                void Change(int n)
                {
                    if(n<minimum||n>maximum){Restore();return;}
                    void Commit(){current=n;Restore();changed?.Invoke(n);if(reset)reset.SetActive(true);}
                    if((retention||log!=null)&&n<current)ConfirmRetention(n,Commit,Restore,log);
                    else Commit();
                }
                void Apply(string text)
                {
                    if(!int.TryParse(text,out int n)||n<minimum||n>maximum)
                    {
                        Restore();
                        Caption("ReturnHint","请输入 "+minimum+" 至 "+maximum+" 之间的整数");
                        return;
                    }
                    Change(n);
                    if(sample!=null&&sample.TryGetValue("ReturnHint",out var hint))
                        Caption("ReturnHint",query.Length>0?"Esc  返回":hint.Text);
                }
                Bind(ok.transform,()=>Apply(input.text));
                Bind(undo.transform,Restore);
                input.onValueChanged.AddListener(text=>Edit(text!=current.ToString()));
                input.onSubmit.AddListener(Apply);
                input.onEndEdit.AddListener(_=>{if(input.wasCanceled)Restore();});
                Restore();
            }
        }
    }
}
