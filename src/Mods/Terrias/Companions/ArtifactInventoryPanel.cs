using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Companions;

internal sealed class ArtifactInventoryPanel
{
    private const int PageSize=10;
    private readonly SpiritArtifactWishes wishes;
    private readonly ICompanionEquipmentApi equipment;
    private readonly ICompanionDevelopmentApi development;
    private readonly string collection;
    private readonly HashSet<string> selected=new HashSet<string>(StringComparer.Ordinal);
    private readonly Dictionary<string,Action<string?>> actions=new Dictionary<string,Action<string?>>(StringComparer.Ordinal);
    private EquipmentBatch? quote;
    private string intent="",preset="",message="";
    private int page;
    internal bool Visible { get; private set; }
    internal ArtifactInventoryPanel(ICompanionEquipmentApi equipment,ICompanionDevelopmentApi development,string collection,SpiritArtifactWishes wishes)
    {this.equipment=equipment;this.development=development;this.collection=collection;this.wishes=wishes;}
    internal void Open(){Close();Visible=true;}
    internal void Close(){Visible=false;wishes.Close();page=0;quote=null;intent="";preset="";message="";selected.Clear();actions.Clear();}
    private static string NewIntent()=>Guid.NewGuid().ToString("N");
    private static string Material(string key)=>key=="Terrias/Essence"?"精粹":key;
    private void Result<T>(Result<T> r,string done){message=r.IsSuccess?done:r.Error.Message;}
    internal void Activate(ViewAction action)
    {if(actions.TryGetValue(action.Key,out var run))run(action.Value);else message="仓库已更新，请重新选择。";}
    internal ViewComponent Render(string? individual)
    {
        var rows=new List<ViewComponent>();actions.Clear();
        void Label(string text)=>rows.Add(new ViewComponent("Line"+rows.Count,ComponentKind.Text,text));
        void Button(string id,string text,Action run){rows.Add(new ViewComponent(id,ComponentKind.Button,text));actions[id]=_=>run();}
        if(wishes.Visible){wishes.Render(Label,Button);return new ViewComponent("Wishes",ComponentKind.Scroll,children:rows);}
        Button("Draws","圣遗物祈愿",()=>wishes.Open());
        var read=equipment.GetInventory(collection);
        if(!read.IsSuccess)Label(read.Error.Message);
        else
        {
            var vault=read.Value;var rules=development.GetRules(collection);
            var names=rules.IsSuccess?rules.Value.ToDictionary(r=>r.Id,r=>r.Rule.Name,StringComparer.Ordinal):new Dictionary<string,string>();
            string Name(CompanionEquipment piece)=>names.TryGetValue(piece.Rule,out var label)?label:piece.Rule;
            Label("圣遗物仓库　"+vault.Items.Count+" 件　精粹 "+(vault.Materials.TryGetValue("Terrias/Essence",out long balance)?balance:0));
            if(quote!=null)
            {
                foreach(var item in quote.Lines)
                {
                    var piece=vault.Items.FirstOrDefault(x=>x.Equipment.Id==item.EquipmentId);
                    string title=(piece==null?"原装备":Name(piece.Equipment))+" · "+item.EquipmentId.Substring(0,8);
                    Label(title+"　"+(item.BlockedReason??("返还 "+item.Amount+" "+Material(item.Material!))));
                }
                if(quote.CanDismantle)
                {
                    Label("此操作会永久移除所列实物。");
                    Button("Confirm","确认分解 "+quote.Lines.Count+" 件",()=>{
                        var result=equipment.Dismantle(quote!,intent);
                        if(!result.IsSuccess){message=result.Error.Message;return;}
                        var actual=result.Value;message="已分解 "+actual.Removed.Count+" 件　"+string.Join("、",actual.After.Select(p=>Material(p.Key)+" "+actual.Before[p.Key]+" → "+p.Value));
                        quote=null;selected.Clear();intent="";
                    });
                }
                else Label("这批选择中有受保护或无法分解的装备，所有装备都会保留。");
                Button("Cancel","返回仓库调整选择",()=>{quote=null;intent="";});
            }
            else
            {
                var present=vault.Items.Select(x=>x.Equipment.Id).ToHashSet(StringComparer.Ordinal);selected.IntersectWith(present);
                int last=Math.Max(0,(vault.Items.Count-1)/PageSize);page=Math.Min(page,last);
                foreach(var item in vault.Items.Skip(page*PageSize).Take(PageSize))
                {
                    var piece=item.Equipment;string key=piece.Id;
                    if(wishes.Piece(piece.Rule) is EquipmentDrawPiece art&&art.IconPath.Length>0)
                        rows.Add(new ViewComponent("Icon"+key,ComponentKind.Image,art.Name,resource:art.IconPath));
                    Button("Choose"+key,(selected.Contains(key)?"☑ ":"☐ ")+Name(piece)+"　"+item.Grade+"★　+"+piece.Level+"　"+key.Substring(0,8),
                        ()=>{if(!selected.Add(key))selected.Remove(key);});
                    SpiritArtifactWishes.ShowStats(item.Stats,Label);
                    if(piece.EquippedBy!=null)Label("穿戴个体　"+piece.EquippedBy.Substring(0,Math.Min(8,piece.EquippedBy.Length)));
                    if(item.Presets.Count>0)Label("受预设保护　"+string.Join("、",item.Presets));
                    if(item.UnavailableReason!=null)Label(item.UnavailableReason);
                    Button("Lock"+key,item.Locked?"解除锁定":"锁定装备",()=>Result(equipment.SetLocked(collection,key,piece.Revision,!item.Locked,NewIntent()),"已保存锁定状态。"));
                    if(item.NextUpgradeCost is int cost && item.Material!=null)
                        Button("Upgrade"+key,"强化　"+cost+" "+Material(item.Material),()=>Result(development.Enhance(collection,key,piece.Revision,NewIntent()),"已强化。"));
                }
                if(page>0)Button("Prev","上一页",()=>page--);
                if(page<last)Button("Next","下一页",()=>page++);
                Label("已选择 "+selected.Count+" 件");
                if(selected.Count>0)
                {
                    Button("Preview","预览整批分解",()=>{var preview=equipment.PreviewDismantle(collection,selected.ToArray());
                        if(preview.IsSuccess){quote=preview.Value;intent=NewIntent();message="";}else message=preview.Error.Message;});
                    Label("装备预设名");rows.Add(new ViewComponent("PresetName",ComponentKind.Input,preset));
                    actions["PresetName"]=v=>preset=(v??"").Trim();
                    if(preset.Length>0)Button("SavePreset","以所选装备保存预设 "+preset,()=>Result(equipment.SavePreset(collection,preset,vault.Revision,selected.ToArray(),NewIntent()),"已保存预设。"));
                    Button("Clear","清除选择",selected.Clear);
                }
                int n=0;
                foreach(var p in vault.Presets.OrderBy(p=>p.Key,StringComparer.Ordinal))
                {
                    string key=(n++).ToString();Button("Load"+key,p.Key+"　"+p.Value.Count+" 件",()=>{selected.Clear();selected.UnionWith(p.Value);preset=p.Key;});
                    if(individual!=null)Button("Apply"+key,"为当前精灵穿戴 "+p.Key,()=>Result(equipment.ApplyPreset(collection,p.Key,individual,vault.Revision,NewIntent()),"已按预设穿戴。"));
                    Button("Remove"+key,"移除预设 "+p.Key,()=>Result(equipment.SavePreset(collection,p.Key,vault.Revision,Array.Empty<string>(),NewIntent()),"已移除预设并释放其保护。"));
                }
            }
        }
        if(message.Length>0)Label(message);
        Button("Back","返回精灵整备",Close);
        return new ViewComponent("Vault",ComponentKind.Column,children:new[]{new ViewComponent("VaultRows",ComponentKind.Scroll,children:rows)});
    }
}
