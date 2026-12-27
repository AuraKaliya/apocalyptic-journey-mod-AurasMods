using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;

namespace Aura.Core.Adventure.Modes;

/// <summary>One immutable decision for each physical cell. Native locks retain their original dice,
/// even when a route replaces the destination. A sealed cell never publishes its battle.</summary>
internal sealed class ChapterLayout
{
    internal const int Size=6;
    internal sealed class Cell
    {
        internal readonly int Position, DefaultIndex;
        internal readonly FixedRouteNode? Declared, Visible;
        internal bool Locked=>DefaultIndex>=0||Declared!=null;
        internal bool Sealed=>Declared!=Visible;
        internal Cell(int chapter,int position,int locked,FixedRouteNode? node,bool reveal)
        {
            Position=position;
            int ordinal=position==0?0:Size-position;
            DefaultIndex=ordinal<locked?chapter*locked+ordinal:-1;
            Declared=node;
            Visible=node?.Seal is RouteSeal seal&&!reveal
                ?new FixedRouteNode(chapter,position,RouteNodeKind.Story,seal.Map,seal.Content,seal.Icon):node;
        }
    }
    internal readonly IReadOnlyList<Cell> Cells;
    internal readonly int HandStart, HandSize;
    internal int EmptyCount=>Cells.Count(c=>!c.Locked);
    internal static bool CanReveal(string? stage)=>stage=="HiddenReady"||stage=="HiddenLive"||stage=="HiddenRetry";
    internal static bool MatchesWire(ModeRoute route,string[]? maps,string[]? targets)
    {
        if(maps?.Length!=Size||targets?.Length!=Size)return false;
        return route.Nodes.GroupBy(n=>n.Chapter).Any(chapter=>chapter.All(n=>
            maps[n.Position]==n.Map&&targets[n.Position]==n.Content||
            n.Seal is RouteSeal seal&&maps[n.Position]==seal.Map&&targets[n.Position]==seal.Content));
    }
    internal ChapterLayout(ModeRoute route,int chapter,int extraLocks,int removedCards,bool reveal)
    {
        int locked=2+extraLocks;
        HandSize=8-removedCards;HandStart=chapter*HandSize;
        if(chapter<0||chapter>4||locked<2||locked>Size||HandSize<0||HandSize>8)
            throw new InvalidOperationException("地图的原生锁定位或手牌范围无效。");
        var declared=route.Nodes.Where(n=>n.Chapter==chapter).ToDictionary(n=>n.Position);
        Cells=Array.AsReadOnly(Enumerable.Range(0,Size).Select(i=>
            new Cell(chapter,i,locked,declared.TryGetValue(i,out var n)?n:null,reveal)).ToArray());
        if(HandSize<EmptyCount)throw new InvalidOperationException("地图的原生手牌不足以填充空位。");
    }
    internal void CheckSources(int defaults,int hand)
    {
        if(Cells.Any(c=>c.DefaultIndex>=defaults)||hand<HandStart+HandSize)
            throw new InvalidOperationException("原生地图尚未生成完整的本层节点和手牌。");
    }
}
