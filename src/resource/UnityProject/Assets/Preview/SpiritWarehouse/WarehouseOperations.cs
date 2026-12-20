#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Gui.Preview
{
    public sealed partial class SpiritWarehousePreview
    {
        void Wearers(bool kit)
        {
            int owner=kit?-1:Owner(gearId);
            Sheet("选择穿戴者",kit?"装备预设　"+preset:LabelOf(gearId),
                Owned().Select(i=>new Option(NameOf(i)+"\n"+(i==owner?"正在穿戴":"Lv. "+data.spirits[i].level),
                    i==owner?null:()=>{if(kit)ApplyKit(i);else Transfer(i,false);},false,Face(i))).ToList());
        }
        string Difference(int id,int[] equipment)
        {
            var s=data.spirits[id];var before=Evaluate(s.equipment,s);var after=Evaluate(equipment,s);
            var changes=before.combat.Concat(before.origins).Zip(after.combat.Concat(after.origins),(a,b)=>(a,b))
                .Select((p,i)=>p.a==p.b?null:(i<5?Names[i]:Keys[i-5])+" "+Diff(p.a,p.b)).Where(s=>s!=null).ToArray();
            return changes.Length==0?"出战属性保持不变":string.Join("　",changes);
        }
        void Transfer(int id,bool swap)
        {
            var item=Item(gearId);int part=item.slot,owner=Owner(gearId);
            var after=data.spirits[id].equipment.ToArray();
            int old=after[part];after[part]=gearId;
            string text=NameOf(id)+"　"+Parts[part]+"位\n"+LabelOf(old)+" → "+LabelOf(gearId)+"\n"+Difference(id,after);
            int[] former=null;
            if(owner>=0)
            {
                former=data.spirits[owner].equipment.ToArray();former[part]=swap?old:-1;
                text+="\n\n"+NameOf(owner)+"　"+Parts[part]+"位\n"+LabelOf(gearId)+" → "+LabelOf(former[part])+"\n"+Difference(owner,former);
            }
            Sheet("穿戴预览",text,result:old>=0&&!swap?LabelOf(old)+" 将卸下并返还仓库。":"确认后下次出战生效。",
                extra:owner>=0&&old>=0?new Option(swap?"改为转移":"改为互换",()=>Transfer(id,!swap)):null,
                action:new Option(swap?"确认互换":owner<0?"确认穿戴":"确认转移",()=>{
                    if(owner>=0)data.spirits[owner].equipment=former;
                    data.spirits[id].equipment=after;Dismiss();Paint();
                }));
        }
        void Presets()
        {
            if(!kits.ContainsKey(preset))preset=kits.Keys.FirstOrDefault()??"";
            var list=kits.Keys.Select(k=>new Option(k,()=>{preset=k;Presets();},k==preset)).ToArray();
            void Edit(bool fresh)
            {
                Dismiss();batch=2;selected.Clear();
                if(fresh)preset="";else selected.UnionWith(kits[preset]);
                Paint();
            }
            bool known=kits.TryGetValue(preset,out var values);
            string summary=known?Describe(values):"尚未创建预设。每个部位至多选择一件圣遗物。";
            Sheet("装备预设","选择一套装备查看五个部位。",list,summary,known&&Owned().Any()?new Option("应用预设",()=>Wearers(true)):null,
                new Option("新建预设",()=>Edit(true)),known?new Option("编辑预设",()=>Edit(false)):null);
        }
        string Describe(IEnumerable<int> ids)
        {
            var items=ids.Select(Item).OrderBy(g=>g.slot).ToArray();
            return string.Join("\n",Enumerable.Range(0,5).Select(i=>Parts[i]+"位　"+LabelOf(items.FirstOrDefault(x=>x.slot==i)?.id??-1)));
        }
        void ApplyKit(int id)
        {
            var used=kits[preset];
            int conflict=used.FirstOrDefault(n=>Owner(n)>=0&&Owner(n)!=id);
            if(used.Any(n=>Owner(n)>=0&&Owner(n)!=id))
            {
                Sheet("暂时无法应用",LabelOf(conflict)+" 已由 "+NameOf(Owner(conflict))+" 穿戴，须先单独转移。");return;
            }
            var after=Enumerable.Repeat(-1,5).ToArray();foreach(int n in used)after[Item(n).slot]=n;
            Confirm("应用装备预设",NameOf(id)+" 将穿戴「"+preset+"」。未包含的部位会卸下。\n\n"+Describe(used)+"\n\n"+Difference(id,after),
                "确认应用",()=>{data.spirits[id].equipment=after;Paint();});
        }
        void ReviewBatch()
        {
            if(batch==2)
            {
                Sheet("保存装备预设","五个部位\n"+Describe(selected),input:preset,
                    extra:kits.ContainsKey(preset)?new Option("删除预设",()=>Confirm("删除预设","删除「"+preset+"」会解除对这些装备的预设保护。","确认删除",()=>{
                        kits.Remove(preset);batch=0;selected.Clear();Paint();
                    },true)):null,
                    action:new Option("确认名称",()=>{
                        string name=prompt.text.Trim();
                        if(name.Length==0){prompt.ActivateInputField();return;}
                        Confirm(kits.ContainsKey(name)?"覆盖预设":"保存预设",name+"　"+selected.Count+" 件\n"+Describe(selected),"确认保存",()=>{
                            kits[name]=selected.ToArray();preset=name;selected.Clear();batch=0;Paint();
                        });
                    }));return;
            }
            int Refund(int id)
            {
                var item=Item(id);
                return new[]{0,1,3,8}[item.grade]+(item.level-1)*item.level*5*7/10;
            }
            bool blocked=selected.Any(i=>Protection(i).Length!=0);
            string items=string.Join("\n",selected.Select(i=>LabelOf(i)+"　　 "+(Protection(i).Length==0?"精粹 +"+Refund(i):Protection(i))));
            if(blocked){Sheet("有受保护的装备",items,result:"整批保留。请取消选择受保护的装备后再试。");return;}
            int total=selected.Sum(Refund);
            Sheet("确认分解",items,result:"将永久移除以上 "+selected.Count+" 件圣遗物，返还 "+total+" 精粹。",danger:true,
                action:new Option("确认分解",()=>{
                    essence+=total;data.gear=data.gear.Where(g=>!selected.Contains(g.id)).ToArray();
                    batch=0;selected.Clear();Dismiss();Paint();
                }));
        }
        // Deterministic example rewards for the editor. No account, transaction or production draw services.
        void Wishes()
        {
            var pool=demo.banners[banner];int aim=goals[banner];
            var entries=demo.banners.Select((p,i)=>new Option(p.name,()=>{banner=i;Wishes();},banner==i)).ToList();
            var targets=pool.sets.Select((s,i)=>new Option(data.sets[s].name,
                aim==i?null:()=>Confirm("更改定轨","改为「"+data.sets[s].name+"」。清除定轨保证，保留三星保底进度。","确认更改",()=>{
                    goals[banner]=i;Wishes();
                }),i==aim,Relic(ItemByPart(s,0)))).ToArray();
            bool ready=truth>=160&&data.gear.Length<=990;
            Sheet("圣遗物祈愿","祈愿池与定轨套装　　　　　　　　　　持有真理  "+truth,entries,
                "距三星保底最多 "+(30-draws[banner])+" 抽。每件有 50% 概率命中定轨套装。\n每次获得 10 件圣遗物，至少有 1 件为二星或以上。",
                new Option(ready?"十次 · 160 真理":truth<160?"真理不足":"仓库空间不足",
                !ready?null:ReviewWish),targets:targets);
        }
        void ReviewWish()
        {
            var pool=demo.banners[banner];
            int target=pool.sets[goals[banner]];
            Sheet("确认祈愿","消耗 160 真理　　　持有真理　"+truth+" → "+(truth-160),
                summary:(Relic(ItemByPart(target,0)),pool.name+"　·　定轨「"+data.sets[target].name+"」","获得 10 件圣遗物，至少 1 件为二星或以上"),
                action:new Option("确认祈愿",()=>{
                    if(truth<160||data.gear.Length>990||WishVisible)return;
                    Dismiss();
                    PresentWish(GrantExampleBatch());
                }));
        }
        // Fixed examples for the editor. Presentation, skipping and closing never grant items.
        List<Gear> GrantExampleBatch()
        {
            truth-=160;
            var result=new List<Gear>();var pool=demo.banners[banner];int goal=goals[banner];
            for(int i=0;i<10;i++)
            {
                int set=pool.sets[i%2==0||i==7?goal:(goal+1+i%3)%4],part=(i*3+banner)%5;
                int grade=++draws[banner]>=30||i==7?3:i==3||i==6?2:1;
                if(grade==3)draws[banner]=0;
                var a=ItemByPart(set,part);
                result.Add(new Gear{id=serial++,name=a.name,art=a.art,slot=part,set=set,grade=grade,level=1,
                    rolls=part==0?new[]{4,4*grade+6}:new[]{(part+i)%4,grade+1}});
            }
            data.gear=data.gear.Concat(result).ToArray();
            gearFilter=gearPart=0;gearSearch="";gearFind.SetTextWithoutNotify("");
            gearId=result[0].id;Paint();
            return result;
        }
    }
}
#endif
