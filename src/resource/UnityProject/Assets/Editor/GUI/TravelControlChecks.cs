using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Presentation;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        sealed partial class Showcase
        {
            // The camera must still target the rendered surface for an accurate screen-space hit.
            static void CheckTravelHits(string name,TravelWorldView view,Canvas canvas,Camera camera)
            {
                if(!new[]{"Company","CompanyTrial","Guest","Tome","Bag","Pages","Trial","Fold","Unavailable"}.Contains(name))return;
                var raycaster=canvas.GetComponent<GraphicRaycaster>();
                var pointer=new PointerEventData(canvas.transform.root.GetComponentInChildren<EventSystem>());
                var hits=new List<RaycastResult>();
                var sheet=view.Root.Find("Tome");
                foreach(var button in view.Buttons)
                {
                    if(!button.IsInteractable()||sheet!=null&&!button.transform.IsChildOf(sheet))
                        throw new InvalidDataException(name+" focus escaped the active page: "+button.name);
                    var rect=(RectTransform)button.transform;
                    void Check(Vector2 delta)
                    {
                        pointer.position=RectTransformUtility.WorldToScreenPoint(camera,rect.TransformPoint(delta));
                        hits.Clear();raycaster.Raycast(pointer,hits);
                        if(hits.Count==0||ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject)!=button.gameObject)
                            throw new InvalidDataException(name+" "+button.name+" blocked at "+delta+" by "+
                                (hits.Count==0?"none":hits[0].gameObject.name));
                    }
                    Check(Vector2.zero);
                    Check(new Vector2(-rect.rect.width*.39f,rect.rect.height*.31f));
                    Check(new Vector2(rect.rect.width*.39f,-rect.rect.height*.31f));
                    if(rect.Find("PictureHit")!=null)Check(new Vector2(-282,0));
                }
                if(name=="Company"||name=="Guest"||name=="CompanyTrial")
                {
                    bool Has(string role)=>view.Buttons.Any(b=>b.name=="WorldAction."+role);
                    if(Has("Invite")!=(name!="Guest")||Has("Withdraw")!=(name=="CompanyTrial")||!Has("Leave"))
                        throw new InvalidDataException(name+" has incorrect host/guest actions");
                    foreach(var b in view.Buttons.Where(x=>x.name.StartsWith("WorldAction.")))
                        if(view.RestoreFocus(b.name,out var lost)!=b||lost)
                            throw new InvalidDataException("Lost retained action "+b.name);
                }
                if(name=="Fold")
                {
                    var next=view.RestoreFocus("WorldAction.Release",out var replaced);
                    if(!replaced||next==null||next.name!="WorldAction.Book"||
                        view.Root.Find("Waiting").GetComponentInChildren<Button>()!=null)
                        throw new InvalidDataException("Lost release can trigger another command");
                }
                Debug.Log("[Terrius] "+name+" "+camera.pixelWidth+"px: "+view.Buttons.Count+" controls hit their own actions");
            }
            static void CheckTravelFeedback(string name,TravelWorldView view,Canvas canvas,Camera camera)
            {
                if(name=="EchoCluster"||name=="EchoEdge")
                {
                    var tags=view.Root.Find("Names").Cast<Transform>().Where(n=>n.name=="EchoTag").Cast<RectTransform>().ToArray();
                    if(tags.Length!=4||name=="EchoCluster"&&!(tags[2].position.x<tags[3].position.x&&tags[3].position.x<tags[1].position.x))
                        throw new InvalidDataException("Echo positions exchanged");
                    foreach(var a in tags)
                    {
                        Vector2 pt=view.Root.InverseTransformPoint(a.position);
                        if(Mathf.Abs(pt.x)>870||pt.y< -302)throw new InvalidDataException("Echo over edge or hint");
                        foreach(var b in tags)
                        {
                            var delta=a.anchoredPosition-b.anchoredPosition;
                            if(a!=b&&Mathf.Abs(delta.x)<172&&Mathf.Abs(delta.y)<48)
                                throw new InvalidDataException("Echo tag overlap");
                        }
                    }
                    Debug.Log("[Terrius] "+name+" ordered with four readable tags");
                }
                if(name!="Company"&&name!="Trial"&&name!="Unavailable")return;
                var blocked=name=="Unavailable";
                var button=blocked?view.Root.GetComponentsInChildren<TravelButton>().First(b=>b.name=="Cast"):
                    (TravelButton)view.Buttons.First(b=>b.name==(name=="Trial"?"Cast":"WorldAction.Invite"));
                var face=(RectTransform)button.transform.Find("Face");
                var focus=button.transform.Find("Focus");
                var e=new BaseEventData(EventSystem.current);
                var p=new PointerEventData(EventSystem.current){button=PointerEventData.InputButton.Left};
                int clicks=0;
                button.onClick.AddListener(()=>clicks++);
                button.OnPointerEnter(p);
                if(!blocked&&(focus.gameObject.activeSelf||face.anchoredPosition.y<=0))
                    throw new InvalidDataException("Hover and navigation must be distinct");
                button.OnPointerDown(p);
                if(!blocked&&face.localScale.x>=1)throw new InvalidDataException("No press feedback");
                button.OnPointerUp(p);button.OnPointerClick(p);button.OnPointerExit(p);
                if(clicks!=(blocked?0:1)||view.Buttons.Contains(button)==blocked)
                    throw new InvalidDataException("Disabled spell was actionable or press did not commit once");
                if(blocked)return;
                if(name=="Trial")
                {
                    var caps=view.Buttons.Where(b=>b.name=="Cast").Select(b=>b.GetComponentsInChildren<TMPro.TMP_Text>(true)
                        .Single(t=>int.TryParse(t.text,out _)).transform.parent.parent.gameObject).ToArray();
                    view.KeyboardShortcuts(false);
                    if(caps.Length!=3||caps.Any(cap=>cap.activeSelf))throw new InvalidDataException("Keyboard hints remain on controller");
                    view.KeyboardShortcuts(true);
                    if(caps.Any(cap=>!cap.activeSelf))throw new InvalidDataException("Lost keyboard hints");
                }
                button.OnSelect(e);
                if(!focus.gameObject.activeSelf)throw new InvalidDataException("No navigation focus");
                Render(camera,canvas,"Terrius-"+name+"Focus-Small",1280,720);
                button.OnDeselect(e);
                if(focus.gameObject.activeSelf||face.anchoredPosition!=Vector2.zero||face.localScale!=Vector3.one)
                    throw new InvalidDataException("Pressed face retained after exit");
                Debug.Log("[Terrius] "+name+" hover, press, single activation, navigation and reset passed");
            }
        }
    }
}
