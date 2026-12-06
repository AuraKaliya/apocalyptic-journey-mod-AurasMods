using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object=UnityEngine.Object;

namespace Aura.Core.Records;

/// <summary>
/// A one-frame tap on the authenticated battle camera. The caller owns foreground, player and
/// battle checks. The returned sRGB texture is borrowed only for the duration of received().
/// Call Tick even when not scheduling a new sample, and dispose on scene or owner change.
/// </summary>
internal sealed class NativeBattleColor:IDisposable
{
    private Sample? current;
    private bool disposed,requestSingleCamera;
    internal bool Pending=>current!=null;

    internal bool Request(Camera original,int width,int height,Func<bool> eligible,Action<Texture2D> received,Action<string> failed)
    {
        if(disposed||current!=null)return false;
        var sample=current=new Sample(this,original,width,height,eligible,received,failed);
        sample.Start(requestSingleCamera);
        return true;
    }

    internal void Tick()
    {
        var sample=current;
        if(sample!=null&&sample.Frame!=Time.frameCount)sample.Missed();
    }

    public void Dispose()
    {
        disposed=true;
        current?.Cancel();
    }

    private sealed class Sample
    {
        private static bool submitting;
        private readonly NativeBattleColor owner;
        private readonly Camera original;
        private readonly SynchronizationContext? main=SynchronizationContext.Current;
        private readonly int width,height;
        private readonly Stack<Camera> rendering=new();
        private Func<bool>? eligible;
        private Action<Texture2D>? received;
        private Action<string>? failed;
        private RenderTexture? image,singleTarget;
        private bool listening,armed,insideCapture,copied,singleSubmitted,finishing,closed;
        private RenderTexture? entryTarget;
        private string? rejected;
        private int display,mask,sourceWidth,sourceHeight;
        internal readonly int Frame=Time.frameCount;

        internal Sample(NativeBattleColor owner,Camera camera,int width,int height,Func<bool> eligible,
            Action<Texture2D> received,Action<string> failed)
        {
            this.owner=owner;original=camera;this.width=width;this.height=height;
            this.eligible=eligible;this.received=received;this.failed=failed;
        }

        private bool Current()=>!closed&&!owner.disposed&&ReferenceEquals(owner.current,this)&&Frame==Time.frameCount&&
            original!=null&&original.isActiveAndEnabled&&ReferenceEquals(Camera.main,original)&&
            original.cameraType==CameraType.Game&&original.targetTexture==null&&original.targetDisplay==display&&
            original.pixelWidth==sourceWidth&&original.pixelHeight==sourceHeight&&original.cullingMask==mask;

        private bool Authorized()=>Current()&&eligible?.Invoke()==true&&Current();

        internal void Start(bool singleCamera)
        {
            try
            {
                if(original==null||width<=0||height<=0||SystemInfo.graphicsDeviceType==GraphicsDeviceType.Null||
                    GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset)
                {Finish("当前设备或渲染管线没有可读取的原战斗相机颜色。");return;}
                display=original.targetDisplay;mask=original.cullingMask;
                sourceWidth=original.pixelWidth;sourceHeight=original.pixelHeight;
                if(sourceWidth<=0||sourceHeight<=0||!Authorized()){Finish("原战斗相机或画面授权已变更。");return;}
                if(submitting||!original.TryGetComponent<UniversalAdditionalCameraData>(out var data)||data.renderType!=CameraRenderType.Base||
                    data.scriptableRenderer==null)
                {Finish("原战斗视图没有可区分的 URP 主相机。");return;}
                // The default 25641160 renderer is internal Renderer2D. Unlike UniversalRenderer,
                // it never enqueues a CapturePass, even when a camera bridge listener exists.
                bool twoDimensional=data.scriptableRenderer.GetType().FullName=="UnityEngine.Rendering.Universal.Renderer2D";
                entryTarget=RenderTexture.active;
                image=RenderTexture.GetTemporary(width,height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
                // A pooled texture may contain bytes from a previous UI. Blank it before handing it to the GPU.
                var previous=RenderTexture.active;
                try{RenderTexture.active=image;GL.Clear(false,true,Color.clear);}
                finally{RenderTexture.active=previous;}
                // 25641160 reuses the base camera's capture callbacks for its overlay cameras.
                // Keep track of the actual camera currently rendering and accept only the base pass.
                listening=true;
                RenderPipelineManager.beginCameraRendering+=Begin;
                RenderPipelineManager.endCameraRendering+=End;
                // Only arm the asynchronous bridge if we can release it on Unity's main thread
                // even after a renderer aborts without an endCameraRendering notification.
                if(twoDimensional||singleCamera||main?.GetType().FullName!="UnityEngine.UnitySynchronizationContext")
                {RenderSingle();return;}
                CameraCaptureBridge.AddCaptureAction(original,Copy);
                armed=true;
            }
            catch(Exception e){Finish(e.GetBaseException().Message);}
        }

        private void Begin(ScriptableRenderContext context,Camera camera)
        {
            if(closed)return;
            if(singleTarget!=null&&(!ReferenceEquals(camera,original)||rendering.Count!=0||singleSubmitted||
                !ReferenceEquals(original.targetTexture,singleTarget)||owner.disposed||Frame!=Time.frameCount))
                rejected="原战斗相机离屏渲染进入了非预期的相机或帧。";
            rendering.Push(camera);
        }

        private void Copy(RenderTargetIdentifier source,CommandBuffer commands)
        {
            if(closed||rendering.Count==0||!ReferenceEquals(rendering.Peek(),original))return;
            insideCapture=true;
            try
            {
                if(copied||rendering.Count!=1||!Authorized()){rejected="原相机重复、嵌套渲染或失去本帧授权。";return;}
                // Never fall through to the active framebuffer, desktop or the final camera stack.
                if(source==BuiltinRenderTextureType.CameraTarget||source==BuiltinRenderTextureType.CurrentActive||
                    source==BuiltinRenderTextureType.None||source==BuiltinRenderTextureType.Depth||source.Equals(default(RenderTargetIdentifier)))
                {rejected="原相机未提供可辨认的独立颜色附件。";return;}
                commands.Blit(source,new RenderTargetIdentifier(image!));
                copied=true;
            }
            catch(Exception e){rejected=e.GetBaseException().Message;}
            finally{insideCapture=false;}
        }

        private void End(ScriptableRenderContext context,Camera camera)
        {
            if(closed||rendering.Count==0)return;
            var started=rendering.Pop();
            if(!ReferenceEquals(started,camera))
            {
                rejected="原相机渲染边界不一致。";
                if(singleTarget==null)Finish(rejected);
                return;
            }
            if(!ReferenceEquals(camera,original))return;
            if(singleTarget!=null){singleSubmitted=true;return;}
            // RenderSingleCamera has submitted its command buffer here. The capture enumerator
            // has also returned, so removing our action cannot invalidate another observer.
            if(rejected!=null){Finish(rejected);return;}
            if(!copied){Missed();return;}
            Finish(null);
        }

        internal void Missed()
        {
            if(Application.isBatchMode&&!owner.disposed)owner.requestSingleCamera=true;
            Finish("原战斗相机在采样帧内未交付颜色。");
        }

        // Renderer2D and batch players without an automatic render loop request only the original
        // base camera at native dimensions. URP's StandardRequest would also include UpperUI.
        private void RenderSingle()
        {
            if(submitting||Camera.current!=null||!Authorized()){Finish("原相机离屏请求已失效或正在渲染。");return;}
            var previous=RenderTexture.active;
            var oldTarget=original.targetTexture;
            var oldRect=original.rect;
            var oldAspect=original.aspect;
            var oldProjection=original.projectionMatrix;
            var oldStableProjection=original.nonJitteredProjectionMatrix;
            submitting=true;
            try
            {
                singleTarget=RenderTexture.GetTemporary(sourceWidth,sourceHeight,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
                RenderTexture.active=singleTarget;
                GL.Clear(true,true,Color.clear);
                RenderTexture.active=previous;
                var request=new UniversalRenderPipeline.SingleCameraRequest{destination=singleTarget};
                if(RenderPipeline.SupportsRenderRequest(original,request))
                    RenderPipeline.SubmitRenderRequest(original,request);
                else rejected="原渲染管线不支持单台战斗相机的离屏请求。";
                if(rejected==null&&singleSubmitted&&rendering.Count==0&&Frame==Time.frameCount&&!owner.disposed)
                {
                    Graphics.Blit(singleTarget,image);
                    copied=true;
                }
            }
            finally
            {
                try
                {
                    if(original!=null)
                    {
                        if(ReferenceEquals(original.targetTexture,singleTarget))original.targetTexture=oldTarget;
                        if(!original.rect.Equals(oldRect))original.rect=oldRect;
                        if(!original.aspect.Equals(oldAspect))
                        {
                            original.ResetAspect();
                            if(!original.aspect.Equals(oldAspect))original.aspect=oldAspect;
                        }
                        if(!original.projectionMatrix.Equals(oldProjection))
                        {
                            original.ResetProjectionMatrix();
                            if(!original.projectionMatrix.Equals(oldProjection))original.projectionMatrix=oldProjection;
                        }
                        if(!original.nonJitteredProjectionMatrix.Equals(oldStableProjection))original.nonJitteredProjectionMatrix=oldStableProjection;
                    }
                }
                finally
                {
                    submitting=false;
                    RenderTexture.active=previous;
                    if(singleTarget!=null){RenderTexture.ReleaseTemporary(singleTarget);singleTarget=null;}
                }
            }
            Finish(rejected??(copied&&singleSubmitted?null:"原战斗相机没有实际绘制本次离屏请求。"));
        }

        internal void Cancel()
        {
            // The camera bridge enumerates a live HashSet. An authorization callback may retire
            // its own scene; in that case leave removal to End after the enumerator returns.
            if(closed||finishing||singleTarget!=null)return; // SubmitRenderRequest owns a synchronous finally.
            if(!insideCapture&&!rendering.Contains(original)){Finish("采样已撤销。");return;}
            eligible=null;received=null;failed=null;
            // End may never arrive if another renderer aborts the camera. The next Unity Update
            // can always detach the bridge after its live action enumerator has unwound.
            main!.Post(_=>Finish("采样已撤销。"),null);
        }

        private void Finish(string? reason)
        {
            if(closed||finishing)return;
            finishing=true;
            Texture2D? pixels=null;
            try
            {
                if(listening)
                {
                    listening=false;
                    RenderPipelineManager.beginCameraRendering-=Begin;
                    RenderPipelineManager.endCameraRendering-=End;
                }
                if(armed){armed=false;CameraCaptureBridge.RemoveCaptureAction(original,Copy);}
                if(owner.disposed)return;
                if(reason==null&&(!Authorized()||image==null||!image.IsCreated()))reason="战斗相机的原帧、授权或颜色附件已失效。";
                if(reason==null)
                {
                    var previous=RenderTexture.active;
                    try
                    {
                        RenderTexture.active=image;
                        pixels=new Texture2D(width,height,TextureFormat.RGBA32,false,false){hideFlags=HideFlags.HideAndDontSave};
                        pixels.ReadPixels(new Rect(0,0,width,height),0,0,false);
                        // URP may use the spare alpha channel for intermediate data. Camera output is opaque.
                        var bytes=pixels.GetRawTextureData<byte>();
                        bool written=false;
                        for(int i=3;i<bytes.Length;i+=4)
                        {
                            written|=(bytes[i]|bytes[i-1]|bytes[i-2]|bytes[i-3])!=0;
                            bytes[i]=255;
                        }
                        if(!written)throw new InvalidOperationException("原战斗相机没有向独立颜色附件写入画面。");
                        pixels.Apply(false,false);
                    }
                    finally{RenderTexture.active=previous;}
                    if(!Current())reason="战斗相机的本帧归属失效。";
                }
                if(reason==null)received?.Invoke(pixels!);
                else Report(reason);
            }
            catch(Exception e){Report(e.GetBaseException().Message);}
            finally
            {
                closed=true;
                if(ReferenceEquals(owner.current,this))owner.current=null;
                received=null;failed=null;eligible=null;rendering.Clear();
                if(pixels!=null)Object.Destroy(pixels);
                if(image!=null)
                {
                    if(ReferenceEquals(RenderTexture.active,image))RenderTexture.active=entryTarget;
                    RenderTexture.ReleaseTemporary(image);image=null;
                }
            }
        }
        private void Report(string reason)
        {
            if(owner.disposed)return;
            try{failed?.Invoke(reason);}
            catch(Exception e){Debug.LogException(e);}
        }
    }
}
