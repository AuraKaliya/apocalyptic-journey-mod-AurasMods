using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Records;
using Aura.Core.Api.Presentation;
using UnityEngine;

namespace Aura.Core.Replay
{
    // Both the preview and AVI use exactly the same archive, drawing and fallback.
    internal sealed class ReplayImage : IDisposable
    {
        private readonly int width, height, size;
        private readonly ReplaySceneTrack? original;
        private readonly NativeReplayRenderer? native;
        private readonly LegacyV17.Native.V17FrameRenderer? historical;
        private readonly StructuredFrameRenderer? structured;
        private readonly Texture2D frame;
        private readonly Font font;
        private readonly Color32[] pixels;
        private Color32[] atlas = Array.Empty<Color32>();
        private int atlasWidth, atlasHeight;
        private bool dirty = true;
        private string? lastRenderFailure;
        internal readonly HashSet<string> FallbackReasons=new(StringComparer.Ordinal);
        private readonly Color32 ink = new Color32(235,240,241,255);
        private readonly Color32 muted = new Color32(157,180,184,255);
        private readonly Color32 shield = new Color32(101,190,220,255);
        private readonly Color32 player = new Color32(101,204,163,255);
        private readonly Color32 enemy = new Color32(238,134,110,255);
        private readonly Color32 track = new Color32(51,67,73,255);
        private sealed class Caption
        {
            internal readonly string Text; internal readonly int X, Y, MaxX; internal readonly Color32 Color;
            internal Caption(string text,int x,int y,int maxX,Color32 color){Text=text;X=x;Y=y;MaxX=maxX;Color=color;}
        }
        internal ReplayImage(VideoProfile profile,ReplaySceneTrack? original=null)
        {
            this.original=original;
            if(original?.Historical is LegacyV17.V17Timeline archive)historical=new LegacyV17.Native.V17FrameRenderer(archive,profile.Width,profile.Height);
            else if(original!=null)native=new NativeReplayRenderer(original);
            if(original?.Structured!=null)structured=new StructuredFrameRenderer(original.Structured,profile.Width,profile.Height);
            width=profile.Width;height=profile.Height;size=Math.Max(11,Math.Min(24,height/24));
            font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei UI","Microsoft YaHei","Noto Sans CJK SC","Arial"},size);
            if(font==null)throw new InvalidOperationException("未能打开回放画面的中文字体。");
            frame=new Texture2D(width,height,TextureFormat.RGBA32,false);
            pixels=new Color32[width*height]; Font.textureRebuilt+=Rebuilt;
        }
        private void Rebuilt(Font rebuilt){if(rebuilt==font)dirty=true;}
        private void Rectangle(int x,int y,int w,int h,Color32 color)
        {
            int left=Math.Max(0,x),right=Math.Min(width,x+w);
            for(int row=Math.Max(0,y);row<Math.Min(height,y+h);row++)
                for(int col=left;col<right;col++)pixels[(height-row-1)*width+col]=color;
        }
        private void ReadAtlas()
        {
            var texture=font.material.mainTexture;
            if(texture==null)throw new InvalidOperationException("无法读取回放文字图集。");
            atlasWidth=texture.width;atlasHeight=texture.height;
            var target=RenderTexture.GetTemporary(atlasWidth,atlasHeight,0,RenderTextureFormat.ARGB32);
            var old=RenderTexture.active;Texture2D? copy=null;
            try
            {
                Graphics.Blit(texture,target);RenderTexture.active=target;
                copy=new Texture2D(atlasWidth,atlasHeight,TextureFormat.RGBA32,false);
                copy.ReadPixels(new Rect(0,0,atlasWidth,atlasHeight),0,0);copy.Apply(false);
                atlas=copy.GetPixels32();dirty=false;
            }
            finally{RenderTexture.active=old;RenderTexture.ReleaseTemporary(target);if(copy!=null)UnityEngine.Object.Destroy(copy);}
        }
        private void Draw(Caption caption)
        {
            int x=caption.X;
            foreach(char c in caption.Text)
            {
                if(!font.GetCharacterInfo(c,out var glyph,size))continue;
                if(x+glyph.advance>caption.MaxX)break;
                int w=glyph.maxX-glyph.minX,h=glyph.maxY-glyph.minY;
                for(int y=0;y<h;y++)
                {
                    float v=(y+.5f)/h;
                    var from=Vector2.Lerp(glyph.uvTopLeft,glyph.uvBottomLeft,v);
                    var to=Vector2.Lerp(glyph.uvTopRight,glyph.uvBottomRight,v);
                    for(int i=0;i<w;i++)
                    {
                        int px=x+glyph.minX+i,py=caption.Y+size-glyph.maxY+y;
                        if(px<0||px>=width||py<0||py>=height)continue;
                        var uv=Vector2.Lerp(from,to,(i+.5f)/w);
                        int ax=Mathf.Clamp((int)(uv.x*atlasWidth),0,atlasWidth-1),ay=Mathf.Clamp((int)(uv.y*atlasHeight),0,atlasHeight-1);
                        int at=(height-1-py)*width+px;byte alpha=atlas[ay*atlasWidth+ax].a;
                        if(alpha>0)pixels[at]=Color32.Lerp(pixels[at],caption.Color,alpha/255f);
                    }
                }
                x+=glyph.advance;
            }
        }
        private void Summary(ReplayFrame picture,string reason)
        {
            Array.Fill(pixels,new Color32(21,30,34,255));int pad=Math.Max(8,width/50);
            var words=new List<Caption>();
            void Label(string s,int x,int y,int max,Color32 color)=>words.Add(new Caption(s,x,y,max,color));
            string time=TimeSpan.FromMilliseconds(picture.PresentationMilliseconds).ToString(@"hh\:mm\:ss\.fff",CultureInfo.InvariantCulture);
            Label("战况面板  "+time+"    #"+picture.Sequence+"    "+reason,pad,pad,width-pad,ink);
            Rectangle(pad,pad+size+7,width-pad*2,1,track);
            var groups=new[]{picture.Units.Where(u=>u.Team==CombatTeam.Players).ToArray(),picture.Units.Where(u=>u.Team!=CombatTeam.Players).ToArray()};
            for(int side=0;side<2;side++)
            {
                int left=pad+side*(width/2),right=(side+1)*width/2-pad;
                var team=groups[side];var color=side==0?player:enemy;
                int top=pad*2+size+4;
                Label(side==0?"队伍":"敌方及其他单位",left,top,right,color);top+=size+6;
                int available=height-size*4-pad-top;
                int rows=Math.Max(1,available/(size*2+8));int cols=Math.Max(1,(team.Length+rows-1)/rows);
                for(int i=0;i<team.Length;i++)
                {
                    int slot=i/rows,y=top+(i%rows)*(size*2+8);
                    int x=left+(right-left)*slot/cols,edge=left+(right-left)*(slot+1)/cols-3;
                    var u=team[i];Label("#"+u.Generation+"  "+(u.Name.Length>0?u.Name:u.Id),x,y,edge,u.Dead?muted:ink);
                    Label(u.Health+" / "+u.MaximumHealth+"    盾 "+u.Shield,x,y+size,edge,shield);
                    double fraction=u.MaximumHealth>0?Math.Min(1,Math.Max(0,(double)u.Health/u.MaximumHealth)):0;
                    Rectangle(x,y+size*2+1,edge-x,3,track);
                    Rectangle(x,y+size*2+1,(int)((edge-x)*fraction),3,color);
                }
            }
            int footer=height-pad-3*size;Rectangle(pad,footer-4,width-pad*2,1,track);
            var fact=picture.Fact;
            Label(fact.Kind+"    "+fact.Source+"    "+fact.ExecutorId+" → "+(fact.After?.Name??fact.TargetId??""),
                pad,footer,width-pad,ink);
            Label("损血 "+fact.HealthLost+"    破盾 "+fact.ShieldAbsorbed+"    有效治疗 "+fact.EffectiveHeal,pad,footer+size,width-pad,muted);
            Label(fact.OperationId+"  "+fact.StepId,pad,footer+size*2,width-pad,muted);
            font.RequestCharactersInTexture(string.Concat(words.SelectMany(w=>w.Text).Distinct()),size);
            if(dirty||atlas.Length==0)ReadAtlas();
            foreach(var caption in words)Draw(caption);
            frame.SetPixels32(pixels);frame.Apply(false);
        }
        private string RenderFailure(ReplayFrame picture, Exception error)
        {
            var reason = error.GetBaseException().Message;
            if (reason != lastRenderFailure)
            {
                lastRenderFailure = reason;
                Diag.For(Aura.Core.Hosting.Modules.RuntimeDiagnostics.NativeSink,"replay.render-failed")?.Write(
                    ("battle",picture.BattleId),("step",picture.Sequence),("historical",historical!=null),("reason",error));
            }
            return reason;
        }

        private (bool Native,string? Observation,string[] Reasons) Compose(ReplayFrame picture,ReplaySegment? span)
        {
            if(historical!=null)
            {
                try{historical.Draw(picture,frame);return (true,picture.Fact.StepId,Array.Empty<string>());}
                catch (Exception e)
                {
                    string reason = RenderFailure(picture, e);
                    Summary(picture, reason);
                    return (false, picture.Fact.StepId, new[] { reason });
                }
            }
            if(span!=null&&structured!=null&&original?.Structured?.Has(picture.BattleId)==true)
            {
                try{return(true,structured.Draw(picture,span,frame),Array.Empty<string>());}
                catch(Exception e)
                {
                    string reason=RenderFailure(picture,e);
                    Summary(picture,reason);
                    return(false,null,new[]{reason});
                }
            }
            var observed=span==null?null:original?.At(span,picture.Sequence,picture.PresentationMilliseconds);
            var why=original?.Basic(picture.BattleId)==true?new[]{ReplaySceneTrack.BasicReason}:ReplaySceneTrack.Gaps(observed,picture.PresentationMilliseconds);
            if(why.Length==0&&native!=null)
            {
                try{native.Draw(observed!.Scene!,frame);return(true,observed.Id,why);}
                catch (Exception e) { why = new[] { RenderFailure(picture, e) }; }
            }
            Summary(picture,why.FirstOrDefault()??"缺少原画面");
            return(false,observed?.Id,why);
        }
        internal RenderedReplayPicture Preview(ReplayFrame picture,ReplaySegment span)
        {
            var state=Compose(picture,span);
            return new RenderedReplayPicture(picture,new ViewBitmap(width,height,frame.GetRawTextureData(),false),state.Observation,state.Native,state.Reasons,
                historical!=null,original?.Structured?.Has(picture.BattleId)==true);
        }
        internal byte[] Encode(ReplayFrame picture,ReplaySegment span,bool allowFallback)
        {
            var state=Compose(picture,span);
            if(!state.Native&&!allowFallback)throw new InvalidOperationException("原画面无法输出，须确认降级："+string.Join("，",state.Reasons));
            if(!state.Native)foreach(var reason in state.Reasons)FallbackReasons.Add(reason);
            return frame.EncodeToJPG(82);
        }
        internal byte[] Encode(ReplayFrame picture){Summary(picture,"缺少原画面");return frame.EncodeToJPG(82);}
        public void Dispose(){structured?.Dispose();historical?.Dispose();native?.Dispose();Font.textureRebuilt-=Rebuilt;UnityEngine.Object.Destroy(frame);UnityEngine.Object.Destroy(font);}
    }
}
