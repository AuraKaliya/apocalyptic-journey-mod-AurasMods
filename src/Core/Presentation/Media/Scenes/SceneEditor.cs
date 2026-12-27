using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Hosting.Modules;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelSurface;

namespace Aura.Core.Presentation.Media;

internal sealed partial class MediaService
{
    // The real native scene is the preview canvas. Never instantiate a second store or invoke a native action.
    private sealed class SceneEditor:IDisposable
    {
        private sealed class Part
        {
            internal readonly RectTransform Rect;
            private Vector2 original,applied;
            private Vector3 scale,lastScale;
            internal Part(RectTransform rect)
            {
                Rect=rect;original=applied=rect.anchoredPosition;scale=lastScale=rect.localScale;
            }
            internal void Apply(SceneComponent c)
            {
                if(Rect==null)return;
                if(Rect.anchoredPosition!=applied)original=Rect.anchoredPosition;
                if(Rect.localScale!=lastScale)scale=Rect.localScale;
                applied=original+new Vector2(c.X,c.Y);
                lastScale=scale*(c.Scale/100f);lastScale.z=scale.z;
                if(Rect.anchoredPosition!=applied)Rect.anchoredPosition=applied;
                if(Rect.localScale!=lastScale)Rect.localScale=lastScale;
            }
            internal void Restore()
            {
                if(Rect==null)return;
                if(Rect.anchoredPosition==applied)Rect.anchoredPosition=original;
                if(Rect.localScale==lastScale)Rect.localScale=scale;
            }
        }
        private readonly RectTransform root,launch,stage;
        private readonly SceneTools tools;
        private readonly SceneTemplate template;
        private readonly TMP_FontAsset? font;
        private readonly string player;
        private readonly List<Part[]> groups=new();
        private readonly List<Button> tabs=new();
        private SceneComponent[] saved,draft;
        private RectTransform? canvas,bar,handle;
        private TMP_Text? status;
        private SettingSnapshot? snapshot;
        private int index;
        private bool dirty=true;
        internal bool Editing=>canvas!=null;
        internal void Invalidate()=>dirty=true;
        private bool disposed;
        private GameObject? previous;
        internal SceneEditor(RectTransform page,SceneTools rules,SceneTemplate design,string id)
        {
            root=page;tools=rules;template=design;player=id;
            stage=design.Scene==NativeScene.Rest?(RectTransform)page.Find("Content"):page;
            font=page.GetComponentInChildren<TMP_Text>(true)?.font;
            foreach(var c in design.Components)
                groups.Add(SceneLayout.Paths(template.Scene,c.Key).Select(p=>root.Find(p)).OfType<RectTransform>().Select(r=>new Part(r)).ToArray());
            saved=draft=SceneLayout.Original(template);
            launch=(RectTransform)ActionButton(stage,font,"Aura.SceneWorkshop","场景工坊",0,-42,142,45,Open,21).transform;
            launch.anchorMin=launch.anchorMax=new Vector2(.5f,1);
        }
        internal bool Matches(Transform page,string id)=>!disposed&&launch!=null&&root==page&&player==id;
        private bool Active=>!disposed&&tools.Owner.IsActive&&tools.Owner.HasLocalPlayer&&tools.Owner.LocalPlayer.Id==player&&
            root!=null&&root.gameObject.activeInHierarchy;
        internal void Tick(bool busy)
        {
            bool covered=busy||!Active||template.Scene==NativeScene.Preparation&&
                (root.Find("ForeBack/Button")?.gameObject.activeInHierarchy!=true||root.Find("ExitGame")?.gameObject.activeInHierarchy!=true);
            if(canvas!=null)
            {
                if(covered||!Application.isFocused||Keyboard.current?.escapeKey.wasPressedThisFrame==true||
                    Mouse.current?.rightButton.wasPressedThisFrame==true)Cancel();
                return;
            }
            if(dirty){dirty=false;Refresh();}
            bool show=!covered&&snapshot!=null;
            if(launch.gameObject.activeSelf!=show)launch.gameObject.SetActive(show);
        }
        private void Refresh()
        {
            using var guard=ExecutionGuard.Restrict(tools.Owner);
            var latest=tools.Read(tools.Owner.Runtime,template.Scene);
            if(!latest.IsSuccess){snapshot=null;saved=SceneLayout.Original(template);Restore();return;}
            if(snapshot!=null&&snapshot.TargetId==latest.Value.TargetId&&snapshot.Revision.Equals(latest.Value.Revision)&&
                snapshot.DeclarationRevision.Equals(latest.Value.DeclarationRevision))return;
            snapshot=latest.Value;
            SceneLayout.Read(template,snapshot.EffectiveJson,out saved);
            Apply(saved);
        }
        private void Restore(){foreach(var group in groups)foreach(var part in group)part.Restore();}
        private void Apply(SceneComponent[] values)
        {
            for(int i=0;i<groups.Count;i++)foreach(var part in groups[i])part.Apply(values[i]);
        }
        private void Pick(Vector2 point)
        {
            // Full-bleed paintings deliberately keep their transparent margins.
            // Use the tab for those layers, and a direct hit for smaller native controls.
            int hit=-1;
            float smallest=float.MaxValue;
            for(int i=0;i<groups.Count;i++)foreach(var part in groups[i])
            {
                var rect=part.Rect;
                if(rect==null||!rect.gameObject.activeInHierarchy)continue;
                var area=rect.rect;
                if(area.width>=1700||area.height<=2||area.width<=2||area.width*area.height>=smallest)continue;
                if(!area.Contains(UnitScreen.Local(rect,point)))continue;
                smallest=area.width*area.height;hit=i;
            }
            if(hit>=0)Select(hit);
        }
        private void Open()
        {
            if(!Active||canvas!=null)return;
            Refresh();if(snapshot==null)return;
            previous=SceneSurface.SelectedObject;
            launch.gameObject.SetActive(false);
            draft=(SceneComponent[])saved.Clone();
            canvas=Cover(stage,"Aura.SceneCanvas",true);
            var drag=canvas.gameObject.AddComponent<TravelPointer>();
            Vector2 start=default;SceneComponent? basis=null;
            drag.Begin=p=>{Pick(p);start=UnitScreen.Local(stage,p);basis=draft[index];};
            drag.Move=p=>{
                if(basis==null||canvas==null||basis.Key!=draft[index].Key)return;
                var delta=UnitScreen.Local(stage,p)-start;
                Change(basis.X+Mathf.RoundToInt(delta.x),basis.Y+Mathf.RoundToInt(delta.y),basis.Scale);
            };
            handle=Box(canvas,"Pivot",0,0,50,50);
            Mark(handle,"Focus",0xffda87,46);
            bar=LayoutBar(canvas,font,template.Title,key=>{
                switch(key)
                {
                    case "Native":Preview(SceneLayout.Original(template));break;
                    case "Template":Preview(template.Components.ToArray());break;
                    case "Smaller":Zoom(-5);break;
                    case "Larger":Zoom(5);break;
                    case "Reset":Change(0,0,100);break;
                    case "Undo":Preview((SceneComponent[])saved.Clone());break;
                    case "Cancel":Cancel();break;
                    case "Save":Save();break;
                }
            });
            for(int i=0;i<draft.Length;i++)
            {
                int n=i;var part=draft[i];
                var tab=LayerTab(bar,font,i,part.Key,part.Title,()=>Select(n));
                tab.interactable=groups[n].Length!=0;tabs.Add(tab);
            }
            status=bar.Find("Status/Caption").GetComponent<TMP_Text>();
            Select(Math.Max(0,tabs.FindIndex(b=>b.interactable)));
        }
        private void Select(int n)
        {
            index=n;
            for(int k=0;k<tabs.Count;k++)
            {
                tabs[k].GetComponent<SceneFrame>().Bind(SceneFrame.Kind.Button,k==index);
                tabs[k].GetComponentInChildren<TMP_Text>().color=SceneFrame.Tint(k==index?0xffffff:0xffe6ac);
            }
            UpdateStatus();
        }
        private void Preview(SceneComponent[] values){draft=values;Apply(values);UpdateStatus();}
        private void Zoom(int delta){var c=draft[index];Change(c.X,c.Y,c.Scale+delta);}
        private void Change(int x,int y,int scale)
        {
            var c=draft[index];
            var b=SceneLayout.Limits(c.Key);
            draft[index]=new SceneComponent(c.Key,c.Title,Mathf.Clamp(x,-b.X,b.X),Mathf.Clamp(y,-b.Y,b.Y),Mathf.Clamp(scale,b.Low,b.High));
            foreach(var part in groups[index])part.Apply(draft[index]);
            UpdateStatus();
        }
        private void UpdateStatus()
        {
            var c=draft[index];
            bar!.Find("Scale/Caption").GetComponent<TMP_Text>().text=c.Scale+"%";
            var part=groups[index].FirstOrDefault(p=>p.Rect!=null&&p.Rect.gameObject.activeInHierarchy);
            handle!.gameObject.SetActive(part!=null);
            if(part!=null)handle.position=part.Rect.TransformPoint(part.Rect.rect.center);
            status!.text=part==null?"当前场景未显示该组件":$"拖动画布移动「{c.Title}」    横向 {c.X}    纵向 {c.Y}     ·     右键取消";
        }
        private void Cancel(){Apply(saved);Close();}
        private void Save()
        {
            if(!Active||snapshot==null){Cancel();return;}
            var result=tools.Save(tools.Owner.Runtime,snapshot,SceneLayout.Encode(template,draft));
            if(!result.IsSuccess){status!.text=result.Error.Message;return;}
            snapshot=null;Refresh();Close();
        }
        private void Close()
        {
            Retire(canvas);canvas=bar=handle=null;status=null;tabs.Clear();
            if(launch!=null&&Active)launch.gameObject.SetActive(true);
            if(previous!=null&&previous.activeInHierarchy&&EventSystem.current!=null)EventSystem.current.SetSelectedGameObject(previous);
            previous=null;
        }
        public void Dispose()
        {
            if(disposed)return;disposed=true;
            Restore();Close();Retire(launch);
        }
    }
}
