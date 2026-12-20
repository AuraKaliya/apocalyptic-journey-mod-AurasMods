using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Companions;

internal static partial class SpiritProgression
{
    private sealed partial class SpiritSchool
    {
        private sealed class Option
        {
            internal readonly string Title;
            internal readonly Action? Run;
            internal readonly bool On;
            internal readonly string? Who,Icon;
            internal Option(string title,Action? run,bool on=false,string? who=null,string? icon=null)
            {Title=title;Run=run;On=on;Who=who;Icon=icon;}
        }

        private void Choices(string title,string[] labels,int current,Action<int> choose)
            =>Pick(title,labels.Select((s,i)=>new Option(s,()=>{dialog=null;choose(i);},i==current)).ToArray());

        private void Confirm(string title,string text,string accept,Action apply,Action? back=null,bool danger=false)
            =>Pick(title,text:text,confirm:new Option(accept,()=>{dialog=null;apply();}),back:back,danger:danger);

        private void Pick(string title,IReadOnlyList<Option>? choices=null,string text="",string result="",Option? confirm=null,
            Option? extra=null,Option? second=null,Action? back=null,bool danger=false,bool editName=false,Option[]? targets=null,
            (string Who,string Title,string Note)? summary=null,Action<string>? editChanged=null)
        {
            int index=0;string token=Intent();
            dialogBack=back;
            dialog=()=>{
                const string root="Sheet/Pane/",area=root+"Area/",b=area+"Scroll/Viewport/Content/";
                panel.Text(root+"Title/Name",title);
                panel.Visible(root+"Input",editName);
                if(editName)
                {
                    panel.Field(root+"Input","PresetName",input,"输入预设名称",32);
                    fields.Add("PresetName",editChanged??(v=>input=v));
                }
                panel.Visible(b+"Summary",summary.HasValue);
                if(summary is {} head)
                {
                    Portrait(b+"Summary/Face",head.Who,106,100);
                    panel.Text(b+"Summary/Name",head.Title);panel.Text(b+"Summary/Note",head.Note,Green);
                }
                int Paragraph(string key,string value,int y,string hue)
                {
                    int height=value.Length==0?0:Lines(value,32)*35+20;
                    panel.Text(b+key,value,hue);panel.Rect(b+key,y:y,height:height);
                    return y+height;
                }
                int top=Paragraph("Message",text,summary.HasValue?147:0,Ivory);
                var options=choices??Array.Empty<Option>();
                if(options.Count>30)
                {
                    int total=(options.Count+26)/27;
                    var slice=options.Skip(index*27).Take(27).ToList();
                    slice.Add(new Option("上一页",index>0?()=>index--:null));
                    slice.Add(new Option((index+1)+" / "+total,null));
                    slice.Add(new Option("下一页",index+1<total?()=>index++:null));
                    options=slice;
                }
                for(int i=0;i<30;i++)
                {
                    string path=b+"Option"+i;
                    panel.Visible(path,i<options.Count);
                    if(i>=options.Count)continue;
                    var opt=options[i];Choose(path,opt.On);
                    panel.Rect(path,y:top+i/3*84);
                    bool art=opt.Who!=null||opt.Icon!=null;
                    if(opt.Icon!=null)panel.Resource(path+"/Icon",opt.Icon);else Portrait(path+"/Icon",opt.Who,58,58);
                    panel.Rect(path+"/Label",x:art?73:12,width:art?203:260);
                    panel.Text(path+"/Label",opt.Title,opt.On?Gold:opt.Run==null?Muted:Ivory);
                    Button(path,"Option"+i,opt.Title,opt.Run!,opt.Run!=null);
                }
                int y=top+84*((options.Count+2)/3)+12;
                panel.Visible(b+"Targets",targets!=null);
                if(targets!=null)
                {
                    panel.Rect(b+"Targets",y:y);
                    for(int i=0;i<4;i++)
                    {
                        string path=b+"Targets/Set"+i;
                        panel.Visible(path,i<targets.Length);if(i>=targets.Length)continue;
                        var opt=targets[i];Choose(path,opt.On);
                        if(opt.Icon!=null)panel.Resource(path+"/Art",opt.Icon);else panel.Image(path+"/Art","Glyph7");
                        panel.Text(path+"/Name",opt.Title);panel.Text(path+"/Status",opt.On?"已定轨":"选择定轨",opt.On?Gold:Muted);
                        Button(path,"Target"+i,opt.Title,opt.Run!,opt.Run!=null);
                    }
                    y+=248;
                }
                int bottom=Paragraph("Result",result,y,danger?Red:Muted)+12;
                int h=editName?428:493;
                int trim=options.Count==0&&targets==null?Math.Clamp(h-bottom-6,0,h-128):0;
                h-=trim;
                panel.Rect(root.TrimEnd('/'),y:94+trim/2,height:780-trim);panel.Rect(root+"Frame",height:780-trim);
                panel.Rect(root+"Bottom",y:642-trim);
                panel.Rect(area.TrimEnd('/'),y:editName?199:134,height:h);
                panel.Rect(area+"Scroll",height:h);panel.Rect(area+"ScrollBar",height:h);
                panel.Rect(b.TrimEnd('/'),height:bottom);panel.Visible(area+"ScrollBar",bottom>h);
                panel.Viewport(area+"Scroll",token+"/"+index);
                var buttons=new[]{new Option(back==null&&confirm!=null?"取消":"返回",back??HouseBack),extra,second,confirm};
                for(int i=0;i<buttons.Length;i++)
                {
                    string path=root+"Button"+i;
                    panel.Visible(path,buttons[i]!=null);if(buttons[i] is not {} opt)continue;
                    panel.Rect(path,y:666-trim);panel.Tint(path,i==3&&danger?"F38378":"FFFFFF");
                    ActionButton(path,new[]{"CancelSheet","Extra","SecondAction","Confirm"}[i],opt.Title,opt.Run!,opt.Run!=null);
                }
            };
        }
    }
}
