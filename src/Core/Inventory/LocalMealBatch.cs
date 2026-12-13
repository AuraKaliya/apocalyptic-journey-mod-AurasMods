using System;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting;
using Aura.Core.Hosting.Modules;
using Data.Save;
using Witch;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Inventory;

// A frozen batch never grows when a later setting changes. Advancing the
// cursor before the native call also prevents a failed attempt being replayed.
internal sealed class LocalMealCursor
{
    private const int PortionsPerFrame=8;
    private readonly int portions,limit;
    private int position,eaten;
    private bool done;
    internal LocalMealCursor(int portions,int limit){this.portions=portions;this.limit=limit;}
    internal bool Advance(int currentLimit,Func<int,bool> eat)
    {
        if(done)return true;
        done=true;
        int maximum=Math.Min(limit,currentLimit),end=Math.Min(maximum,eaten+PortionsPerFrame);
        while(position<portions&&eaten<end)
        {
            if(!eat(position++))continue;
            eaten++;
        }
        return done=position>=portions||eaten>=maximum;
    }
}

internal sealed partial class InventoryService
{
    private sealed class MealPolicy
    {
        internal readonly SessionAccess Access;
        internal readonly Func<ScopeRef,int> Limit;
        internal MealPolicy(SessionAccess access,Func<ScopeRef,int> limit){Access=access;Limit=limit;}
        internal int Read(ScopeRef scope)
        {
            using (ExecutionGuard.Restrict(Access))return Math.Clamp(Limit(scope),0,128);
        }
    }

    private MealPolicy? mealPolicy;
    private object? currentBatch;
    private Result<IDisposable> RegisterMealBatch(SessionAccess access,Func<ScopeRef,int> remainingLimit)
    {
        var check=access.CheckControl();
        if(!check.IsSuccess)return Result<IDisposable>.Failure(check.Error);
        if(remainingLimit==null)return Result<IDisposable>.Failure(CoreErrorCode.InvalidInput,"缺少美餐策略。");
        if(mealPolicy!=null)return Result<IDisposable>.Failure(CoreErrorCode.Conflict,"已有本机美餐策略。");
        var policy=mealPolicy=new MealPolicy(access,remainingLimit);
        void Release()
        {
            if(ReferenceEquals(mealPolicy,policy)){mealPolicy=null;currentBatch=null;}
            access.RemoveCleanup(Release);
        }
        access.OnClose(Release);
        return Result<IDisposable>.Success(new ReleaseAction(Release));
    }

    // Only scene-local FoodItem objects belong to this path. Shared stock is claimed
    // separately by the host and never inferred from a food definition or a table row.
    private bool OnLocalBite(FoodItem first)
    {
        if(mealPolicy is not {} policy||native is not NativeInventoryHost host)return false;
        var access=policy.Access;
        try
        {
            var rest=GameApp.Instance?.breakObj;
            var role=RoleTable.Instance;
            if(rest==null||!rest.activeInHierarchy||!first.transform.IsChildOf(rest.transform)||
                !access.HasLocalPlayer||role==null||role.Id!=access.LocalPlayer.Id)return false;
            var active=access.Resolve(ScopeKind.Adventure,access.Runtime,OwnerRef.System);
            if(!active.IsSuccess)return false;
            var scope=active.Value;
            if(currentBatch!=null)return true;
            int limit=policy.Read(scope);
            if(limit<=0||first.dataConfig.data==null||!first.dataConfig.data.TryGetValue("Id",out var firstId))return false;
            var player=access.LocalPlayer;
            // Freeze this rest's actual remaining objects. Start next frame, after
            // Destroy has retired the manual bite. No future spawn joins this batch.
            var portions=rest.GetComponentsInChildren<FoodItem>(false)
                .Where(f=>!ReferenceEquals(f,first)&&host.Edible(f))
                .OrderBy(f=>f.GetInstanceID()).Select(f=>(Item:f,Data:f.dataConfig,Id:f.dataConfig.InstanceID)).ToArray();
            if(portions.Length==0)return false;
            var operation="local-meal/"+Guid.NewGuid().ToString("N");
            var token=currentBatch=new object();
            var cursor=new LocalMealCursor(portions.Length,limit);
            bool Live()=>ReferenceEquals(currentBatch,token)&&ReferenceEquals(mealPolicy,policy)&&ReferenceEquals(native,host)&&
                rest!=null&&rest.activeInHierarchy&&ReferenceEquals(GameApp.Instance?.breakObj,rest)&&
                access.HasLocalPlayer&&access.CheckWrite(scope).IsSuccess&&ReferenceEquals(role,RoleTable.Instance)&&
                role.Id==access.LocalPlayer.Id&&UIManager.Instance is {} ui&&ui.GetUI<CurtainTurnUI>("CurtainTurnUI")?.isActiveAndEnabled!=true;
            bool TryEat(int index)
            {
                var part=portions[index];
                var food=part.Item;
                if(!Live()||!host.Edible(food)||!ReferenceEquals(food.dataConfig,part.Data)||food.dataConfig.InstanceID!=part.Id)
                {
                    Diag.For(log,"inventory.item")?.Write(("operation",operation),("provider",access.Provider.Value),
                        ("player",role.Id),("instance",part.Id),("status","skipped"),("reason","portion-unavailable"));
                    return false;
                }
                // Suppress individual signals; the batch owns a single signal
                // after its last slice. Native health and revive rules still run.
                var previous=Dining;
                Dining=(operation,part.Id);
                try{NativeInventoryHost.Consume(food);}
                finally{Dining=previous;}
                Diag.For(log,"inventory.item")?.Write(("operation",operation),("provider",access.Provider.Value),
                    ("player",role.Id),("instance",part.Id),("status","applied"),("hp",role.San+"/"+role.MaxSan));
                return true;
            }
            bool Slice()
            {
                bool finished=true;
                try
                {
                    if(!Live())return true;
                    finished=cursor.Advance(policy.Read(scope),TryEat);
                    return finished;
                }
                catch(Exception ex){access.ReportCallback("inventory.meal-batch-failed",ex);return true;}
                finally
                {
                    if(finished&&ReferenceEquals(currentBatch,token))
                    {
                        currentBatch=null;
                        if(ReferenceEquals(role,RoleTable.Instance)&&access.HasLocalPlayer&&access.LocalPlayer.Equals(player)&&
                            access.CheckRead(scope).IsSuccess&&rest!=null&&rest.activeInHierarchy&&ReferenceEquals(GameApp.Instance?.breakObj,rest))
                            try{CompletedMeal?.Invoke(scope,player,operation,firstId);}
                            catch(Exception ex){access.ReportCallback("inventory.meal-presentation-failed",ex);}
                    }
                }
            }
            if(FrameWork.Enqueue(operation,Slice))return true;
            currentBatch=null;
            return false;
        }
        catch(Exception ex){currentBatch=null;access.ReportCallback("inventory.meal-batch-failed",ex);return false;}
    }
}
