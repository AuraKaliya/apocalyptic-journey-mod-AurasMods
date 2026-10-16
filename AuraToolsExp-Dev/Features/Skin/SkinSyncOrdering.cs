using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.Dll.Features.Skin;

/// <summary>Ordered owner state within a server-issued room session.</summary>
internal sealed class SkinSyncOrdering
{
    private readonly Dictionary<string,long> revisions=new(StringComparer.Ordinal);
    internal string Session {get;private set;}="";
    internal void Reset(){Session="";revisions.Clear();}
    internal void KeepPlayers(IEnumerable<string> players)
    {
        var current=new HashSet<string>(players,StringComparer.Ordinal);
        foreach(var id in revisions.Keys.Where(id=>!current.Contains(id)).ToArray())revisions.Remove(id);
    }
    internal bool Accept(string session,string player,long revision)
    {
        if(!Guid.TryParseExact(session,"N",out _) || string.IsNullOrWhiteSpace(player) || revision<=0)return false;
        if(Session.Length>0&&Session!=session)return false;
        if(revisions.TryGetValue(player,out var previous)&&revision<=previous)return false;
        Session=session;revisions[player]=revision;return true;
    }
    internal bool HasVersionedState(string player)=>revisions.ContainsKey(player);
}

internal sealed class SkinSyncServerOrdering
{
    private readonly Dictionary<string,(object Connection,string Epoch,long Revision)> senders=new(StringComparer.Ordinal);
    internal void Clear()=>senders.Clear();
    internal void KeepPlayers(IEnumerable<string> players)
    {
        var active=new HashSet<string>(players,StringComparer.Ordinal);
        foreach(var id in senders.Keys.Where(id=>!active.Contains(id)).ToArray())senders.Remove(id);
    }
    internal bool Accept(string player,object connection,string epoch,long revision)
    {
        if(string.IsNullOrWhiteSpace(player)||!Guid.TryParseExact(epoch,"N",out _)||revision<=0)return false;
        if(senders.TryGetValue(player,out var prior)&&ReferenceEquals(prior.Connection,connection)
            &&(prior.Epoch!=epoch||revision<=prior.Revision))return false;
        senders[player]=(connection,epoch,revision);return true;
    }
}
