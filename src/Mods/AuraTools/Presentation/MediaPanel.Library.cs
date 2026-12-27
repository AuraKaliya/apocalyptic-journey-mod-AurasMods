using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.GUI;
using V=Aura.Core.Api.Presentation.ViewComponent;
using S=Aura.Core.Api.Presentation.PresentationSlot;
using G=Aura.Core.Api.GUI.GuiControls;

namespace AuraTools.Presentation;

internal sealed partial class MediaPanel
{
    private readonly IPersonalPictures? pictures;
    private IPictureImport? importing;
    private IDisposable? choosingPicture;
    private PersonalPicture? selectedPicture,frozen;
    private string materialName="",pictureType="";
    private float magnify=1,cropX,cropY;
    private bool removePicture,replacePicture;
    private long pictureRequest;
    private void ReleaseMaterials()
    {
        pictureRequest++;choosingPicture?.Dispose();choosingPicture=null;importing?.Dispose();importing=null;
        pictureQuery=pictureType="";picturePage=0;selectedPicture=frozen=null;removePicture=replacePicture=false;materialName="";magnify=1;cropX=cropY=0;
    }
    private void ChoosePicture(PictureUse use,bool update)
    {
        if(!CanEdit||pictures==null||choosingPicture!=null)return;
        replacePicture=update;frozen=update?selectedPicture:null;
        long generation=++pictureRequest;
        bool completed=false;
        var request=pictures.ChoosePicture(use,use==PictureUse.Portrait?subject:"*",result=>{
            completed=true;
            if(generation!=pictureRequest||!open.HasValue){if(result.IsSuccess)result.Value.Dispose();return;}
            choosingPicture=null;
            if(!result.IsSuccess){message=result.Error.Message;frozen=null;replacePicture=false;}
            else
            {
                importing=result.Value;magnify=1;cropX=cropY=0;
                materialName=update?frozen!.Title:"我的"+PictureTitle(use);
                message=importing.Actions==0?"请核对裁切与名称，原始文件保持不变。":"已核对八类动作和立绘。";
            }
            views.Refresh(panel!);
        });
        if(!request.IsSuccess){message=request.Error.Message;frozen=null;replacePicture=false;}
        else if(completed||generation!=pictureRequest)request.Value.Dispose();
        else choosingPicture=request.Value;
    }
    private static string PictureTitle(PictureUse use)=>use switch{PictureUse.Frame=>"卡框",PictureUse.Paper=>"牌底",PictureUse.Portrait=>"形象",_=>"卡图"};
    private V MaterialWindow(bool skin)
    {
        void Return(){ReleaseMaterials();missingCache.Clear();visualPage="外观编辑";message="";}
        var result=pictures?.Pictures();
        var library=result?.IsSuccess==true?result.Value.Where(x=>skin?x.Use==PictureUse.Portrait&&x.Subject==subject:x.Use!=PictureUse.Portrait).ToArray():Array.Empty<PersonalPicture>();
        var uses=skin?new[]{PictureUse.Portrait}:new[]{PictureUse.Illustration,PictureUse.Frame,PictureUse.Paper};
        var results=GuiDirectory.Filter(library.Where(x=>pictureType==""||PictureTitle(x.Use)==pictureType),pictureQuery,x=>x.Title,x=>PictureTitle(x.Use));
        picturePage=Math.Min(picturePage,Math.Max(0,results.Length-1)/8);
        var shownFiles=results.Skip(picturePage*8).Take(8).ToArray();
        if(importing==null)selectedPicture=frozen??shownFiles.FirstOrDefault(x=>x.Id==selectedPicture?.Id)??shownFiles.FirstOrDefault();
        var shown=selectedPicture;
        var list=new List<V>{G.Section("Mine","本机素材    "+results.Length+" 项")};
        bool browsing=importing==null&&choosingPicture==null;
        if(browsing)
        {
            actions["FindPicture"]=text=>{pictureQuery=text??"";picturePage=0;};
            list.Add(G.Search("FindPicture",pictureQuery,"搜索素材名称",subjectGeneration));
            if(!skin)list.Add(selectors.Field("PictureType",pictureType==""?"全部类型":pictureType,
                ()=>uses.Select(PictureTitle).Prepend("").Select((x,i)=>Pick("PictureType/"+i,x==""?"全部类型":x,pictureType==x,()=>{pictureType=x;picturePage=0;})),language:language));
        }
        var available=new Dictionary<PictureUse,Dictionary<string,PresentationOption>>();
        V? Thumbnail(PersonalPicture file,string slot)
        {
            if(!file.Available)return null;
            var which=file.Use switch{PictureUse.Portrait=>S.RoleSkin,PictureUse.Illustration=>S.CardArtwork,_=>S.CardFrame};
            string key=file.Use==PictureUse.Paper?VisualScope.Paper(subject):subject;
            if(!available.TryGetValue(file.Use,out var options))
            {
                var state=media.GetPresentationChoices(open!.Value,which,key);
                available[file.Use]=options=new(StringComparer.Ordinal);
                if(state.IsSuccess)
                    foreach(var item in state.Value.Options.Where(o=>o.Available))options[item.Id]=item;
            }
            return options.TryGetValue(file.Id,out var choice)?new V(slot,new VisualPose(which,key,choice),file.Title):null;
        }
        foreach(var file in shownFiles)
        {
            bool chosen=file.Id==shown?.Id;
            var choice=Pick("Select/"+file.Id,PictureTitle(file.Use)+"   ·   "+file.Title+(file.Available?"":" · 待修复"),chosen,()=>selectedPicture=file,browsing);
            var image=Thumbnail(file,"Thumb/"+file.Id);
            list.Add(image==null?choice:H("Candidate/"+file.Id,chosen?"Picked":"Info",new[]{-1,-2},image,choice));
        }
        if(results.Length==0)list.Add(L("Empty",result?.IsSuccess!=true?"暂时无法读取个人素材":library.Length==0?"尚未导入个人素材。":"没有匹配的素材。"));
        if(browsing&&results.Length>8)
        {
            list.Add(GuiDirectory.Pages("FilePages",picturePage,results.Length,8));
            actions["FilePages/Prev"]=_=>picturePage--;
            actions["FilePages/Next"]=_=>picturePage++;
        }
        var details=new List<V>();
        var references=new List<string>();
        V preview=L("SelectHint",skin?"支持 PNG 立绘或完整动作包。":"选择 PNG，确认后加入个人素材。");
        if(shown!=null)
        {
            var which=shown.Use switch{PictureUse.Portrait=>S.RoleSkin,PictureUse.Illustration=>S.CardArtwork,_=>S.CardFrame};
            preview=Thumbnail(shown,"Original")??L("Missing","来源不可用，请重新定位。");
            var read=(media as IVisualPreferences)?.ReadOverrides(open!.Value,which);
            if(read?.IsSuccess==true)foreach(var pair in read.Value.Where(x=>x.Value==shown.Id))
            {
                var id=VisualScope.IsPaper(pair.Key)?pair.Key.Substring(7):pair.Key;
                bool back=VisualScope.IsBackArt(id);
                if(back)id=id.Substring(6);
                references.Add((back?"背面 · ":"")+(id is "*" or "all"?"个人通用规则":skin?RoleName(id):visualCards?.FirstOrDefault(x=>x.NativeId==id)?.Name??(VisualScope.IsRule(id)?"外观规则":"已保存的选择")));
            }
            if(removePicture)
                return Decision("移除个人素材",shown.Title+"    ·    影响 "+references.Count+" 处设置","保留个人选择记录，显示时回退。原始文件不会删除。",
                    L("Positions",string.Join("、",references.Take(5))),Button("Close","取消",()=>{removePicture=false;frozen=null;}),
                    Button("ConfirmRemove","确认移除",()=>{
                        var changed=pictures!.RemovePicture(shown);message=changed.IsSuccess?"已从个人目录移除。":changed.Error.Message;
                        if(changed.IsSuccess){removePicture=false;frozen=selectedPicture=null;}
                    },CanEdit));
        }
        if(importing is {} source)
        {
            preview=new V("CropPreview",source.Preview,"待导入原件");
            details.Add(G.Section("ImportTitle",replacePicture?"更新素材    ·    影响 "+references.Count+" 处设置":"导入个人素材"));
            actions["MaterialName"]=v=>materialName=v??"";
            details.Add(new V("MaterialName",ComponentKind.Input,materialName,accessibleName:"素材名称"));
            void Move(float zoom,float x,float y)
            {
                magnify=Math.Clamp(magnify+zoom,1,5);cropX=Math.Clamp(cropX+x,-1,1);cropY=Math.Clamp(cropY+y,-1,1);
                var crop=source.Crop(magnify,cropX,cropY);if(!crop.IsSuccess)message=crop.Error.Message;
            }
            details.Add(Row("Zoom",Button("CropOut","−",()=>Move(-.2f,0,0)),L("Ratio",magnify.ToString("0.0")+" 倍"),Button("CropIn","＋",()=>Move(.2f,0,0))));
            details.Add(Row("Crop",Button("Left","←",()=>Move(0,-.1f,0)),Button("Up","↑",()=>Move(0,0,.1f)),
                Button("Down","↓",()=>Move(0,0,-.1f)),Button("Right","→",()=>Move(0,.1f,0))));
            details.Add(Button("SaveMaterial","确认导入",()=>{
                if(string.IsNullOrWhiteSpace(materialName)){message="请先填写素材名称。";return;}
                var imported=source.Save(materialName.Trim(),replacePicture?frozen:null);
                if(!imported.IsSuccess){message=imported.Error.Message;return;}
                ReleaseMaterials();pictureType=pictureQuery="";subjectGeneration++;
                selectedPicture=imported.Value;
                var current=pictures?.Pictures();
                picturePage=current?.IsSuccess==true?Math.Max(0,Array.FindIndex(current.Value.Where(x=>skin?x.Use==PictureUse.Portrait&&x.Subject==subject:x.Use!=PictureUse.Portrait).ToArray(),x=>x.Id==selectedPicture.Id))/8:0;message="已保存个人素材，返回后可试用。";
            },CanEdit,true));
            details.Add(Button("CancelImport","取消导入",ReleaseMaterials));
        }
        else
        {
            details.Add(G.Section("ImportTitle","导入素材"));
            foreach(var use in uses)details.Add(Button("Import/"+use,skin?"选择立绘或动作包":"导入"+PictureTitle(use),()=>ChoosePicture(use,false),CanEdit&&pictures!=null&&choosingPicture==null));
            if(shown!=null)
            {
                details.Add(G.Section("Usage","使用位置    "+references.Count+" 处"));
                details.AddRange(references.Select((text,i)=>L("Use/"+i,text)));
                details.Add(Button("Update","更新或重新定位",()=>ChoosePicture(shown.Use,true),CanEdit&&choosingPicture==null));
                details.Add(Button("Delete","移除素材",()=>{frozen=shown;removePicture=true;},CanEdit&&choosingPicture==null));
            }
        }
        return G.Workspace("PictureLibrary",G.Toolbar("DocumentBar",L("WorkTitle",skin?"角色皮肤    /    个人素材":"卡牌视觉    /    个人素材"),Button("Back","返回编辑",Return)),
            H("Album","Line",new[]{-2,-4,-2},D("Library","Sheet",new[]{-1},G.List("Pictures",list)),
                D("Displayed","Stage",new[]{48,-1},G.Section("FileTitle",importing!=null?materialName:shown?.Title??"预览"),preview),
                D("Information","Sheet",new[]{-1},G.List("Details",details))),G.Toolbar("UsageHint",L("Notice",message.Length==0?"个人文件只在本机使用。":message)));
    }
}
