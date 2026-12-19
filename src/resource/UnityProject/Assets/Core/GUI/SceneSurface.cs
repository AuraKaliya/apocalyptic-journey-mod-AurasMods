#nullable enable
using System;
using System.Collections.Generic;
using Aura.Core.Api.GUI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace Aura.Core.Presentation
{
    /// <summary>Retained small-window surface. A data-only refresh keeps its current focus and pressed target.</summary>
    public sealed class SceneSurface : MonoBehaviour
    {
        // The EventSystem may still hold a managed wrapper after the previous scene's
        // selection was destroyed. Normalize it before any component or transform lookup.
        internal static GameObject? SelectedObject
        {
            get
            {
                var events=EventSystem.current;
                var selected=events!=null?events.currentSelectedGameObject:null;
                return selected!=null?selected:null;
            }
        }

        readonly List<Cell> cells=new List<Cell>();
        Action<string>? dispatch;
        TMP_FontAsset? font;
        sealed class Cell
        {
            internal RectTransform Rect=null!;
            internal SceneSheet.Part Part=null!;
            internal TMP_Text? Title;
            internal SceneFrame? Face;
            internal Button? Hit;
        }
        public static RectTransform Child(Transform parent,string name)
        {
            var node=new GameObject(name,typeof(RectTransform));
            node.layer=parent.gameObject.layer;node.transform.SetParent(parent,false);
            return (RectTransform)node.transform;
        }
        public static void Place(RectTransform rect,float x,float y,float w,float h)
        {
            rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(0,1);
            rect.anchoredPosition=new Vector2(x,-y);rect.sizeDelta=new Vector2(w,h);
        }
        public static SceneFrame Frame(RectTransform rect,SceneFrame.Kind type,bool hit=false,string glyph="")
        {
            var face=rect.gameObject.AddComponent<SceneFrame>();
            face.raycastTarget=hit;face.Bind(type,motif:glyph);
            return face;
        }
        public static SceneSurface Create(Transform parent,TMP_FontAsset? font,Action<string> onClick)
        {
            var root=Child(parent,"Scene");
            Frame(root,SceneFrame.Kind.Panel,true);
            var content=root.gameObject.AddComponent<SceneSurface>();
            content.font=font;content.dispatch=onClick;
            return content;
        }
        public void Bind(SceneSheet sheet)
        {
            sheet.Seal();
            var parent=(RectTransform)transform;
            if(parent.sizeDelta.x!=sheet.Width||parent.sizeDelta.y!=sheet.Height)Place(parent,0,0,sheet.Width,sheet.Height);
            int i=0;
            foreach(var p in sheet.Parts)
            {
                Cell? c=i<cells.Count?cells[i]:null;
                if(c!=null)
                {
                    var a=c.Part;
                    if(a.Key!=p.Key||a.Style!=p.Style||a.X!=p.X||a.Y!=p.Y||a.W!=p.W||a.H!=p.H||
                        a.Size!=p.Size||a.Align!=p.Align||a.Icon!=p.Icon)
                    {
                        Retire(c);c=null;
                    }
                }
                if(c==null)
                {
                    c=Build(p);
                    if(i==cells.Count)cells.Add(c);else cells[i]=c;
                    c.Rect.SetSiblingIndex(i);
                }
                c.Part=p;
                if(c.Title!=null)
                {
                    if(c.Title.text!=p.Text)c.Title.text=p.Text;
                    c.Title.color=SceneFrame.Tint(SceneFrame.Tone(p.Enabled?p.Ink:SceneInk.Soft));
                }
                if(c.Hit!=null)c.Hit.interactable=p.Enabled;
                if(p.Style==SceneStyle.Bar)c.Face!.Bind(SceneFrame.Kind.Bar,fraction:p.Value,tone:p.Ink);
                i++;
            }
            while(cells.Count>i){Retire(cells[i]);cells.RemoveAt(i);}
        }
        static void Retire(Cell cell){cell.Rect.gameObject.SetActive(false);Destroy(cell.Rect.gameObject);}
        Cell Build(SceneSheet.Part p)
        {
            var rect=Child(transform,p.Key.Length>0?p.Key:p.Style.ToString());
            Place(rect,p.X,p.Y,p.W,p.H);
            var cell=new Cell{Rect=rect,Part=p};
            if(p.Style!=SceneStyle.Text)
            {
                var kind=p.Style switch
                {
                    SceneStyle.Selected or SceneStyle.Row=>SceneFrame.Kind.Row, SceneStyle.Icon=>SceneFrame.Kind.Glyph,
                    SceneStyle.Rule=>SceneFrame.Kind.Rule,SceneStyle.Bar=>SceneFrame.Kind.Bar,SceneStyle.Close=>SceneFrame.Kind.Clear,
                    _=>SceneFrame.Kind.Button
                };
                var face=cell.Face=Frame(rect,kind,p.Key.Length>0);
                face.Bind(kind,p.Style==SceneStyle.Primary||p.Style==SceneStyle.Selected,p.Icon);
                if(p.Key.Length!=0)
                {
                    var hit=cell.Hit=rect.gameObject.AddComponent<Button>();hit.targetGraphic=face;face.Track(hit);
                    var colors=hit.colors;colors.selectedColor=new Color(1.4f,1.4f,1.9f);colors.disabledColor=new Color(.55f,.55f,.6f);hit.colors=colors;
                    hit.onClick.AddListener(()=>{if(this!=null&&rect!=null&&rect.gameObject.activeInHierarchy&&cell.Part.Enabled)dispatch?.Invoke(cell.Part.Key);});
                }
            }
            if(p.Size>0)
            {
                int pad=p.Key.Length==0?0:5;
                var node=Child(rect,"Title");Place(node,pad,0,p.W-2*pad,p.H);
                var t=cell.Title=node.gameObject.AddComponent<TextMeshProUGUI>();
                if(font!=null)t.font=font;
                t.richText=false;t.raycastTarget=false;t.fontSize=p.Size;
                t.enableAutoSizing=true;t.fontSizeMin=Math.Min(15,p.Size);t.fontSizeMax=p.Size;
                t.overflowMode=TextOverflowModes.Ellipsis;
                t.alignment=p.Align==0?TextAlignmentOptions.Center:p.Align<0?TextAlignmentOptions.MidlineLeft:TextAlignmentOptions.MidlineRight;
                if(p.Size>=26)t.fontStyle=FontStyles.Bold;
            }
            return cell;
        }
    }
}
