#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine.Video;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Gui.Preview
{
    public sealed partial class SpiritWarehousePreview
    {
        public GameObject wishMaster;
        RectTransform wish;
        readonly CanvasGroup[] cards=new CanvasGroup[10];
        Image flash;
        Button acknowledge;
        RawImage screen;
        VideoPlayer player;
        RenderTexture movie;
        float started;
        bool results,settled;
        int revealedFrame;
        static string WishSource(string file)=>Path.Combine(Art,"GUI/Sources/SpiritWarehouse",file);
        static readonly Color[] Quality={new(.74f,.77f,.80f),new(.38f,.78f,.43f),new(.29f,.68f,.94f)};
        bool WishVisible=>wish&&wish.gameObject.activeSelf;

        void PrepareWish()
        {
            if(wish)return;
            wish=(RectTransform)Instantiate(wishMaster,transform,false).transform;
            wish.gameObject.name=wishMaster.name;
            wish.gameObject.hideFlags=HideFlags.DontSave;
            wish.anchorMin=Vector2.zero;wish.anchorMax=Vector2.one;
            wish.offsetMin=wish.offsetMax=Vector2.zero;
            foreach(var pair in LocalLabels(wish))
            {
                captions.Add(pair.Key,pair.Value);
                var shadow=pair.Value.gameObject.AddComponent<Shadow>();
                shadow.effectDistance=new Vector2(1,-1);
                shadow.effectColor=new Color(0,0,0,.62f);
            }
            screen=At(wish,"Opening/Film").GetComponent<RawImage>();
            flash=At(wish,"Results/Flash").GetComponent<Image>();
            acknowledge=At(wish,"Results/Return").GetComponent<Button>();
            var bg=Show(wish,"Results/Backdrop",ImageFile(WishSource("WishBackdrop.png")));
            if(bg.sprite)bg.sprite.texture.filterMode=FilterMode.Bilinear;
            var frame=ImageFile(WishSource("WishFrame.png"));
            if(frame)frame.texture.filterMode=FilterMode.Bilinear;
            for(int i=0;i<cards.Length;i++)
            {
                cards[i]=At(wish,"Results/Cards/Item"+i).GetComponent<CanvasGroup>();
                cards[i].GetComponent<Image>().sprite=frame;
            }
            Corner("Opening/Skip",RevealResults);
            Corner("Results/Return",CloseWish);
        }
        void Corner(string path,Action action)
        {
            var rect=At(wish,path);
            var label=captions[At(rect,"Label")];
            var events=rect.gameObject.AddComponent<EventTrigger>();
            void Feedback(EventTriggerType kind,float alpha,float scale)
            {
                var entry=new EventTrigger.Entry{eventID=kind};
                entry.callback.AddListener(_=>{
                    label.CrossFadeAlpha(alpha,.10f,true);
                    rect.localScale=new Vector3(scale,scale,1);
                });
                events.triggers.Add(entry);
            }
            label.color=Color.white;
            Feedback(EventTriggerType.PointerEnter,1,1);
            Feedback(EventTriggerType.PointerExit,.86f,1);
            Feedback(EventTriggerType.PointerDown,1,.94f);
            Feedback(EventTriggerType.PointerUp,1,1);
            Click(wish,path,action);
        }
        void SwitchPresentation(bool showResults)
        {
            results=showResults;started=Time.unscaledTime;
            Active(wish,"Opening",!results);Active(wish,"Results",results);
            string key=results?"Results/Return":"Opening/Skip";
            var button=At(wish,key);
            button.localScale=Vector3.one;
            captions[At(button,"Label")].canvasRenderer.SetAlpha(.86f);
            if(EventSystem.current)EventSystem.current.SetSelectedGameObject(null);
        }
        void PresentWish(IReadOnlyList<Gear> batchItems,float? previewAt=null)
        {
            PrepareWish();
            for(int i=0;i<cards.Length;i++)
            {
                var card=cards[i];var piece=batchItems[i];
                var tint=Quality[piece.grade-1];
                card.GetComponent<Image>().color=card.GetComponent<Outline>().effectColor=tint;
                Show(card.transform,"Icon",Relic(piece));
                Write(card.transform,"Stars",new string('★',piece.grade));
                Write(card.transform,"Name",piece.name);
                Write(card.transform,"Stat",Keys[piece.rolls[0]]+" +"+piece.rolls[1]);
            }
            window.gameObject.SetActive(false);
            wish.gameObject.SetActive(true);
            SwitchPresentation(false);
            if(previewAt.HasValue)
            {
                RevealResults();
                SampleReveal(previewAt.Value);
                started-=previewAt.Value;
                return;
            }
            Active(wish,"Opening/Status",true);screen.enabled=false;
            string source=WishSource("WishOpening.mp4");
            if(!File.Exists(source)){RevealResults();return;}
            movie=new RenderTexture(1920,1080,0,RenderTextureFormat.ARGB32){hideFlags=HideFlags.HideAndDontSave};
            if(!movie.Create()){RevealResults();return;}
            screen.texture=movie;
            player=screen.gameObject.AddComponent<VideoPlayer>();
            player.playOnAwake=false;player.waitForFirstFrame=true;
            player.skipOnDrop=true;player.isLooping=false;
            if(Application.isBatchMode&&Time.captureFramerate>0)player.timeUpdateMode=VideoTimeUpdateMode.GameTime;
            player.source=VideoSource.Url;
            player.url=new Uri(source).AbsoluteUri;
            player.renderMode=VideoRenderMode.RenderTexture;
            player.targetTexture=movie;player.aspectRatio=VideoAspectRatio.FitInside;
            player.audioOutputMode=Application.isBatchMode?VideoAudioOutputMode.None:VideoAudioOutputMode.Direct;
            player.prepareCompleted+=Ready;
            player.errorReceived+=VideoFailed;
            player.loopPointReached+=Finished;
            player.Prepare();
        }
        void Ready(VideoPlayer source)
        {
            if(source!=player)return;
            Active(wish,"Opening/Status",false);screen.enabled=true;
            started=Time.unscaledTime;source.Play();
        }
        void VideoFailed(VideoPlayer source,string error)
        {
            if(source!=player)return;
            Debug.LogWarning("祈愿短片播放失败，显示已生成的结果。"+error);
            RevealResults();
        }
        void Finished(VideoPlayer source){if(player==source)RevealResults();}
        void ReleaseMovie()
        {
            if(player)
            {
                player.prepareCompleted-=Ready;player.errorReceived-=VideoFailed;player.loopPointReached-=Finished;
                player.Stop();player.targetTexture=null;
                if(Application.isPlaying)Destroy(player);else DestroyImmediate(player);
                player=null;
            }
            if(screen)screen.texture=null;
            if(movie){movie.Release();DestroyImmediate(movie);movie=null;}
        }
        void RevealResults()
        {
            if(!WishVisible||results)return;
            ReleaseMovie();
            SwitchPresentation(true);
            revealedFrame=Time.frameCount;
            SampleReveal(0);
        }
        // Same time base and easing for play mode and deterministic Game view frames.
        public void SampleReveal(float seconds)
        {
            var light=Color.white;
            light.a=1-Mathf.Clamp01(seconds/.72f);
            flash.color=light;flash.enabled=light.a>0;
            // Skip and Return share the same corner. A double click during the flash must not dismiss the results.
            acknowledge.interactable=!flash.enabled;
            for(int i=0;i<cards.Length;i++)
            {
                float t=Mathf.Clamp01((seconds-i*.09f)/.32f);
                float scale=t>.82f?Mathf.Lerp(1.04f,1,(t-.82f)/.18f):Mathf.Lerp(.72f,1.04f,1-Mathf.Pow(1-t,3));
                cards[i].alpha=t;
                cards[i].transform.localScale=new Vector3(scale,scale,1);
            }
            settled=seconds>=(cards.Length-1)*.09f+.32f;
        }
        bool UpdateWish(bool escape)
        {
            if(!WishVisible)return false;
            float elapsed=Time.unscaledTime-started;
            if(!results)
            {
                if(escape||!player||elapsed>(player.isPrepared?player.length+8:8))RevealResults();
            }
            else if(escape&&Time.frameCount!=revealedFrame)CloseWish();
            else if(!settled)SampleReveal(elapsed);
            return true;
        }
        void CloseWish()
        {
            if(!WishVisible)return;
            ReleaseMovie();wish.gameObject.SetActive(false);
            window.gameObject.SetActive(true);
            if(EventSystem.current)EventSystem.current.SetSelectedGameObject(At(window,"Inventory/Shelf/Action0").gameObject);
        }
        void ReleaseWish()
        {
            ReleaseMovie();
            if(wish)DestroyImmediate(wish.gameObject);
            wish=null;screen=null;flash=null;acknowledge=null;
            Array.Clear(cards,0,cards.Length);
        }
    }
}
#endif
