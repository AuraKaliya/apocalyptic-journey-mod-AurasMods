using System;
using System.Collections.Generic;
using UnityEngine;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Records;

// Native LineUI is a quadratic arc. Only its endpoints and the hovered target belong in the recording.
internal sealed class AimPoint
{
    public string Card="",Target="";
    public long Time,Sequence;
    public bool Visible;
    public float StartX,StartY,EndX,EndY;
    public int Samples;
}

internal sealed partial class AdventureRecordService
{
    internal void Aim(AttackCardItem card)=>ObserveMotion(s=>s.BeginAim(card));
    internal void EndAim(AttackCardItem card)=>ObserveMotion(s=>s.CloseAim(card));
    private sealed partial class PresentationSession
    {
        private AttackCardItem? aiming;
        private LineUI? line;
        private AimPoint? lastAim;
        private readonly List<AimPoint> points=new();
        internal void BeginAim(AttackCardItem card)
        {
            if(card==null||card.GetComponentInParent<FightUI>()!=Page)return;
            if(aiming!=null)CloseAim(aiming);
            aiming=card;line=UIManager.Instance?.GetUI<LineUI>("LineUI");
            owner.Decision("aim",card.dataConfig?.InstanceID??"");
            AimSample();
        }
        internal void CloseAim(AttackCardItem? card)
        {
            if(!ReferenceEquals(card,aiming))return;
            if(lastAim!=null)
            {
                points.Add(new AimPoint{Time=owner.PresentationTime,Sequence=Book.Head,Card=lastAim.Card});
                Commit(new SceneCommit());
            }
            aiming=null;lastAim=null;line=null;
        }
        private void AimSample()
        {
            if(ReferenceEquals(aiming,null))return;
            if(aiming==null||!aiming.isLine){CloseAim(aiming);return;}
            if(line==null)line=UIManager.Instance?.GetUI<LineUI>("LineUI");
            if(line==null||!line.isActiveAndEnabled||line.transform.childCount<2||line.transform.root is not RectTransform canvas)return;
            var size=canvas.rect.size;
            if(size.x<=0||size.y<=0)return;
            var start=line.transform.GetChild(0).localPosition;
            var end=line.transform.GetChild(line.transform.childCount-1).localPosition;
            var target=aiming.dataConfig?.scriptExecutor?.Target?.InstanceId??"";
            float x=end.x/size.x,y=end.y/size.y;
            if(lastAim!=null&&lastAim.Target==target&&Math.Abs(lastAim.EndX-x)<.0005f&&Math.Abs(lastAim.EndY-y)<.0005f)return;
            lastAim=new AimPoint{Time=owner.PresentationTime,Sequence=Book.Head,Visible=true,Card=aiming.dataConfig?.InstanceID??"",
                Target=target,StartX=start.x/size.x,StartY=start.y/size.y,EndX=x,EndY=y,Samples=line.arcLengthSamples};
            points.Add(lastAim);
            if(points.Count>=12)Commit(new SceneCommit());
        }
    }
}
