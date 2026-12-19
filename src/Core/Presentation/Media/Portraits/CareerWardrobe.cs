using System;
using Aura.Core.Api.GUI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation.Media;

/// <summary>Only this adapter needs to know the layout of the native role picker.</summary>
internal sealed class CareerWardrobe : MonoBehaviour,ICancelHandler
{
    private static CareerWardrobe? open;
    internal static bool IsOpen=>open!=null&&open.isActiveAndEnabled&&open.surface.gameObject.activeInHierarchy;
    internal static bool TryCancel(){if(!IsOpen)return false;open!.send("Cancel");return true;}
    private void OnDisable(){if(open==this)open=null;}
    private TMP_Text nameLabel=null!;
    private RectTransform area=null!,cape=null!,hint=null!;
    private RectTransform? skills,portraits;
    private SceneSurface surface=null!;
    private SceneFrame tile=null!;
    private Rect lastName,lastArea;
    private string? lastText;
    private bool worn;
    private Action<string> send=null!;
    private readonly Vector3[] corners=new Vector3[4];

    internal void Bind(TMP_Text name,bool selected,Action<string> act)
    {
        nameLabel=name;worn=selected;send=act;area=(RectTransform)transform;
        skills=area.parent.Find("Content/Top/SkillList") as RectTransform;
        portraits=area.parent.Find("Content/Middle") as RectTransform;
        cape=SceneSurface.Child(area,"Cape");
        var hit=cape.gameObject.AddComponent<Image>();hit.color=Color.clear;
        var button=cape.gameObject.AddComponent<Button>();
        var box=SceneSurface.Child(cape,"Cloak");SceneSurface.Place(box,3,3,54,54);
        tile=SceneSurface.Frame(box,SceneFrame.Kind.Tile);tile.Track(button);tile.Bind(SceneFrame.Kind.Tile,worn);
        button.targetGraphic=tile;
        var glyph=SceneSurface.Child(box,"Gold");SceneSurface.Place(glyph,5,5,44,44);
        SceneSurface.Frame(glyph,SceneFrame.Kind.Glyph,glyph:"Cape");
        hint=SceneSurface.Child(cape,"Hint");SceneSurface.Place(hint,-139,8,133,44);
        SceneSurface.Frame(hint,SceneFrame.Kind.Button);
        var tip=SceneSurface.Child(hint,"Title");SceneSurface.Place(tip,0,0,133,44);
        var label=tip.gameObject.AddComponent<TextMeshProUGUI>();
        label.font=name.font;label.fontSize=22;label.text="角色皮肤";label.alignment=TextAlignmentOptions.Center;label.raycastTarget=false;
        hint.gameObject.SetActive(false);
        var pointer=cape.gameObject.AddComponent<Aura.Core.GUI.FloatingHint>();
        pointer.Show=()=>hint.gameObject.SetActive(!surface.gameObject.activeSelf);
        pointer.Hide=()=>hint.gameObject.SetActive(false);
        surface=SceneSurface.Create(area,name.font,act);
        surface.gameObject.SetActive(false);
        button.onClick.AddListener(()=>act(surface.gameObject.activeSelf?"Cancel":"Open"));
        LateUpdate();
    }

    internal void Show(SceneSheet sheet)
    {
        bool wasOpen=surface.gameObject.activeSelf;open=this;
        hint.gameObject.SetActive(false);surface.gameObject.SetActive(true);
        tile.Bind(SceneFrame.Kind.Tile,true);
        surface.Bind(sheet);PositionWindow();
        if(!wasOpen)surface.transform.Find("Next")?.GetComponent<Button>()?.Select();
    }
    internal void Hide()
    {
        if(open==this)open=null;
        surface.gameObject.SetActive(false);tile.Bind(SceneFrame.Kind.Tile,worn);
        cape.GetComponent<Button>().Select();
    }
    public void OnCancel(BaseEventData e){if(surface.gameObject.activeSelf){send("Cancel");e.Use();}}
    private Vector2 Point(Vector3 world)
    {
        var pt=area.InverseTransformPoint(world);
        return new Vector2(pt.x-area.rect.xMin,area.rect.yMax-pt.y);
    }
    private Rect Bounds(RectTransform node)
    {
        node.GetWorldCorners(corners);
        var a=Point(corners[1]);var b=Point(corners[3]);
        return Rect.MinMaxRect(a.x,a.y,b.x,b.y);
    }
    private void PositionWindow()
    {
        float w=area.rect.width,h=area.rect.height,scale=Mathf.Clamp(Mathf.Min(w/1300,h/820),.5f,1);
        var node=(RectTransform)surface.transform;
        node.localScale=new Vector3(scale,scale,1);
        SceneSurface.Place(node,Mathf.Max(8,Mathf.Min(.116f*w,w-370*scale-8)),Mathf.Max(8,Mathf.Min(.213f*h,h-300*scale-8)),370,300);
    }
    private void LateUpdate()
    {
        if(nameLabel==null||area==null)return;
        if(!nameLabel.isActiveAndEnabled){cape.gameObject.SetActive(false);return;}
        Rect box=Bounds(nameLabel.rectTransform);
        if(cape.gameObject.activeSelf&&lastName==box&&lastArea==area.rect&&lastText==nameLabel.text&&!nameLabel.havePropertiesChanged)return;
        lastName=box;lastArea=area.rect;lastText=nameLabel.text;
        nameLabel.ForceMeshUpdate();
        var info=nameLabel.textInfo;float left=float.MaxValue,right=float.MinValue,lower=float.MinValue;
        for(int i=0;i<info.characterCount;i++)
        {
            var c=info.characterInfo[i];if(!c.isVisible)continue;
            var a=Point(nameLabel.transform.TransformPoint(c.bottomLeft));
            var b=Point(nameLabel.transform.TransformPoint(c.topRight));
            left=Math.Min(left,a.x);right=Math.Max(right,b.x);lower=Math.Max(lower,a.y);
        }
        if(left>right){cape.gameObject.SetActive(false);return;}
        float w=area.rect.width,h=area.rect.height;
        float x=(left+right)/2-30,y=lower+12;
        float end=h*.63f;
        if(portraits!=null&&portraits.gameObject.activeInHierarchy&&Bounds(portraits).yMin>h*.35f)
            end=Math.Min(end,Bounds(portraits).yMin-8);
        if(y+60>end){x=left-72;y=Math.Min(lower-60,end-60);}
        if(skills!=null&&skills.gameObject.activeInHierarchy&&Bounds(skills) is var r&&r.xMin>w*.45f&&r.Overlaps(new Rect(x,y,66,60)))
            x=r.xMin-72;
        SceneSurface.Place(cape,Mathf.Clamp(x,10,Mathf.Max(10,w-70)),Mathf.Max(8,y),60,60);
        cape.gameObject.SetActive(true);
        if(surface.gameObject.activeSelf)PositionWindow();
    }
}
