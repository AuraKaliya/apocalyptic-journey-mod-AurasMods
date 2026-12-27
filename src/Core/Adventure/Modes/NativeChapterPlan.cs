using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Data.Save;
using Mirror;
using Newtonsoft.Json;
using UnityEngine;
using Witch;
using Witch.UI.Window;
using UIManager=Witch.UI.UIManager;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class NativeModes
{
    // RpcNextMap advances currentNode immediately, including before a fight is
    // resolved. LastNode is the chapter head used by MapSelectUI.GetNodes.
    internal static MapTree.Node SavedCell(MapTree.Node? first,int level)
    {
        int start=level/ChapterLayout.Size*ChapterLayout.Size;
        for(int depth=start;depth<=level;depth++)
        {
            if(first==null||first.depth!=depth)break;
            if(depth==level)return first;
            first=first.GetChild(0);
        }
        throw new InvalidOperationException("无法核对存档中的本层地图及当前节点。");
    }
    internal static List<MapTree.Node> RemainingHand(ChapterLayout layout,MapTree.Node[] nodes,List<MapTree.Node> offers)
    {
        var hand=offers.GetRange(layout.HandStart,layout.HandSize);
        foreach(var cell in layout.Cells.Where(c=>!c.Locked))
        {
            var placed=nodes[cell.Position];
            if(placed.data==null)continue;
            // The native JSON can contain distinct copies. Match the roll too:
            // two cards with the same name do not necessarily have the same dice.
            string dice=JsonConvert.SerializeObject(placed.NodeDice);
            int index=hand.FindIndex(n=>n.data["Id"]==placed.data["Id"]&&n.data["NodeId"]==placed.data["NodeId"]&&
                JsonConvert.SerializeObject(n.NodeDice)==dice);
            if(index<0)throw new InvalidOperationException("已放置的节点与本层原始手牌不符。");
            hand.RemoveAt(index);
        }
        return hand;
    }
    // Replace Normal's drawing step only. Keep its generation, hand, random streams, map
    // transport, game save and transitions. Never initialize a discarded native boss.
    internal bool InitializeChapter(ModeManagerProxy proxy,MapSelectUI view)
    {
        if(!Owns(proxy)||!NetworkServer.active||proxy.Plan.Spec.Route is not ModeRoute route||
            proxy.Level%6!=0||!Slots(route,proxy.Level).Any())return false;
        try
        {
            if(!OwnsView(view))throw new InvalidOperationException("地图窗口与当前冒险不一致。");
            var plan=ResolveChapter()??throw new InvalidOperationException(chapterError);
            var tree=proxy.MapTree;
            int start=proxy.Level;
            if(!tree.hasUsed.Contains(start/6))proxy.GeneratrMap();
            plan.Layout.CheckSources(tree.DefaultNode.Count,tree.SelectNode.Count);
            var prior=tree.currentNode??throw new InvalidOperationException("缺少本层入口。");
            // A save can point either to the tail of the previous chapter or to an
            // already generated first cell. Never append a second chain on retry.
            bool resume=prior.depth==start&&GameSaveManager.GetNode()?.depth==start&&prior.GetChild(0)!=null;
            if(!resume&&prior.depth!=start-1&&!(start==0&&prior.depth==0))
                throw new InvalidOperationException("存档所在的地图节点与本层入口不符。");
            var nodes=resume?view.GetNodes():Enumerable.Range(0,ChapterLayout.Size).Select(i=>new MapTree.Node("null"){depth=start+i}).ToArray();
            if(!resume)for(int i=1;i<nodes.Length;i++)nodes[i-1].SetChild(0,nodes[i]);
            var remaining=RemainingHand(plan.Layout,nodes,tree.SelectNode);
            PrepareCells(plan,nodes,tree,start);
            if(!resume)
            {
                prior.depth=start-1;
                prior.SetChild(0,nodes[0]);
            }
            tree.currentNode=nodes[0];GameSaveManager.UpdateNode(nodes[0]);
            view.transform.Find("Map").GetComponent<CanvasGroup>().blocksRaycasts=true;
            ChapterTitle(view);
            DrawCells(view,plan,nodes,false);
            view.SendNode();
            int placed=plan.Layout.HandSize-remaining.Count;
            if(placed==0)view.ReadyToSelect();
            else{view.CreateMapItem(remaining);view.UpdateCardItemPos();}
            var hand=view.transform.Find("MapSelect");
            for(int i=0;i<plan.Layout.EmptyCount;i++)
            {
                var blank=UnityEngine.Object.Instantiate(hand.Find("NullPrefab").gameObject,hand);
                blank.AddComponent<MapItem>();blank.name="Null";
                blank.GetComponent<ObjectGroup>().blocksRaycasts=true;
                blank.SetActive(i<placed);blank.transform.SetAsLastSibling();
            }
            if(PlayerManager.Instance.isServer)GameServer.Instance.SaveGame();
            SafeBoxUI.SafeboxSave();Singleton<GameRuntimeData>.Instance.Save();view.MapAnimation();
        }
        catch(Exception error)
        {
            ChapterFailure(error);
            UIManager.Instance?.ShowTip(chapterError);
        }
        return true;
    }

    private void PrepareCells(ChapterPlan plan,MapTree.Node[] nodes,MapTree tree,int start)
    {
        if(nodes==null||nodes.Length!=ChapterLayout.Size||nodes.Where((n,i)=>n==null||n.depth!=start+i).Any())
            throw new InvalidOperationException("存档中的本层地图不是连续六格。");
        var staged=new MapTree.Node?[nodes.Length];
        foreach(var cell in plan.Layout.Cells)
        {
            if(!cell.Locked)continue;
            int i=cell.Position;
            var source=cell.DefaultIndex>=0?tree.DefaultNode[cell.DefaultIndex]:null;
            var copy=new MapTree.Node("null"){NodeDice=nodes[i].NodeDice??source?.NodeDice};
            if(cell.Visible is FixedRouteNode slot)SetNode(this,copy,slot,plan.Rows[i]);
            else copy.data=new Dictionary<string,string>(source!.data,StringComparer.Ordinal);
            if(copy.NodeDice==null||!copy.data.ContainsKey("Id")||!copy.data.ContainsKey("NodeId")||!copy.data.ContainsKey("Type"))
                throw new InvalidOperationException("本层锁定节点的数据不完整。");
            staged[i]=copy;
        }
        for(int i=0;i<nodes.Length;i++)if(staged[i] is MapTree.Node next)
        {
            nodes[i].data=next.data;nodes[i].NodeDice=next.NodeDice;
        }
    }

    private bool ApplyChapter(MapSelectUI view,ChapterPlan plan,MapTree.Node[] nodes)
    {
        try
        {
            var map=boundMap!;var tree=map.ModeMapManager.MapTree;
            plan.Layout.CheckSources(tree.DefaultNode.Count,tree.SelectNode.Count);
            PrepareCells(plan,nodes,tree,map.Level/6*6);
            DrawCells(view,plan,nodes,true);
            return true;
        }
        catch(Exception error){ChapterFailure(error);return false;}
    }
    private void DrawCells(MapSelectUI view,ChapterPlan plan,MapTree.Node[] nodes,bool reuse)
    {
        foreach(var cell in plan.Layout.Cells)
        {
            int i=cell.Position;var node=nodes[i];
            if(node.data==null||!cell.Locked&&reuse)continue;
            var visual=cell.Visible??new FixedRouteNode(node.depth/6,i,
                node.data["Type"]=="Fight"?RouteNodeKind.Encounter:RouteNodeKind.Story,node.data["Id"],node.data["NodeId"]);
            // A dragged card owns a separate node. Clearing its former cell
            // must never clear the card that just returned to the hand.
            var displayed=cell.Locked?node:new MapTree.Node("null"){data=node.data,NodeDice=node.NodeDice};
            TryFixedVisual(view,visual,displayed,reuse,cell.Locked);
        }
    }

    // Native SetNodes reads every visible control back into the save. Fixed cells are
    // owned by the plan even if the view is between redraws or one image is missing.
    private static bool SelectFreeCells(MapSelectUI __instance,bool ___isCloseing)
    {
        if(CurrentRoute(out var host) is not ModeRoute route||!Slots(route,host!.boundMap!.Level).Any())return true;
        if(___isCloseing||!NetworkServer.active||!host.OwnsView(__instance)||host.ResolveChapter() is not ChapterPlan plan)return false;
        var nodes=__instance.GetNodes();
        var grid=__instance.transform.Find("Map/NodeContent");
        if(grid==null||grid.childCount!=ChapterLayout.Size||nodes.Length!=ChapterLayout.Size)return false;
        var updates=plan.Layout.Cells.Where(c=>!c.Locked).Select(cell=>
        {
            var source=grid.GetChild(cell.Position).GetComponentInChildren<MapItem>()?.node;
            return (Destination:nodes[cell.Position],Row:source?.data,Dice:source?.NodeDice);
        }).ToArray();
        foreach(var entry in updates){entry.Destination.data=entry.Row;entry.Destination.NodeDice=entry.Dice;}
        __instance.SendNode();
        return false;
    }
}
