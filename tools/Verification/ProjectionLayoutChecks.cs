using System;
using Aura.Core.Companions;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

// Minimal reproduction of the three native layout nodes. Run in a clean Unity
// editor project with SeatBuffLayout.cs and com.unity.ugui installed.
public static class ProjectionLayoutChecks
{
    private static RectTransform Node(string name, Transform parent)
    {
        var node=new GameObject(name,typeof(RectTransform)).GetComponent<RectTransform>();
        node.SetParent(parent,false);
        node.sizeDelta=new Vector2(192,0);
        return node;
    }

    private static bool Run(bool bind)
    {
        var root=Node("StatusBarUI",null);
        try
        {
            root.gameObject.AddComponent<ContentSizeFitter>().verticalFit=ContentSizeFitter.FitMode.PreferredSize;
            var group=root.gameObject.AddComponent<VerticalLayoutGroup>();
            group.childControlWidth=group.childControlHeight=false;
            var bar=Node("BuffBarUI",root);
            bar.gameObject.AddComponent<ContentSizeFitter>().verticalFit=ContentSizeFitter.FitMode.PreferredSize;
            var content=Node("Content",bar);
            var grid=content.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize=new Vector2(32,32);
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit=ContentSizeFitter.FitMode.PreferredSize;
            if(bind&&(!SeatBuffLayout.Bind(bar,content)||!SeatBuffLayout.Bind(bar,content)||
                bar.GetComponents<LayoutElement>().Length!=1))throw new Exception("Seat layout binding is not idempotent");
            for(int i=0;i<11;i++)Node("BuffItem",content);
            LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            Object.DestroyImmediate(content.GetChild(6).gameObject);
            Object.DestroyImmediate(content.GetChild(5).gameObject);
            if(bind)SeatBuffLayout.Refresh(content);
            try {LayoutRebuilder.ForceRebuildLayoutImmediate(root);}
            catch(Exception e) when(!bind&&(e is MissingReferenceException||e is NullReferenceException)&&
                e.StackTrace.Contains("SetCellsAlongAxis")) {return true;}
            if(!bind)return false;
            if(content.childCount!=9||!Mathf.Approximately(content.rect.height,64))throw new Exception("Bad restored grid size");
            for(int n=0;n<24;n++)
            {
                Node("BuffItem",content);
                LayoutRebuilder.ForceRebuildLayoutImmediate(root);
                Object.DestroyImmediate(content.GetChild(0).gameObject);
                LayoutRebuilder.ForceRebuildLayoutImmediate(root);
                if(!Mathf.Approximately(((RectTransform)content.GetChild(0)).anchoredPosition.x,16))
                    throw new Exception("First slot was not reflowed");
            }
            return true;
        }
        finally {Object.DestroyImmediate(root.gameObject);}
    }

    public static void Verify()
    {
        bool reproduced=Run(false);
        if(!Run(true))throw new Exception("Layout repair failed");
        Debug.Log("[ProjectionLayout] PASS priorException="+reproduced+" restored=11 removed=2 cycles=24");
    }
}
