using Aura.Core.Api.Adventure.Worlds;

namespace Aura.Core.Adventure.Worlds;

// Keep the latest local goal until a host frame actually contains its coordinates.
// A transport submission may race an updated membership generation.
internal sealed class WorldWalkIntent
{
    int x,y;
    internal WorldFacing Facing {get;private set;}
    long submitted=-1,stage=-1;
    float due;
    internal bool Pending {get;private set;}
    internal void Aim(int px,int py,WorldFacing facing=WorldFacing.Front)
    {
        x=px;y=py;Facing=facing;Pending=true;
    }
    internal void Clear(){Pending=false;submitted=stage=-1;due=0;}
    internal void Confirm(TravelFrame frame,TravelMember local)
    {
        if(!Pending)return;
        if(stage!=frame.Stage){submitted=-1;stage=frame.Stage;due=0;}
        if(local.X==x&&local.Y==y&&local.Facing==Facing&&local.Sequence>submitted){Pending=false;submitted=-1;}
    }
    internal bool Urgent(TravelFrame frame,TravelMember local,int radius)
    {
        if(!Pending||!frame.Running||frame.Held)return false;
        if(WorldChorus.Exposed(frame.Round,y)!=WorldChorus.Exposed(frame.Round,local.Y))return true;
        foreach(var token in frame.Members)
        {
            if(token.Trail.Length==0)continue;
            int end=token.Trail[token.Trail.Length-1];
            if(WorldPulse.Near(x,y,end,radius)!=WorldPulse.Near(local.X,local.Y,end,radius))return true;
        }
        return false;
    }
    internal TravelOrder? TrySend(TravelFrame frame,TravelMember local,float now,bool final=false)
    {
        if(!Pending||!final&&now<due||submitted==local.Sequence&&now<due+.55f)return null;
        stage=frame.Stage;submitted=local.Sequence;due=now+.075f;
        var order=frame.Order(local.Id,"walk","",x,y);
        order.Facing=Facing;
        return order;
    }
}
