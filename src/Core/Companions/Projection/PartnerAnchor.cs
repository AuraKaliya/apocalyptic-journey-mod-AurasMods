using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Companions
{
    // Use the game's transparent-edge-corrected hit box. The native body, target
    // collider and all attack anchors move together, including during a camera pan.
    internal static class PartnerAnchor
    {
        internal static bool Place(Camera camera,Bounds owner,BoxCollider body,Vector3 basis,float pulse,Vector2 travel,
            out Rect screen,out Vector3 center)
        {
            screen=default;
            center=default;
            if(camera==null||body==null||owner.size.y<=0||body.size.y<=0||camera.pixelHeight<=0)return false;
            var edge=camera.WorldToScreenPoint(new Vector3(owner.max.x,owner.max.y,owner.center.z));
            if(edge.z<=0)return false;
            float ratio=camera.pixelHeight/1080f;
            float h=120*ratio*pulse;
            float w=h*body.size.x/body.size.y*Mathf.Abs(basis.x/basis.y);
            float x=edge.x-w/3+travel.x*ratio,y=edge.y+h*.5f+travel.y*ratio;
            var at=new Vector3(x,y,edge.z);
            center=camera.ScreenToWorldPoint(at);
            float scale=Vector3.Distance(center,camera.ScreenToWorldPoint(at+Vector3.up*h))/body.size.y;
            if(!(scale>.001f&&scale<100f)||float.IsNaN(center.x)||float.IsNaN(center.y))return false;
            var root=body.transform;
            Vector3 next=basis*(scale/Mathf.Abs(basis.y));
            next.z=basis.z;
            if(root.localScale!=next)root.localScale=next;
            var position=center-root.TransformVector(body.center);
            if(root.position!=position)root.position=position;
            screen=new Rect(x-w*.5f,y-h*.5f,w,h);
            return true;
        }

        internal static Vector2 Focus(string kind,Vector2 direction,float elapsed,out float scale)
        {
            float t=Mathf.Clamp01(Mathf.Min(elapsed/.12f,(.4f-elapsed)/.18f));
            bool attack=kind=="Attack",interference=kind=="Interference";
            scale=1+t*(attack?.12f:interference?.07f:.08f);
            if(!attack&&!interference)return Vector2.up*(12*t);
            return (direction.sqrMagnitude>.01f?direction.normalized:Vector2.right)*((attack?70:45)*t);
        }

        internal static RectTransform HealthBar(Transform parent,out RectTransform fill)
        {
            RectTransform Part(Transform owner,string name,Color color)
            {
                var node=new GameObject(name,typeof(RectTransform),typeof(Image)){layer=owner.gameObject.layer};
                var rect=(RectTransform)node.transform;
                rect.SetParent(owner,false);
                var image=node.GetComponent<Image>();image.raycastTarget=false;image.color=color;
                return rect;
            }
            var border=Part(parent,"Aura.Follower.Health",new Color(.06f,.04f,.11f,.95f));
            border.SetAsFirstSibling();
            fill=Part(border,"Health",new Color(.31f,.9f,.42f));
            fill.anchorMin=Vector2.zero;fill.anchorMax=Vector2.one;
            fill.pivot=new Vector2(.5f,0);
            fill.offsetMin=Vector2.one;fill.offsetMax=-Vector2.one;
            return border;
        }
        internal static void ShowHealth(RectTransform bar,RectTransform fill,Rect screen,float ratio,float hp)
        {
            bar.localPosition=new Vector3(screen.xMax+10*ratio,screen.center.y);
            bar.sizeDelta=new Vector2(Mathf.Max(4,7*ratio),screen.height*.8f);
            fill.localScale=new Vector3(1,Mathf.Clamp01(hp),1);
        }
    }
}
