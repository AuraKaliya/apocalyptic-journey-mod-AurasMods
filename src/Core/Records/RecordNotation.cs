using System;
using Aura.Core.Api.Hosting;
using Aura.Core.Presentation.Media;
using UnityEngine;

namespace Aura.Core.Records;

// Rule signature covers provider, resources (including hashes), glyphs, material parameters and geometry.
internal sealed class NoteFrame
{
    public string Id="",Signature="",Text="",Token="",Phrase="",Play="";
    public int Slot,Order;
    public bool Visible;
    public float X,Y,Width,Height,Rotation;
}

internal sealed partial class AdventureRecordService
{
    internal MediaService? PresentationMedia {get;private set;}
    internal void BindPresentation(MediaService signals,Presentation.ChoiceRouter choices)
    {
        PresentationMedia=signals;
        signals.RecordNotation=Note;
        choices.RecordDecision=(scope,kind,value)=>
        {
            if(battle.Equals(scope))Decision(kind,value);
        };
    }
    private void Note(ScopeRef scope,MediaService.NoteRule rule,string notes,string play,string token,string phrase,
        int slot,int order,Vector2 origin,Vector2 size,float rotation,bool visible)
    {
        if(!battle.Equals(scope)||!PrivateComplete||Screen.width<=0||Screen.height<=0)return;
        ObserveMotion(s=>s.Note(new NoteFrame{Id=rule.Id,Signature=rule.Signature,Text=notes,Play=play,Token=token,Phrase=phrase,
            Slot=slot,Order=order,X=origin.x/Screen.width,Y=origin.y/Screen.height,Width=size.x/Screen.width,
            Height=size.y/Screen.height,Rotation=rotation,Visible=visible}));
    }
    private sealed partial class PresentationSession
    {
        internal void Note(NoteFrame note)=>Commit(new SceneCommit{Notation=note});
    }
}
