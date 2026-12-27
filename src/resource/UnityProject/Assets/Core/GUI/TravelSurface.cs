#nullable enable
using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static Aura.Core.Presentation.SceneSurface;

namespace Aura.Core.Presentation
{
    public static partial class TravelSurface
    {
        public static RectTransform Box(Transform parent,string name,float x,float y,float w,float h)
        {
            var rect=Child(parent,name);
            rect.anchorMax=rect.anchorMin=rect.pivot=Vector2.one*.5f;
            rect.anchoredPosition=new Vector2(x,y);rect.sizeDelta=new Vector2(w,h);
            return rect;
        }
        public static RectTransform Cover(Transform parent,string name,bool block)
        {
            var rect=Child(parent,name);
            rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.offsetMin=rect.offsetMax=Vector2.zero;
            if(block)
            {
                var face=rect.gameObject.AddComponent<Image>();
                face.color=Color.clear;face.raycastTarget=true;
            }
            return rect;
        }
        public static TMP_Text Label(Transform parent,TMP_FontAsset? font,string label,float size,int tone=0xffe6ac)
        {
            var rect=Cover(parent,"Caption",false);
            var text=rect.gameObject.AddComponent<TextMeshProUGUI>();
            if(font!=null)text.font=font;
            text.raycastTarget=false;text.richText=false;text.fontSize=size;text.enableAutoSizing=true;
            text.fontSizeMax=size;text.fontSizeMin=size*.72f;text.margin=new Vector4(5,1,5,1);
            text.alignment=TextAlignmentOptions.Center;text.color=SceneFrame.Tint(tone);
            text.text=label;
            return text;
        }
        public static Button ActionButton(Transform parent,TMP_FontAsset? font,string key,string label,float x,float y,
            float width,float height,Action? action,float size=20)
        {
            var rect=Box(parent,key,x,y,width,height);
            var face=Frame(rect,SceneFrame.Kind.Button,true);
            var hit=rect.gameObject.AddComponent<Button>();hit.targetGraphic=face;face.Track(hit);
            hit.navigation=new Navigation{mode=Navigation.Mode.None};
            if(!string.IsNullOrEmpty(label))Label(rect,font,label,size);
            if(action!=null)hit.onClick.AddListener(()=>action());
            return hit;
        }
        public static TravelMark Mark(Transform parent,string kind,int tone,float side)
        {
            var rect=Box(parent,"Signal",0,0,side,side);
            var mark=rect.gameObject.AddComponent<TravelMark>();mark.raycastTarget=false;
            mark.Kind=kind;mark.color=SceneFrame.Tint(tone);return mark;
        }
        public static void Retire(UnityEngine.Component? node)
        {
            if(node==null)return;
            node.gameObject.SetActive(false);UnityEngine.Object.Destroy(node.gameObject);
        }
    }

    public sealed class TravelPointer:MonoBehaviour,IPointerDownHandler,IDragHandler,IPointerUpHandler
    {
        public Action<Vector2>? Begin,Move;
        public Action<Vector2,bool>? End;
        bool held,moved;
        public void OnPointerDown(PointerEventData e)
        {
            if(e.button!=PointerEventData.InputButton.Left)return;
            held=true;moved=false;Begin?.Invoke(e.position);
        }
        public void OnDrag(PointerEventData e)
        {
            if(!held||e.button!=PointerEventData.InputButton.Left)return;
            moved=true;Move?.Invoke(e.position);
        }
        public void OnPointerUp(PointerEventData e)
        {
            if(!held||e.button!=PointerEventData.InputButton.Left)return;
            held=false;End?.Invoke(e.position,moved);
        }
        void OnDisable(){held=false;}
    }

    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class TravelMark:MaskableGraphic
    {
        public string Kind="";
        public Vector2 Origin,End;
        public void Aim(Vector2 from,Vector2 to)
        {
            if(Origin==from&&End==to)return;
            Origin=from;End=to;SetVerticesDirty();
        }
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            float s=Kind=="Arrow"?1:Mathf.Min(rectTransform.rect.width,rectTransform.rect.height)/32;
            void Line(Vector2 a,Vector2 b,float w=2.4f)
            {
                var n=Vector2.Perpendicular((b-a).normalized)*(w*.5f);int i=mesh.currentVertCount;
                mesh.AddVert((a+n)*s,color,Vector2.zero);mesh.AddVert((b+n)*s,color,Vector2.zero);
                mesh.AddVert((b-n)*s,color,Vector2.zero);mesh.AddVert((a-n)*s,color,Vector2.zero);
                mesh.AddTriangle(i,i+1,i+2);mesh.AddTriangle(i+2,i+3,i);
            }
            void Stroke(params float[] p){for(int k=2;k<p.Length;k+=2)Line(new Vector2(p[k-2],p[k-1]),new Vector2(p[k],p[k+1]));}
            void Ring(float radius)
            {
                Vector2 At(int i)=>new Vector2(Mathf.Cos(Mathf.PI*i/12),Mathf.Sin(Mathf.PI*i/12))*radius;
                for(int i=0;i<24;i++)Line(At(i),At(i+1),2.1f);
            }
            switch(Kind)
            {
                case "Arrow":
                    var mid=(Origin+End)*.5f+Vector2.up*Mathf.Min(106,Vector2.Distance(Origin,End)*.22f);
                    var a=Origin;
                    for(int j=1;j<=28;j++)
                    {
                        float t=j/28f;
                        var b=Vector2.Lerp(Vector2.Lerp(Origin,mid,t),Vector2.Lerp(mid,End,t),t);
                        Line(a,b,2+2*t);a=b;
                    }
                    var u=(mid-End).normalized*18;var v=Vector2.Perpendicular(u)*.51f;
                    Line(End,End+u+v,4);Line(End,End+u-v,4);break;
                case "Focus":
                    Ring(10);Ring(2);
                    Stroke(0,15,0,6);Stroke(0,-15,0,-6);Stroke(15,0,6,0);Stroke(-15,0,-6,0);break;
                case "Break":case "Guard":
                    Stroke(0,13,-11,9,-10,-4,0,-13,10,-4,11,9,0,13);
                    if(Kind=="Break")Stroke(4,14,-3,2,3,2,-4,-12);else Stroke(0,8,0,-7);
                    break;
                case "Heal":Line(Vector2.left*12,Vector2.right*12,6);Line(Vector2.up*12,Vector2.down*12,6);break;
                case "Wait":Stroke(-9,11,9,11,-9,-11,9,-11,-9,11);break;
                case "Ready":Ring(13);Stroke(-8,0,-2,-6,8,6);break;
                case "End":Stroke(-9,-13,-9,11,0,11,4,8,12,8,12,-2,4,-2,0,1,-9,1);break;
                case "Spare":Ring(13);Stroke(-4,6,-4,-6);Stroke(4,6,4,-6);break;
                default:Stroke(-11,-12,0,13,11,-12,0,-6,-11,-12);break;
            }
        }
    }
}
