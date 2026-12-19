using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    // Load the exact DLLs just built, without copying plugins into Assets or starting the game.
    public static class MediaResourceChecks
    {
        const BindingFlags Instance=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance;
        const BindingFlags Static=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Static;
        const string Media="Aura.Core.Presentation.Media.";

        static void CheckSamplerPixels(Texture2D tile,Texture2D clamp)
        {
            Require(tile.graphicsFormat==clamp.graphicsFormat&&tile.mipmapCount==clamp.mipmapCount&&
                tile.isReadable==clamp.isReadable,"matching sampler formats");
            void VerifyPixels(Texture2D texture)=>Require(texture.GetPixel(0,0).r>.95f&&texture.GetPixel(3,3).b>.95f,"sampler pixels");
            if(tile.isReadable)
            {
                VerifyPixels(tile);VerifyPixels(clamp);
                Debug.Log("[CoreMedia] PASS readable sampler pixels");
                return;
            }
            var previous=RenderTexture.active;
            var buffer=RenderTexture.GetTemporary(4,4,0);
            var result=new Texture2D(4,4,TextureFormat.RGBA32,false);
            try
            {
                foreach(var image in new[]{tile,clamp})
                {
                    Graphics.Blit(image,buffer);RenderTexture.active=buffer;
                    result.ReadPixels(new Rect(0,0,4,4),0,0);result.Apply();
                    VerifyPixels(result);
                }
                Debug.Log("[CoreMedia] PASS GPU-only sampler pixels");
            }
            finally
            {
                RenderTexture.active=previous;RenderTexture.ReleaseTemporary(buffer);Object.DestroyImmediate(result);
            }
        }

        public static void Verify()
        {
            string[] args=Environment.GetCommandLineArgs();
            int option=Array.IndexOf(args,"-auraConfiguration");
            string configuration=option>=0?args[option+1]:"Release";
            if(configuration!="Release"&&configuration!="Debug")throw new ArgumentException(nameof(configuration));
            var folder=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/bin/Aura.Core",configuration,"netstandard2.1"));
            Assembly Load(string name)=>Assembly.Load(File.ReadAllBytes(Path.Combine(folder,name+".dll")));
            Load("Aura.Foundation");
            Load("Aura.Core.Api");
            var core=Load("Aura.Core");
            BattlePresentationChecks.Verify(core);
            var poolType=core.GetType(Media+"MediaResourcePool",true);
            var fileType=core.GetType(Media+"MediaFile",true);
            var texture=poolType.GetMethod("Texture",Instance,null,new[]{typeof(string),typeof(Func<byte[]>),typeof(TextureWrapMode),typeof(bool)},null);
            var sprite=poolType.GetMethod("Sprite",Instance,null,new[]{typeof(string),typeof(Func<byte[]>),typeof(float)},null);
            int opened=0,reusedCount=0;
            Action<bool,long> count=(hit,start)=>{if(hit)reusedCount++;else opened++;};
            var pool=(IDisposable)Activator.CreateInstance(poolType,Instance,null,new object[]{null,(Action<Exception>)Debug.LogException,count},null);
            var fixture=new Texture2D(4,4,TextureFormat.RGBA32,false);
            Sprite borrowed=null;
            AudioClip sound=null;
            try
            {
                for(int i=0;i<4;i++)for(int j=0;j<4;j++)fixture.SetPixel(i,j,i<2?Color.red:Color.blue);
                fixture.Apply();
                var bytes=fixture.EncodeToPNG();
                string digest;
                using(var sha=SHA256.Create())digest=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
                int reads=0;
                Func<byte[]> read=()=>{reads++;return bytes;};
                IDisposable Image(TextureWrapMode wrap,bool cpu=false)=>(IDisposable)texture.Invoke(pool,new object[]{digest,read,wrap,cpu});
                IDisposable Icon(float ppu)=>(IDisposable)sprite.Invoke(pool,new object[]{digest,read,ppu});
                var first=Image(TextureWrapMode.Repeat);
                var other=Image(TextureWrapMode.Repeat);
                var clamp=Image(TextureWrapMode.Clamp);
                var icon=Icon(100);
                var scaled=Icon(64);
                var named=poolType.GetMethod("NamedFrame",Instance);
                var idle=(IDisposable)named.Invoke(pool,new object[]{digest,bytes,"Idle"});
                var movement=(IDisposable)named.Invoke(pool,new object[]{digest,bytes,"Walk"});
                var idleSprite=Value<Sprite>(idle);
                var walkSprite=Value<Sprite>(movement);
                var tile=Value<Texture2D>(first);
                var picture=Value<Sprite>(icon);
                var pixel=Value<Texture2D>(clamp);
                var thumbnail=Value<Sprite>(scaled);
                Require(reads==1&&tile==Value<Texture2D>(other)&&pixel!=tile,"source sharing");
                Require(tile.wrapMode==TextureWrapMode.Repeat&&pixel.wrapMode==TextureWrapMode.Clamp,"sampler isolation");
                CheckSamplerPixels(tile,pixel);
                Require(picture.texture==pixel&&thumbnail.texture==pixel&&picture!=thumbnail&&thumbnail.pixelsPerUnit==64,"sprite geometry");
                Require(idleSprite!=walkSprite&&idleSprite.name=="Idle"&&walkSprite.name=="Walk"&&
                    idleSprite.texture==pixel&&walkSprite.texture==pixel,"independent replay frame names");
                Require(opened==1&&reusedCount==6,"acquisition counters");
                idle.Dispose();movement.Dispose();
                first.Dispose();first.Dispose();other.Dispose();clamp.Dispose();icon.Dispose();
                Require(pixel!=null&&thumbnail!=null&&thumbnail.texture==pixel,"premature release");
                scaled.Dispose();
                Require(pixel==null&&tile==null&&picture==null&&thumbnail==null&&idleSprite==null&&walkSprite==null,"last release");
                var probe=fileType.GetMethod("ProbeFrame",Static);
                Require((bool)probe.Invoke(null,new object[]{bytes}),"capture frame probe");

                var cpu=Image(TextureWrapMode.Clamp,true);
                var reused=Icon(100);
                var pixels=Value<Texture2D>(cpu);
                Require(reads==2&&pixels.isReadable&&Value<Sprite>(reused).texture==pixels&&pixels.GetPixel(0,0).r>.9f,"CPU access");
                borrowed=Sprite.Create(fixture,new Rect(0,0,4,4),Vector2.one*.5f);
                sound=AudioClip.Create("fixture",32,1,22050,false);
                foreach(Object host in new Object[]{borrowed,sound})
                {
                    var borrow=fileType.GetMethod("Borrow",Static,null,new[]{host.GetType()},null);
                    var file=(IDisposable)borrow.Invoke(null,new object[]{host});
                    file.Dispose();file.Dispose();
                    Require(host!=null&&fixture!=null,"borrowed asset destroyed");
                }
                pool.Dispose();
                Require(pixels==null,"runtime shutdown");
                cpu.Dispose();reused.Dispose();
            }
            finally
            {
                pool.Dispose();
                if(sound!=null)Object.DestroyImmediate(sound);
                if(borrowed!=null)Object.DestroyImmediate(borrowed);
                Object.DestroyImmediate(fixture);
            }
            Debug.Log($"[CoreMedia] PASS {configuration} {core.ManifestModule.ModuleVersionId} sharing, sampling, sprites, named replay frames, capture frame, CPU access, borrowing, release and shutdown");
        }

        static T Value<T>(object lease)=>(T)lease.GetType().GetProperty("Value",Instance).GetValue(lease);
        static void Require(bool ok,string message)
        {
            if(!ok)throw new InvalidOperationException("Core media failed: "+message);
        }
    }
}
