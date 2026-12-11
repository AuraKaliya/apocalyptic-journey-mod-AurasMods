using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Records;
using Aura.Core.Presentation.Media;
using Aura.Core.Records;
using UnityEngine;

namespace Aura.Core.Replay;

// Drive the registered score component with recorded time. A changed declaration cannot stand in for the original artwork.
internal sealed class ReplayNotation : IDisposable
{
    private readonly StructuredTrack track;
    private readonly StructuredTrack.Take take;
    private readonly Canvas canvas;
    private readonly int width,height;
    private readonly EffectBundleLibrary bundles=new();
    private readonly Dictionary<string,(string Signature,NotationGraphic View)> views=new(StringComparer.Ordinal);
    private int cursor;
    private long previous=-1,sequence=-1,first=-1;
    internal ReplayNotation(StructuredTrack track,StructuredTrack.Take take,Canvas canvas,int width,int height)
    {this.track=track;this.take=take;this.canvas=canvas;this.width=width;this.height=height;}
    private NotationGraphic View(NoteFrame note)
    {
        if(views.TryGetValue(note.Id,out var prior))
        {
            if(prior.Signature!=note.Signature)throw new InvalidDataException("谱面资源版本已变更 "+note.Id);
            return prior.View;
        }
        var rule=track.Media?.Notations.FirstOrDefault(r=>r.Id==note.Id&&r.Matches(note.Signature))?.ForReplay(note.Signature);
        if(rule==null)throw new InvalidDataException("缺少录制时的星谱声明或原始资源 "+note.Id);
        var root=new GameObject("ReplayNotation",typeof(RectTransform)){layer=canvas.gameObject.layer};
        root.transform.SetParent(canvas.transform,false);
        var view=root.AddComponent<NotationGraphic>();
        try
        {
            view.Bind(track.Media!,track.Runtime,rule,bundles,()=>true,_=>{});
            views.Add(note.Id,(note.Signature,view));
            return view;
        }
        catch{view.Release();root.SetActive(false);UnityEngine.Object.Destroy(root);throw;}
    }
    internal void At(ReplayFrame frame,ReplaySegment span)
    {
        long now=frame.PresentationMilliseconds;
        if(now<previous||frame.Sequence<sequence||span.FirstSequence!=first)Clear();
        while(cursor<take.Notes.Length)
        {
            var (row,note)=take.Notes[cursor];
            if(row.PresentationMilliseconds>now||row.AfterSequence>frame.Sequence)break;
            if(row.AfterSequence>=span.FirstSequence)
            {
                var view=View(note);
                if(note.Slot<0||note.Slot>=view.Capacity||note.Text.Length>view.Capacity||note.Phrase.Length>view.Capacity)throw new InvalidDataException("星谱槽位或谱句无效。");
                view.ReplayAt(row.PresentationMilliseconds/1000f);
                view.Show(note.Text);
                if(note.Token.Length!=0&&now-row.PresentationMilliseconds<view.VisibleMilliseconds(note.Order))
                    view.Cue(note.Token,note.Slot,note.Phrase,new Vector2(note.X*width,note.Y*height),
                        new Vector2(note.Width*width,note.Height*height),note.Rotation,note.Order,note.Visible);
            }
            cursor++;
        }
        foreach(var item in views.Values)item.View.ReplayAt(now/1000f);
        first=span.FirstSequence;sequence=frame.Sequence;previous=now;
    }
    private void Clear()
    {
        foreach(var item in views.Values)
        {
            item.View.gameObject.SetActive(false);item.View.Release();UnityEngine.Object.Destroy(item.View.gameObject);
        }
        views.Clear();cursor=0;
    }
    public void Dispose(){Clear();bundles.Dispose();}
}
