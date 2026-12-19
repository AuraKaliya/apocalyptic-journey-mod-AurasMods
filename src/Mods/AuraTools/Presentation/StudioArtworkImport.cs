using System;
using System.Collections.Generic;
using Aura.Core.Api.Workshop;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private ArtworkFit fit;
    private int cropSize;
    private PixelArt? cropSample;
    private byte[]? cropRaw;
    private int rawWidth,rawHeight,previewWidth,previewHeight;

    private Result<Unit> ChooseArtwork()
    {
        if(imageFiles==null||choosing!=null)return Message("图片选择器暂不可用。");
        var work=draft!;
        long request=++imageRequest;
        bool completed=false;
        Result<Unit>? immediate=null;
        Result<Unit> Loaded(Result<IWorkshopReferenceImage> loaded)
        {
            bool current=request==imageRequest;
            if(current)choosing=null;
            if(!current||!visible||page!=Page.Art||draft!=work||ArtPrompt||
                !scopes.HasLocalPlayer||!author.Equals(scopes.LocalPlayer))
            {
                if(loaded.IsSuccess)loaded.Value.Dispose();
                if(current&&visible&&page==Page.Art&&scopes.HasLocalPlayer&&author.Equals(scopes.LocalPlayer))
                    return Message("作品已更新，请重新选择图片。");
                return Result<Unit>.Success(Unit.Value);
            }
            if(!loaded.IsSuccess)return Fault(loaded.Error);
            if(loaded.Value is not IWorkshopCropSource source||source.SourceWidth<1||source.SourceHeight<1)
            {
                loaded.Value.Dispose();
                return Message("无法预览原图，请重新选择。");
            }
            rawWidth=source.SourceWidth;rawHeight=source.SourceHeight;
            double ratio=Math.Min(1,256.0/Math.Max(rawWidth,rawHeight));
            previewWidth=Math.Max(1,(int)Math.Round(rawWidth*ratio));
            previewHeight=Math.Max(1,(int)Math.Round(rawHeight*ratio));
            var raw=source.Preview(previewWidth,previewHeight);
            if(!raw.IsSuccess||raw.Value.Length!=previewWidth*previewHeight*4)
            {
                source.Dispose();
                return raw.IsSuccess?Message("原图数据不完整。"):Fault(raw.Error);
            }
            cropRaw=raw.Value;reference=source;
            cropSize=work.Content.Art?.Width==128?128:64;
            fit=ArtworkFit.Cover;scale=100;offsetX=offsetY=0;
            return RefreshCrop();
        }
        // Some providers resolve the picker before returning its ticket.
        var result=imageFiles.ChooseReference(work,loaded=>{completed=true;immediate=Loaded(loaded);});
        if(!result.IsSuccess)return Fault(result.Error);
        if(completed){result.Value.Dispose();return immediate!;}
        choosing=result.Value;
        return Message("请选择 PNG 或 JPEG 图片。");
    }

    private Result<Unit> RefreshCrop()
    {
        int Bound(int length)=>(int)Math.Ceiling(Math.Max(0,(cropSize*(double)length/Math.Min(rawWidth,rawHeight)*scale/100-cropSize)/2));
        int x=Bound(rawWidth),y=Bound(rawHeight);
        offsetX=Math.Clamp(offsetX,-x,x);offsetY=Math.Clamp(offsetY,-y,y);
        var converted=reference!.ConvertArt(cropSize,fit,scale,offsetX,offsetY);
        cropSample=converted.IsSuccess?converted.Value:null;
        return converted.IsSuccess?Message(fit==ArtworkFit.Cover?"拖动图片调整取景，滚轮缩放。":"应用后可继续绘制。"):Fault(converted.Error);
    }

    private ViewComponent CropBoard()
    {
        var mask=fit==ArtworkFit.Cover?new PixelCrop(rawWidth,rawHeight,cropSize,scale,offsetX,offsetY):null;
        var raw=new ViewComponent("CropFrame",new PixelCanvas(previewWidth,previewHeight,cropRaw!,0,PixelCanvasGesture.Move,null,mask),
            enabled:mask!=null,accessibleName:"图片裁剪范围");
        var zoom=GuiControls.Toolbar("Zoom",Command("ZoomOut","−",mask!=null&&scale>100),Label("Scale",scale+"%"),
            Command("ZoomIn","＋",mask!=null&&scale<800),Command("CenterCrop","重置位置",mask!=null));
        var source=Column("CropSource",GuiControls.Section("CropTitle","裁剪范围　"+rawWidth+" × "+rawHeight),raw,zoom);
        var settings=Column("CropSettings",GuiControls.Section("ResultTitle","转换结果"),
            cropSample==null?Label("InvalidCrop","无法转换图片"):ShowPixels("CropResult",cropSample,"卡面转换结果"),
            GuiControls.Segments("Dimensions",GuiControls.Choice("Crop64","64 × 64",cropSize==64),
                GuiControls.Choice("Crop128","128 × 128",cropSize==128)),
            GuiControls.Segments("Fit",GuiControls.Choice("Contain","完整",fit==ArtworkFit.Contain),
                GuiControls.Choice("Cover","裁剪",fit==ArtworkFit.Cover),GuiControls.Choice("Stretch","拉伸",fit==ArtworkFit.Stretch)),
            GuiControls.TableRow("CropActions",Button("CancelCrop","取消"),GuiControls.Primary("ApplyCrop","应用到卡面",cropSample!=null)));
        return Column("CropEditor",ArtTabs(false),GuiControls.Studio("CropBoard",null,source,settings));
    }

    private Result<Unit> CropCommand(string key,string value)
    {
        if(key=="CropFrame"&&value is "@ZoomIn" or "@ZoomOut")key=value.Substring(1);
        switch(key)
        {
            case "Close":case "CancelCrop":
                reference?.Dispose();reference=null;offsetX=offsetY=0;scale=100;ResetPaintingPrompt();
                return Message("");
            case "ApplyCrop":
                return cropSample==null?Message("卡面尚未完成转换。"):ReplaceDrawing(cropSample);
            case "Crop64":case "Crop128":
                int next=key=="Crop64"?64:128;
                offsetX=(int)Math.Round((double)offsetX*next/cropSize);
                offsetY=(int)Math.Round((double)offsetY*next/cropSize);
                cropSize=next;
                break;
            case "Contain":case "Stretch":case "Cover":case "CenterCrop":
                if(key!="CenterCrop")fit=Enum.Parse<ArtworkFit>(key);
                scale=100;offsetX=offsetY=0;break;
            case "ZoomIn":case "ZoomOut":
                int zoom=Math.Clamp(scale+(key=="ZoomIn"?15:-15),100,800);
                offsetX=(int)Math.Round((double)offsetX*zoom/scale);
                offsetY=(int)Math.Round((double)offsetY*zoom/scale);
                scale=zoom;break;
            case "CropFrame" when fit==ArtworkFit.Cover:
                var parts=value.Split(',');
                if(parts.Length==2&&int.TryParse(parts[0],out int dx)&&int.TryParse(parts[1],out int dy))
                {
                    offsetX=(int)Math.Clamp((long)offsetX+dx,-4194304,4194304);
                    offsetY=(int)Math.Clamp((long)offsetY+dy,-4194304,4194304);
                }
                break;
            default:return Refresh();
        }
        return RefreshCrop();
    }
}
