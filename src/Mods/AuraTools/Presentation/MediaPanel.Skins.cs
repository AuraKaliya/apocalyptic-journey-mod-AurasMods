using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using V=Aura.Core.Api.Presentation.ViewComponent;
using S=Aura.Core.Api.Presentation.PresentationSlot;
using G=Aura.Core.Api.GUI.GuiControls;

namespace AuraTools.Presentation;

internal sealed partial class MediaPanel
{
    private static readonly Dictionary<string,string> Moves=new()
    {
        ["Idle"]="待机",["Attack"]="攻击",["Hit"]="受击",["Skill"]="技能",["Special"]="特殊",
        ["Special1"]="特殊一",["Special2"]="特殊二",["Defend"]="防御"
    };
    private static string RoleGroup(string id)=>id switch
    {
        "career_17"=>"career_1","career_11"=>"career_5","career_10"=>"career_7",
        "career_12" or "career_13" or "career_18"=>"career_6",_=>id
    };
    private Dictionary<string,string> formTitles=new();
    private bool showAllForms,skinInfo,restoreOutfit,skinLoop=true,skinPlaying=true,statusPose;
    private string skinView="立绘",move="Idle";
    private PoseCursor poseCursor=new();
    private float skinScale=1;
    private PresentationChoices? skinBefore;
    private bool SkinDirty=>skinBefore!=null&&(restoreOutfit||pendingOption!=null);
    private string RoleName(string id)=>formTitles.TryGetValue(id,out var known)?known:
        Subjects(open!.Value,S.RoleSkin).FirstOrDefault(x=>x.Id==id).Name??"已保存的角色";
    private void ResetSkinView()
    {
        skinInfo=false;restoreOutfit=false;skinPlaying=skinLoop=true;statusPose=false;skinScale=1;skinBefore=null;
        skinView="立绘";move="Idle";poseCursor=new();pendingOption=null;visualPrompt="";pendingExit=null;
    }
    private V? BasePortrait(string key,ScopeRef scope,string name)
    {
        if(media is not ICharacterAppearanceApi api)return null;
        var art=api.ResolveAppearance(scope,new CharacterAppearance(subject,statusPose?ResourceUse.CharacterPortrait:ResourceUse.CareerPortrait,original:true));
        return art.IsSuccess&&art.Value.Image is {Length:>0} image?Picture(key,image,name):null;
    }
    private void ApplySkin(bool leave)
    {
        if(!CanEdit||skinBefore==null)return;
        string key=pendingExit??"Close";
        var wanted=restoreOutfit?null:pendingOption?.Id;
        var state=media.GetPresentationChoices(open!.Value,S.RoleSkin,subject);
        if(!state.IsSuccess||!state.Value.Options.Any(o=>Same(o,pendingOption))||
            restoreOutfit&&(media is not IVisualPreferences prefs||prefs.InheritedOutfit(open.Value,subject) is not {IsSuccess:true} inherited||
            inherited.Value!=pendingOption?.Id))
        {message="素材已更新，请重新选择。";return;}
        Write(skinBefore,wanted);
        var check=media.GetPresentationChoices(open.Value,S.RoleSkin,subject);
        if(!check.IsSuccess||Own(check.Value)!=wanted)return;
        ResetSkinView();message="已保存当前形态的外观。";
        if(leave)ExitVisual(key);
    }
    private V SkinWindow(ScopeRef scope)
    {
        if(visualPrompt=="离开")return LeaveWindow(true);
        if(visualPage=="个人素材")return MaterialWindow(true);
        var reply=media.GetPresentationChoices(scope,S.RoleSkin,subject);
        string back=panel==overlay?"返回备战":"角色列表";
        if(!reply.IsSuccess)return Decision("角色皮肤","当前角色资料不可用",reply.Error.Message,L("Hint","请重新选择角色。"),Button("Back",back,()=>ExitVisual("Back")));
        var state=reply.Value;
        var name=RoleName(subject);
        var current=state.Options.FirstOrDefault(o=>o.Id==state.Effective&&o.Available);
        var partial=state.Source==PresentationSource.Unavailable?
            state.Options.FirstOrDefault(o=>o.Id==state.Selection&&!o.Available&&o.LocalArtwork!=null):null;
        current??=partial;
        var pending=state.Options.FirstOrDefault(o=>Same(o,pendingOption));
        bool changed=pendingOption!=null&&pending==null;
        var outfit=pendingOption==null?current:pending;
        bool original=outfit==null||outfit.Id==VisualScope.Original;
        var head=new List<V>{Button("Back",back,()=>ExitVisual("Back")),L("MediaTitle","角色皮肤  ·  "+name)};
        var forms=formTitles.Where(p=>RoleGroup(p.Key)==RoleGroup(subject)).ToArray();
        if(forms.Length>1)foreach(var pair in forms)
            head.Add(Pick("Form/"+pair.Key,pair.Value,pair.Key==subject,()=>Target(pair.Key),!SkinDirty));
        head.Add(Button("Manage","个人素材",()=>visualPage="个人素材",!SkinDirty&&pictures!=null&&CanEdit));
        head.Add(Button("Close","关闭",()=>ExitVisual("Close")));
        var right=new List<V>{G.Section("Options","皮肤选择")};

        void Add(V part,int size){right.Add(part);}
        void Candidate(PresentationOption? item)
        {
            string id=item?.Id??"Original";
            bool active=item==null?current==null||current.Id==VisualScope.Original:current?.Id==id;
            bool trying=item==null?original&&SkinDirty&&!changed:Same(item,pending);
            var image=item==null?BasePortrait("SkinImage/Original",scope,name):OptionImage("SkinImage/"+id,scope,S.RoleSkin,subject,item);
            string source=item==null?SkinSource(image?.Resource):SkinSource(item.Resource);
            var pick=Pick(item==null?"OriginalSkin":"Pick/"+id,item==null?Original:Caption(item,false),trying,()=>{
                restoreOutfit=false;pendingOption=item??state.Options.FirstOrDefault(o=>o.Id==VisualScope.Original);
                if(active){pendingOption=null;skinBefore=null;}else skinBefore=state;
                poseCursor=new();move="Idle";message="";
            },item?.Available!=false).WithAction(GuiActionRole.Category,trying);
            var tag=active?item!=null&&item==partial?"部分生效":"使用中":trying?"试穿中":item?.Available==false?"不可用":"";
            Add(H("Candidate/"+id,trying?"Picked":"Info",new[]{-3,-5,-3},image??L("MissingSkin/"+id,"暂无立绘"),
                D("Option/"+id,"Tight",new[]{-1,33},pick,L("SkinSource/"+id,source)),
                G.DetailNote("SkinStatus/"+id,active?"detail.current":trying?"detail.pending":"detail.status",tag)),128);
        }
        var gallery=state.Options.Where(o=>o.Id!=VisualScope.Original).ToArray();
        var sources=gallery.Select(x=>SkinSource(x.Resource)).Distinct().OrderBy(x=>x).ToArray();
        if(!sources.Contains(skinSource))skinSource="";
        if(gallery.Length>4||skinQuery.Length>0||skinSource.Length>0)
        {
            actions["FindSkin"]=text=>{skinQuery=text??"";skinPage=0;};
            Add(G.Search("FindSkin",skinQuery,"搜索皮肤名称或来源",subjectGeneration),52);
            if(sources.Length>1)Add(selectors.Field("SkinProvider",skinSource.Length==0?"全部来源":skinSource,
                ()=>sources.Prepend("").Select((x,i)=>Pick("SkinProvider/"+i,x.Length==0?"全部来源":x,skinSource==x,()=>{skinSource=x;skinPage=0;})),language:language),52);
        }
        var matches=GuiDirectory.Filter(gallery.Where(o=>skinSource==""||SkinSource(o.Resource)==skinSource),skinQuery,
            x=>Caption(x,false),x=>SkinSource(x.Resource));
        skinPage=Math.Min(skinPage,Math.Max(0,matches.Length-1)/6);
        if(skinSource==""&&skinQuery.Trim().Length==0)Candidate(null);
        if(matches.Length==0&&(skinSource!=""||skinQuery.Trim().Length!=0))Add(L("NoSkin","没有匹配的皮肤"),48);
        foreach(var item in matches.Skip(skinPage*6).Take(6))Candidate(item);
        if(matches.Length>6)
        {
            actions["SkinPages/Prev"]=_=>skinPage--;
            actions["SkinPages/Next"]=_=>skinPage++;
            Add(GuiDirectory.Pages("SkinPages",skinPage,matches.Length,6),52);
        }
        bool outside=pending?.Id==VisualScope.Original?(skinSource!=""||skinQuery.Trim().Length!=0):
            pending!=null&&!matches.Skip(skinPage*6).Take(6).Contains(pending);
        if(outside)Add(L("FilteredSkin","试穿对象不在本页，已保留当前预览。"),48);
        var tracks=outfit?.Tracks??Array.Empty<RoleAnimationTrack>();
        if(changed)Add(L("ChangedSource","素材已更换，请重新选择。"),50);
        if(partial!=null)Add(L("Reason","备战立绘暂用原版，其他可用部位继续生效。"),52);
        else if(state.Reason.Length>0)Add(L("Reason",state.Reason+"   已回退"),52);
        actions["Supported"]=_=>skinInfo=!skinInfo;
        Add(G.DetailDisclosure("Supported","查看皮肤详情",skinInfo),48);
        void Line(string key,string text,string result)=>Add(H("Feature/"+key,"Line",new[]{-2,-3},L("Label/"+key,text),L("Support/"+key,result)),46);
        string poster=original?"沿用角色原件":"静态立绘";
        var career=skinInfo&&original?(media as ICharacterAppearanceApi)?.ResolveAppearance(scope,
            new CharacterAppearance(subject,ResourceUse.CareerPortrait,AppearanceMotion.Live2D,original:true)):null;
        bool live=original?career?.IsSuccess==true&&career.Value.Model.HasValue:outfit?.HasLivePortrait==true;
        var artwork=outfit?.LocalArtwork;
        var status=artwork!=null&&media is ICharacterAppearanceApi api?api.ResolveAppearance(scope,
            new CharacterAppearance(subject,ResourceUse.CharacterPortrait,published:artwork.Status)):null;
        bool nativeStatus=original||outfit?.CareerPortraitOnly==true||artwork!=null&&status?.IsSuccess!=true;
        var idle=tracks.FirstOrDefault(t=>t.State=="Idle");
        if(skinInfo)
        {
            Line("Career","备战立绘",live?"Live2D · 备战可见":outfit?.Available==false?"沿用角色原件":poster);
            Line("Status","状态立绘",nativeStatus?"沿用角色原件":poster);
            Line("Map","地图形象",idle==null?"沿用原版":"待机动画 · "+idle.Frames.Count+" 帧");
            Line("Battle","战斗形象",tracks.Count==0?"沿用原版":tracks.Count+" 类动作 · "+tracks.Count(t=>t.Frames.Count==1)+" 类静态");
            var sharing=media is IPresentationSyncApi sync?sync.CanShare(scope,S.RoleSkin,outfit?.Id??VisualScope.Original):null;
            Line("Sync","房间显示",sharing?.IsSuccess==true&&sharing.Value?"对方需有相同版本":"仅本机或沿用原版");
            Add(L("KeepAvatar",artwork==null?"头像和未覆盖的图像沿用角色原件。":"选角图标和本人头像随皮肤切换，图鉴与对话沿用原件。"),54);
        }
        var display=new List<V>();
        var heights=new List<int>();
        void Show(V child,int size){display.Add(child);heights.Add(size);}
        Show(Row("Views",new[]{"立绘","动作","地图形象","战斗表现"}.Select(tab=>Pick("SkinTab/"+tab,tab,skinView==tab,()=>{
            skinView=tab;poseCursor=new();skinPlaying=true;if(tab is "地图形象" or "战斗表现")move="Idle";
        })).ToArray()),54);
        if(skinView=="立绘")
        {
            var picture=changed?null:original||statusPose&&nativeStatus||!statusPose&&outfit?.Available==false?BasePortrait("PreviewImage",scope,name):
                statusPose&&status?.IsSuccess==true&&status.Value.Image is {} image?Picture("PreviewImage",image,name):
                OptionImage("PreviewImage",scope,S.RoleSkin,subject,outfit);
            Show(picture??L("NoPose",changed?"请重新选择皮肤":MissingPortrait),-1);
            Show(G.Toolbar("Poses",L("PoseTitle",(original?Original:Caption(outfit!,false))+"    ·    "+(statusPose?"状态立绘":"备战立绘")),
                Pick("Career","备战",!statusPose,()=>statusPose=false),Pick("Status","状态",statusPose,()=>statusPose=true)),52);
        }
        else if(skinView=="地图形象"&&idle==null)Show(L("NoSequence","当前外观没有可用的待机动画，地图沿用原版形象。"),-1);
        else if(tracks.Count==0)Show(L("NoSequence","当前外观没有独立动作，游戏沿用角色原有动作。"),-1);
        else
        {
            string Label(string id)=>Moves.TryGetValue(id,out var title)?title:"其他";
            var track=tracks.FirstOrDefault(t=>t.State==move)??tracks[0];
            int frames=track.Frames.Count;
            if(skinView=="动作"&&tracks.Count>1)
                Show(H("Moves","Line",new[]{100,320,-1},L("Movement","动作"),selectors.Field("MoveList",Label(track.State),
                    ()=>tracks.Select(t=>Pick("Move/"+t.State,Label(t.State),track.State==t.State,()=>{
                        move=t.State;poseCursor=new();skinPlaying=true;
                    })),language:language),L("Timing",frames==1?"静态姿态":frames+" 帧")),54);
            V Pose(RoleAnimationTrack t,string key)=>new V(key,new VisualPose(S.RoleSkin,subject,outfit!,t.State,skinPlaying,skinLoop,skinScale,cursor:t==track?poseCursor:null),Label(t.State));
            if(skinView=="战斗表现")
            {
                var poses=tracks.OrderBy(t=>t.State=="Idle"?0:t.State=="Hit"?1:t.State=="Skill"?2:3).Take(3);
                Show(Row("BattlePoses",poses.Select(t=>D("Pose/"+t.State,"Tight",new[]{-1,44},Pose(t,"Battle/"+t.State),
                    L("Name/"+t.State,Label(t.State)+" · "+t.Frames.Count+" 帧"))).ToArray()),-1);
            }
            else if(skinView=="地图形象")
                Show(D("Footing","Tight",new[]{-2,-4,40,-1},L("MapTop",""),Pose(track,"Motion"),L("Center/Baseline","─────  ◇  ─────"),L("MapBottom","")),-1);
            else Show(Pose(track,"Motion"),-1);
            if(skinView=="地图形象")Show(L("State","待机站位参考"),42);
            var transport=new List<V>();
            if(frames>1)
            {
                transport.Add(Button("Play",skinPlaying?"暂停":"播放",()=>skinPlaying=!skinPlaying));
                transport.Add(Button("Replay","重播",()=>{poseCursor=new();skinPlaying=true;}));
                if(!skinPlaying)transport.Add(Button("Step","下一帧",()=>poseCursor=new((poseCursor.Frame+1)%frames)));
                transport.Add(Pick("Loop","循环",skinLoop,()=>skinLoop=!skinLoop));
            }
            transport.Add(L("Scale","缩放    "+Math.Round(skinScale*100)+"%"));
            transport.Add(Button("Smaller","−",()=>skinScale-=.25f,skinScale>.5f));
            transport.Add(Button("Larger","＋",()=>skinScale+=.25f,skinScale<2));
            Show(G.Toolbar("Transport",transport.ToArray()),56);
        }
        var commands=new List<V>{L("Notice",message.Length>0?message:SkinDirty?
            (restoreOutfit?"恢复后使用    ":"正在试穿    ")+(changed?Unavailable:original?Original:Caption(outfit!,false)):
            "当前使用    "+(partial==null?CurrentName(state):Caption(partial,false)+" · 部分生效"))};
        if(Own(state)!=null&&!restoreOutfit)commands.Add(Button("Reset","恢复默认",()=>{
            if(media is not IVisualPreferences prefs||prefs.InheritedOutfit(scope,subject) is not {IsSuccess:true} inherited||
               state.Options.FirstOrDefault(x=>x.Id==inherited.Value&&x.Available) is not {} fallback)
            {message="无法预览默认外观，请重新选择角色。";return;}
            ResetSkinView();restoreOutfit=true;skinBefore=state;pendingOption=fallback;message="";
            skinSource=skinQuery="";subjectGeneration++;
            skinPage=Math.Max(0,Array.IndexOf(gallery,fallback))/6;
        },CanEdit));
        if(SkinDirty)commands.Add(Button("CancelTry","取消试穿",()=>{ResetSkinView();message="";}));
        commands.Add(Button("Save","应用",()=>ApplySkin(false),CanEdit&&SkinDirty&&!changed,true));
        var footer=G.Toolbar("SelectionActions",commands.ToArray());
        var inspector=D("SkinInspector","Sheet",new[]{-1},G.List("SkinChoices",right));
        return G.Workspace("SkinStudio",G.Toolbar("DocumentBar",head.ToArray()),
            H("Compare","Line",new[]{-62,-38},D("Stage","Stage",heights.ToArray(),display.ToArray()),inspector),footer);
    }
}
