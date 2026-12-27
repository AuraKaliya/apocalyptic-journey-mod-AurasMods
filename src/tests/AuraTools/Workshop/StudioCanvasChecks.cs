using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;

namespace Aura.Content.Tests;

// These works are only private examples for the component gallery. The actual template list
// is exercised independently through the same panel's welcome page and library.
internal static class StudioCanvasChecks
{
    internal static void Seed(IWorkshopApi api,string sample,StudioPreviewMedia media)
    {
        var draft=api.OpenDraft(WorkKind.Card,sample,true).Value;
        var card=draft.Content;
        card.Nodes.Clear();
        card.Art=new PixelArt {Width=64,Height=64,Frames={new PixelFrame{Rgba=new byte[64*64*4]}}};
        var graph=card.Blueprint=new WorkBlueprint();
        void Add(string id,string type,int x,int y,int? amount=null)
        {
            var n=((IWorkshopBlueprintApi)api).CreateNode(type,id).Value;
            n.X=x;n.Y=y;
            if(amount.HasValue)n.Numbers["a"]=new WorkOperand {Filled=true,Value=amount.Value};
            graph.Nodes.Add(n);
        }
        WorkEdge Link(string from,string to,string output="next",string input="in")
        {
            var edge=new WorkEdge{From=from,To=to,Output=output,Input=input};
            graph.Edges.Add(edge);
            return edge;
        }
        switch(sample)
        {
            case "CardStudioProperties":
            case "CardStudioCompare":
            case "CardStudioTriggers":
            case "CardStudioPainting":
            case "CardStudioAliases":
            case "CardStudioGallery":
            case "CardStudioCrop":
            case "CardStudioPreview":
            case "CardStudioProof":
            case "CardStudioResize":
            case "CardStudioTarget":
            case "CardStudioLongTitle":
            case "CardStudioTransparent":
                card.Name=sample=="CardStudioLongTitle"?"破晓之前的最后一道晨光壁垒":"护盾后攻击";
                card.Cost=1;card.Rarity=2;card.Burnout=true;graph.Targeted=true;
                card.Note="盾上余光未散，剑锋已至。";
                if(sample!="CardStudioTransparent")card.Art=media.Shield(sample=="CardStudioResize"?128:64);
                bool multi=sample is "CardStudioTriggers" or "CardStudioPreview" or "CardStudioProof" or "CardStudioTransparent";
                if(multi)
                {
                    Add("draw","entry.Draw",0,0);Add("onDraw","effect.Shield",345,0,2);
                    Link("draw","onDraw");
                }
                Add("use","entry.Use",0,274);Add("shield","effect.Shield",345,274,5);
                Add("damage","effect.Damage",740,274,sample=="CardStudioCompare"?6:11);
                Link("use","shield");Link("shield","damage");
                if(multi)
                {
                    Add("discard","entry.Discard",0,548);Add("add","effect.Draw",345,548,1);
                    Link("discard","add");
                }
                break;
            case "CardStudio":
                card.Name="星盾反击";
                Add("use","entry.Use",0,0);
                Add("shield","effect.Shield",345,0,5);
                Add("damage","effect.Damage",748,0,6);
                Add("read","value.Read.Shield",345,284);
                Link("use","shield");Link("shield","damage");Link("read","damage","result","value");
                break;
            case "CardStudioStatuses":case "CardStudioReplacement":case "CardStudioRebind":
                card.Name="焰痕";graph.Targeted=true;
                Add("use","entry.Use",0,0);Add("branch","effect.AddBuff",365,0,2);Link("use","branch");
                graph.Nodes.Last().StatusId=sample=="CardStudioRebind"?"sampleBuffPage100":"sampleBuff0";
                card.OriginalReferences.Add(new OriginalWorkReference{Kind="PublishedStatus",Id=graph.Nodes.Last().StatusId,Name="火痕",OwnerName="旅途旧章",ObservedVersion=new string('a',64)});
                break;
            case "CardStudioSnapshot":
            case "CardStudioPracticeStatuses":case "CardStudioStatusPaging":
            case "CardStudioScene":case "CardStudioTrace":case "CardStudioStep":case "CardStudioCompact":
            case "CardStudioReferences":case "CardStudioCapacity":
            case "CardStudioBranches":
            case "CardStudioIssues":
            case "CardStudioTrial":
                card.Name="余晖";
                Add("use","entry.Use",374,0);
                Add("branch","node.If",744,0);
                Add("strong","effect.Damage",1130,0,12);
                Add("weak","effect.Damage",1130,275,6);
                Add("read","value.Read.HealthPercent",0,278);
                Add("test","value.Less",374,278);
                graph.Nodes.Last().Numbers["b"]=new WorkOperand {Filled=true,Value=.5,Ratio=true,Percent=true};
                Add("shield","effect.Shield",1130,555,3);
                Link("use","branch");
                Link("read","test","result","a");
                if(sample!="CardStudioIssues")Link("test","branch","result","condition");
                Link("branch","strong","then");Link("branch","weak","else");
                Link("branch","shield").Waypoints.Add(new WorkWaypoint {X=1068,Y=617});
                break;
            case "CardStudioRandom":case "CardStudioEmpty":
                card.Name="追星";graph.Targeted=false;
                Add("use","entry.Use",0,0);Add("branch","node.PickEnemy",360,0);
                Add("hit","effect.Damage",765,0,6);Add("safe","effect.Shield",765,298,3);
                Link("use","branch");Link("branch","hit","then");Link("branch","hit","result","object");Link("branch","safe","else");
                break;
            case "CardStudioChoice":case "CardStudioPartial":case "CardStudioCombo":
                card.Name="星尘交换";graph.Targeted=false;
                Add("use","entry.Use",0,0);Add("shield","effect.Shield",355,0,5);Link("use","shield");
                Add("branch",sample=="CardStudioPartial"?"effect.Draw":"effect.Discard",725,0,1);Link("shield","branch");
                if(sample!="CardStudioPartial")
                {
                    var names=new[]{"月下蝶","赤焰回响","破晓斩"};
                    var art=new[]{"gold_butterfly","burning_crown_oath","radiant_flame_slash"};
                    for(int index=0;index<names.Length;index++)
                    {
                        var copy=api.OpenDraft(WorkKind.Card,"spare"+index,true).Value;
                        copy.Content.Name=names[index];copy.Content.Nodes.Clear();copy.Content.Art=media.Illustration(art[index]);
                        copy.Content.Cost=index==0?0:1;copy.Content.Burnout=index!=2;
                        var action=((IWorkshopBlueprintApi)api).CreateNode(index==0?"effect.Draw":"effect.Damage","hit").Value;
                        action.Numbers["a"]=new WorkOperand{Filled=true,Value=index==0?2:index==1?5:7};action.X=355;
                        copy.Content.Blueprint=new WorkBlueprint{Targeted=index>0,Nodes={graph.Nodes[0],action},Edges={new WorkEdge{From="use",To="hit"}}};
                        _=api.SaveDraft(copy).Value;
                    }
                }
                break;
            case "CardStudioMulti":
            case "CardStudioFolded":
            case "CardStudioExpanded":
                card.Name="流星连击";
                Add("use","entry.Use",0,0);
                Add("repeat","node.Repeat",382,0,3);
                Add("attack","effect.Damage",780,0,2);
                Add("shield","effect.Shield",780,334,4);
                graph.Nodes[1].Group=graph.Nodes[2].Group="burst";
                graph.Groups.Add(new WorkBlueprintGroup {Id="burst",Name="流星连击",Collapsed=sample=="CardStudioFolded",
                    Exposed={new WorkGroupParameter{NodeId="repeat",PortId="value"},
                        new WorkGroupParameter{NodeId="attack",PortId="value"},new WorkGroupParameter{NodeId="attack",PortId="object"}}});
                Link("use","repeat");Link("repeat","attack","body");Link("repeat","shield");
                break;
            case "CardStudioOverview":
                card.Name="星流回响";
                Add("draw","entry.Draw",0,0);Add("energy","effect.Energy",370,0,1);
                Add("use","entry.Use",0,274);Add("repeat","node.Repeat",370,274,3);Add("attack","effect.Damage",752,274,2);
                Add("discard","entry.Discard",0,555);Add("shield","effect.Shield",370,555,4);
                Link("draw","energy");Link("use","repeat");Link("repeat","attack","body");Link("discard","shield");
                break;
            default:
                const string prefix="CardStudioVolume";
                if(!sample.StartsWith(prefix,StringComparison.Ordinal)||!int.TryParse(sample.Substring(prefix.Length),out int size)||
                    size is not (10 or 50 or 128 or 256))throw new ArgumentOutOfRangeException(nameof(sample),sample,"Unknown blueprint example.");
                card.Name="画布性能样例";graph.Targeted=false;card.Art=media.Shield(128);
                Add("use","entry.Use",0,0);
                for(int n=1;n<size;n++)
                {
                    bool action=n<128;
                    Add("item"+n,action?"effect.Shield":"node.Note",n%16*365,n/16*284,action?1:null);
                    if(action)Link(n==1?"use":"item"+(n-1),"item"+n);
                    else graph.Nodes.Last().Label="注释 "+n;
                }
                break;
        }
        if(sample=="CardStudioStatusPaging")
        {
            Add("orphan","effect.Shield",1200,780,1);
            var inspection=((IWorkshopTrialApi)api).InspectBlueprint(draft).Value;
            if(!inspection.Warnings.Any(w=>w.Kind==WorkDiagnosticKind.UnusedNode&&w.Path=="blueprint.orphan"))
                throw new InvalidDataException("Disconnected node lacks a typed removal action.");
            graph.Nodes.RemoveAt(graph.Nodes.Count-1);
        }
        var issues=api.ValidateDraft(draft).Value;
        if(sample=="CardStudioReplacement"&&!issues.Any(i=>i.Kind==WorkDiagnosticKind.StatusSourceChanged))
            throw new InvalidDataException("A changed source needs an explicit replacement diagnosis.");
        if((issues.Count==0)==(sample is "CardStudioIssues" or "CardStudioStatuses" or "CardStudioReplacement" or "CardStudioRebind"))
            throw new InvalidDataException(sample+" / "+string.Join(", ",issues.Select(i=>i.Message)));
        _=((IWorkshopEditHistoryApi)api).OpenEditor(draft).Value;
    }

    // Exercise ViewHost's ordinary Diagram input path. Only Core can manufacture gestures.
    private static void Gesture(StudioPreviewSession session,DiagramGestureKind kind,string node="",string port="",
        string end="",string input="",string? text=null,double x=0,double y=0,double endX=0,double endY=0,double factor=1)
    {
        var gesture=Activator.CreateInstance(typeof(DiagramGesture),BindingFlags.Instance|BindingFlags.NonPublic,null,
            new object?[]{kind,node,port,end,input,x,y,endX,endY,factor,false,text},null);
        session.Send("Diagram",null,gesture);
    }

    internal static void Select(StudioPreviewSession session,string sample)
    {
        switch(sample)
        {
            case "CardStudioProperties":case "CardStudioTriggers":case "CardStudioLongTitle":
                session.Send("Card");return;
            case "CardStudioTarget":session.Send("Card");session.Send("NoAim");return;
            case "CardStudioCompare":
                session.Send("Card");session.Send("CustomCopy");
                session.Send("Description","获得 5 点护盾，随后对目标造成 6 点普通伤害。");
                session.Send("Graph");Gesture(session,DiagramGestureKind.Select,"damage");
                session.Send("B/Number/a","11");session.Send("Card");
                return;
            case "CardStudioPainting":session.Send("Art");session.Send("Swatches","10");return;
            case "CardStudioResize":session.Send("Art");session.Send("Size64");return;
            case "CardStudioGallery":
                session.Send("Art");session.Send("GameArt");session.Send("ArtPick/Terrias_terrias_morning_light_bulwark");return;
            case "CardStudioAliases":
                session.Send("Art");session.Send("GameArt");session.Send("ArtPick/void_study");return;
            case "CardStudioCrop":
                session.Send("Art");session.Send("ImportImage");session.Send("Crop128");session.Send("ZoomIn");return;
            case "CardStudioPreview":session.Send("Preview");return;
            case "CardStudioProof":case "CardStudioTransparent":session.Send("Craft");return;
        }
        if(sample.StartsWith("CardStudioVolume",StringComparison.Ordinal)){session.Send("D/Fit");return;}
        string node=sample switch
        {
            "CardStudio"=>"damage","CardStudioFolded"=>"group:burst","CardStudioExpanded"=>"repeat",
            "CardStudioOverview"=>"attack","CardStudioMulti"=>"repeat","CardStudioReferences"=>"read",_=>"branch"
        };
        Gesture(session,DiagramGestureKind.Select,node);
        session.Send("D/Fit");
        if(sample=="CardStudioIssues")session.Send("Validate");
        if(StudioTrialChecks.Samples.Contains(sample.Substring("CardStudio".Length)))
        {
            StudioTrialChecks.Select(session,sample);return;
        }
        if(sample=="CardStudioTrial")
        {
            session.Send("Practice");session.Send("SampleEnemy");session.Send("PreviewExample");
        }
    }

    private static void InsertCombination(StudioPreviewSession session,Action<bool,string> check)
    {
        ViewDiagram Graph()=>(ViewDiagram)session.Diagram()!;
        var original=Graph();
        bool KeepsOriginal()=>Graph().Nodes.Count(n=>n.Style=="entry")==1&&
            original.Nodes.All(old=>Graph().Nodes.Any(n=>n.Id==old.Id&&n.TypeId==old.TypeId&&n.X==old.X&&n.Y==old.Y))&&
            original.Links.All(old=>Graph().Links.Any(l=>(l.From,l.Output,l.To,l.Input)==(old.From,old.Output,old.To,old.Input)));
        const string item="B/Extra/Combination/2";
        session.Send("B/Category/Combinations");
        const string prefix="B/Extra/Combination/";
        var recipes=new[]{2,3,4,5,6,7,9,11,12};
        check(session.Current.Components.Keys.Count(k=>k.StartsWith(prefix,StringComparison.Ordinal))==recipes.Length&&
            recipes.All(i=>session.Current.Components.ContainsKey(prefix+i)),"常用组合没有完整列出九个预设。");
        foreach(int preset in recipes)
        {
            string key=prefix+preset;
            string name=session.Current.Components[key].Text;
            void Verify(bool valid,string message)=>check(valid,"常用组合「"+name+"」"+message);
            session.Send(key);
            Verify(KeepsOriginal()&&Graph().Nodes.Count==original.Nodes.Count+1&&Graph().Links.Count==original.Links.Count&&
                Graph().Nodes.Count(n=>n.Folded&&n.Title==name)==1,"没有作为独立的折叠组合插入。");
            var folded=Graph().Nodes.Single(n=>n.Folded);
            Gesture(session,DiagramGestureKind.OpenNode,folded.Id);
            var parts=Graph().Nodes.Where(n=>n.Group==folded.Group).ToArray();
            var ids=parts.Select(n=>n.Id).ToHashSet(StringComparer.Ordinal);
            var wires=Graph().Links.Where(l=>ids.Contains(l.From)&&ids.Contains(l.To)).ToArray();
            Verify(KeepsOriginal()&&parts.Length>=2&&Graph().Nodes.Count==original.Nodes.Count+parts.Length&&
                Graph().Links.Count==original.Links.Count+wires.Length&&parts.All(n=>wires.Any(l=>l.From==n.Id||l.To==n.Id)),
                "展开后存在孤立节点、遗漏入口过滤或改动了原作连线。");
            if(preset==12)
            {
                bool Linked(string source,string output,string targetType,string input)=>wires.Any(l=>
                    parts.Any(n=>n.Id==l.From&&n.TypeId==source)&&parts.Any(n=>n.Id==l.To&&n.TypeId==targetType)&&
                    l.Output==output&&l.Input==input);
                Verify(Linked("object.Friends","result","node.PickFromSet","object")&&
                    Linked("node.PickFromSet","then","effect.Shield","in")&&
                    Linked("node.PickFromSet","result","effect.Shield","object"),"友方集合、随机选择、给予护盾的执行线或对象线不完整。");
            }
            var amount=parts.SelectMany(n=>n.Fields.Where(f=>f.Kind=="number"&&f.Id=="value").Select(f=>(Node:n.Id,Field:f))).ToArray();
            Verify(amount.Length>0,"没有可编辑的固定值。");
            var target=amount[0];
            string Value()=>Graph().Nodes.Single(n=>n.Id==target.Node).Fields.Single(f=>f.Id==target.Field.Id).Value;
            Gesture(session,DiagramGestureKind.EditField,target.Node,target.Field.Id,text:"13");
            Verify(KeepsOriginal()&&Value()=="13"&&Value()!=target.Field.Value,"修改参数没有写回组合内部节点。");
            Gesture(session,DiagramGestureKind.Undo);
            Verify(KeepsOriginal()&&Value()==target.Field.Value,"撤销参数未还原原始值。");
            Gesture(session,DiagramGestureKind.Undo);
            Verify(KeepsOriginal()&&Graph().Nodes.Any(n=>n.Id==folded.Id&&n.Folded),"撤销展开没有恢复折叠组合。");
            Gesture(session,DiagramGestureKind.Undo);
            Verify(KeepsOriginal()&&Graph().Nodes.Count==original.Nodes.Count&&Graph().Links.Count==original.Links.Count,
                "撤销插入没有准确恢复原稿。");
        }
        Console.WriteLine("Workshop gallery checked insertion, wiring, editing and undo for all nine built-in combinations.");
        check(session.Current.Components[item].Text=="护盾后攻击","常用组合中没有护盾后攻击。");
        session.Send("B/Filter","护盾后攻击");
        check(session.Current.Components.ContainsKey(item)&&!session.Current.Components.ContainsKey("B/Add/effect.Damage"),
            "按组合名搜索没有筛选到正确的片段。");
        session.Send(item);
        bool Folded()=>KeepsOriginal()&&Graph().Links.Count==original.Links.Count&&Graph().Nodes.Count==original.Nodes.Count+1&&
            Graph().Nodes.Count(n=>n.Folded&&n.Title=="护盾后攻击"&&n.Group.Length>0)==1;
        check(Folded(),"插入的组合应默认折叠、独立待连，并保留作品原有入口和连线。");
        Gesture(session,DiagramGestureKind.Undo);
        check(KeepsOriginal()&&Graph().Nodes.Count==original.Nodes.Count&&Graph().Links.Count==original.Links.Count,
            "撤销一次没有移除整份常用组合。");
        Gesture(session,DiagramGestureKind.Redo);
        check(Folded(),"重做没有还原独立的折叠组合。");
        var group=Graph().Nodes.Single(n=>n.Folded);
        Gesture(session,DiagramGestureKind.OpenNode,group.Id);
        var members=Graph().Nodes.Where(n=>n.Group==group.Group).ToArray();
        check(KeepsOriginal()&&Graph().Nodes.Count==original.Nodes.Count+2&&members.Length==2&&
            members.Any(n=>n.TypeId=="effect.Shield")&&members.Any(n=>n.TypeId=="effect.Damage")&&
            Graph().Links.Count==original.Links.Count+1&&Graph().Links.Any(l=>l.Output=="next"&&l.Input=="in"&&
                l.From==members.Single(n=>n.TypeId=="effect.Shield").Id&&l.To==members.Single(n=>n.TypeId=="effect.Damage").Id),
            "展开后应仅新增护盾和伤害两个节点，并保留护盾到伤害的内部执行线。");
        Gesture(session,DiagramGestureKind.Fold,group.Id);
        check(Folded(),"重新折叠组合改变了原稿。");
    }

    private static void MeasureCanvas(string root,Assembly runtime)
    {
        foreach(int size in new[]{10,50,128,256})
        {
            string sample="CardStudioVolume"+size;
            var timer=System.Diagnostics.Stopwatch.StartNew();
            using var session=new StudioPreviewSession(runtime,Path.GetFullPath(Path.Combine(root,"volume",sample)),sample);
            timer.Stop();var first=timer.Elapsed.TotalMilliseconds;
            void Measure(string action,int count,Action<int> operation)
            {
                double peak=0,total=0;
                long bytes=GC.GetAllocatedBytesForCurrentThread();int gc=GC.CollectionCount(0);
                for(int i=0;i<count;i++)
                {
                    timer.Restart();operation(i);timer.Stop();
                    var elapsed=timer.Elapsed.TotalMilliseconds;peak=Math.Max(peak,elapsed);total+=elapsed;
                }
                long allocated=GC.GetAllocatedBytesForCurrentThread()-bytes;
                Console.WriteLine(FormattableString.Invariant($"STUDIO_BENCH {action} n={size} runs={count} open_ms={first:F2} avg_ms={total/count:F3} max_ms={peak:F3} B_per_run={allocated/count} gc0={GC.CollectionCount(0)-gc}"));
            }
            var layout=((ViewDiagram)session.Diagram()!).Nodes;
            Measure("pan",40,i=>Gesture(session,DiagramGestureKind.Pan,endX:i%2==0?7:-7,endY:1));
            if(!ReferenceEquals(layout,((ViewDiagram)session.Diagram()!).Nodes))throw new InvalidDataException("Pan recreated unchanged nodes");
            Measure("move",8,i=>Gesture(session,DiagramGestureKind.Move,"item1",endX:i%2==0?25:-25));
            Measure("history",8,i=>session.Send(i%2==0?"WorkUndo":"WorkRedo"));
            session.Send("Practice");session.Send("PreviewExample");
            if(!session.Current.Components.ContainsKey("T/Continue"))throw new InvalidDataException("Volume trial failed at "+size);
            Measure("repeat",6,_=>session.Send("PreviewExample"));
            session.Send("Close");
            if(((ViewDiagram)session.Diagram()!).Nodes.Count!=size)throw new InvalidDataException("Diagram shape changed after repeated editing");
        }
    }

    internal static void Run(string root,Assembly runtime)
    {
        StudioArtworkGalleryChecks.Run(root,runtime);
        StudioCollectionChecks.Run(root,runtime);
        StudioTrialChecks.Run(root,runtime);
        if(Environment.GetEnvironmentVariable("AURA_STUDIO_VOLUME")=="1")MeasureCanvas(root,runtime);
        foreach(string sample in new[]{"CardStudio","CardStudioBranches","CardStudioFolded","CardStudioExpanded",
            "CardStudioOverview","CardStudioIssues","CardStudioTrial"})
        {
            using var session=new StudioPreviewSession(runtime,Path.GetFullPath(Path.Combine(root,"gallery",sample)),sample);
            ViewDiagram Graph()=>(ViewDiagram)session.Diagram()!;
            DiagramNode Node(string id)=>Graph().Nodes.Single(n=>n.Id==id);
            void Check(bool valid,string reason)
            {
                if(!valid)throw new InvalidDataException(sample+" / "+reason+" / "+session.Current.Components["StudioMessage"].Text);
            }
            Check(Graph().Nodes.Any(n=>n.Selected)&&Graph().Catalog.Any(c=>c.Id=="effect.Damage"),"没有选中节点或缺少添加菜单。");
            var exported=StudioPreviewSession.ReadDiagram(CardStudioChecks.Serialize(session.Current.Root));
            Check(exported.Nodes.Count==Graph().Nodes.Count&&exported.Links.Count==Graph().Links.Count,"重新读回的蓝图结构发生变化。");
            CardStudioChecks.Capture(session.Current.Root,sample);
            switch(sample)
            {
                case "CardStudio":
                    Check(Node("damage").Fields.Any(f=>f.Id=="value"&&f.Kind=="linked"),"伤害没有读取当前护盾。");
                    Check(session.Current.Components["Reading/value"].Text.Contains("执行到这里时读取护盾")&&
                        session.Current.Components["Fallback/value"].Text.Contains("固定值 6")&&
                        !session.Current.Components.ContainsKey("B/Number/a"),"连线时未区分读取时点、备用数值与可编辑参数。");
                    Gesture(session,DiagramGestureKind.EditField,"damage","value",text:"9");
                    Check(Graph().Links.Count==3,"已占用的输入不应覆盖来源。");
                    Gesture(session,DiagramGestureKind.Connect,"use","next","damage","value");
                    Check(Graph().Links.Count==3&&Graph().Links.Any(l=>l.To=="damage"&&l.Input=="value"&&l.From=="read"),
                        "替换为错误类型时破坏已有数值输入。");
                    Gesture(session,DiagramGestureKind.Disconnect,"read","result","damage","value");
                    Check(Node("damage").Fields.Any(f=>f.Id=="value"&&f.Value=="6"),"断开时应还原固定值。");
                    Gesture(session,DiagramGestureKind.EditField,"damage","value",text:"9");
                    Check(session.Current.Components["B/Number/a"].Text=="9","画布修改没有更新参数栏。");
                    Gesture(session,DiagramGestureKind.Connect,"read","result","damage","value");
                    Gesture(session,DiagramGestureKind.Select,"damage");
                    Check(session.Current.Components["Fallback/value"].Text.Contains("固定值 9"),"重新连线时仍显示旧的备用值。");
                    session.Send("B/Detach/value");
                    Check(!session.Current.Components.ContainsKey("Fallback/value")&&!session.Current.Components.ContainsKey("Reading/value")&&
                        session.Current.Components["B/Number/a"].Text=="9"&&Node("damage").Fields.Any(f=>f.Id=="value"&&f.Value=="9"),
                        "参数栏断开连线后未在画布和侧栏还原最近的固定值。");
                    Gesture(session,DiagramGestureKind.Undo);
                    Check(Graph().Links.Any(l=>l.From=="read"&&l.To=="damage")&&session.Current.Components["Fallback/value"].Text.Contains("固定值 9"),
                        "撤销断开没有一起还原来源和备用值。");
                    Gesture(session,DiagramGestureKind.Connect,"damage","next","shield","in");
                    Check(Graph().Links.Count==3&&Graph().Links.Any(l=>l.From=="use"&&l.To=="shield"),"拒绝循环时破坏了原连线。");
                    Gesture(session,DiagramGestureKind.AddWaypoint,"read","result","damage","value",x:671,y:418,factor:0);
                    Check(Graph().Links.Single(l=>l.From=="read").Points.Single().X==671,"没有记录转接点。");
                    Gesture(session,DiagramGestureKind.MoveWaypoint,"read","result","damage","value",x:686,y:415,factor:0);
                    Check(Graph().Links.Single(l=>l.From=="read").Points.Single().X==686,"移动转接点没有生效。");
                    Gesture(session,DiagramGestureKind.RemoveWaypoint,"read","result","damage","value",factor:0);
                    Check(Graph().Links.All(l=>l.Points.Count==0),"移除转接点破坏蓝图。");
                    Gesture(session,DiagramGestureKind.DeleteAndJoin,"shield");
                    Check(Graph().Links.Any(l=>l.From=="use"&&l.To=="damage")&&Graph().Nodes.Count==3,"删除并衔接失败。");
                    Gesture(session,DiagramGestureKind.Undo);
                    Check(Graph().Nodes.Count==4&&Graph().Links.Count==3,"撤销没有还原整次衔接操作。");
                    Gesture(session,DiagramGestureKind.InsertNode,"shield","next","damage","in","effect.Shield",550,0);
                    var inserted=Graph().Nodes.Single(n=>n.Selected);
                    Check(Graph().Nodes.Count==5&&Graph().Links.Count==4&&Node("shield").X+Node("shield").Width<inserted.X&&
                        inserted.X+inserted.Width<Node("damage").X&&Graph().Links.Any(l=>l.From=="shield"&&l.To==inserted.Id)&&
                        Graph().Links.Any(l=>l.From==inserted.Id&&l.To=="damage"),"短执行线上插入的节点重叠或断开。");
                    Gesture(session,DiagramGestureKind.Undo);
                    Check(Node("damage").X==748&&Graph().Links.Any(l=>l.From=="shield"&&l.To=="damage"),
                        "撤销插入没有还原后继节点的位置和连线。");
                    Gesture(session,DiagramGestureKind.Move,"damage",endX:10,endY:20);
                    Check(Node("damage").X==758&&Node("damage").Y==20,"拖动手势没有移动原节点。");
                    Gesture(session,DiagramGestureKind.CreateFromInput,"damage","value",input:"result",text:"value.Read.MissingHealth",x:346,y:500);
                    var valueNode=Graph().Nodes.Single(n=>n.Selected);
                    Check(Graph().Nodes.Count==5&&Graph().Links.Single(l=>l.To=="damage"&&l.Input=="value").From==valueNode.Id,
                        "从输入端添加数值来源没有替换原线。");
                    Gesture(session,DiagramGestureKind.Undo);
                    Check(Graph().Nodes.Count==4&&Graph().Links.Single(l=>l.To=="damage"&&l.Input=="value").From=="read",
                        "撤销端口创建时未还原原始来源。");
                    Gesture(session,DiagramGestureKind.CreateFromOutput,"damage","next",input:"in",text:"effect.Shield",x:1120,y:0);
                    Check(Graph().Nodes.Count==5&&Graph().Links.Single(l=>l.From=="damage").To==Graph().Nodes.Single(n=>n.Selected).Id,
                        "从执行出口添加动作没有连接到后继节点。");
                    Gesture(session,DiagramGestureKind.Undo);
                    Check(Graph().Nodes.Count==4&&Graph().Links.Count==3,"新增动作与连线没有作为一次编辑撤销。");
                    Gesture(session,DiagramGestureKind.ToggleFavorite,"shield");
                    Check(Graph().Catalog.Single(e=>e.Id=="effect.Shield").Favorite,"右键收藏未更新添加菜单。");
                    session.Send("B/Category/Favorite");
                    Check(session.Current.Components.ContainsKey("B/Extra/Add/Favorite/effect.Shield"),"节点库中缺少已收藏的类型。");
                    Gesture(session,DiagramGestureKind.ToggleFavorite,"shield");
                    Check(!session.Current.Components.ContainsKey("B/Extra/Add/Favorite/effect.Shield"),"取消收藏后仍可从收藏中添加。");
                    InsertCombination(session,Check);
                    break;
                case "CardStudioBranches":
                    Check(Node("branch").Ports.Any(p=>p.Id=="condition"&&p.Required)&&Graph().Links.Any(l=>l.Points.Count==1),"缺失条件或转接点。");
                    Gesture(session,DiagramGestureKind.ToggleSides);
                    Check(session.Current.Components["GraphStudio"].Children.Count==1,"收起两侧没有让出画布。");
                    Gesture(session,DiagramGestureKind.ToggleSides);
                    Check(session.Current.Components["GraphStudio"].Children.Count==3,"未恢复侧栏。");
                    break;
                case "CardStudioFolded":
                    Check(Node("group:burst").Folded&&Graph().Links.Count==2&&
                        Node("group:burst").Ports.Single(p=>p.Output&&p.SignalType=="Execution").Id=="repeat/next"&&
                        Graph().Links.Single(l=>l.From=="group:burst").To=="shield","折叠应保留组外护盾且只显示一个完成出口。");
                    session.Send("D/Expose/attack/value");
                    Check(!Node("group:burst").Fields.Any(f=>f.Id=="attack/value")&&!session.Current.Components["D/Expose/attack/value"].Selected,
                        "隐藏组合参数后仍能编辑该参数。");
                    session.Send("D/Expose/attack/value");
                    Check(Node("group:burst").Fields.Any(f=>f.Id=="attack/value"&&f.Value=="2")&&session.Current.Components["D/Expose/attack/value"].Selected,
                        "再次显示组合参数没有还原原始攻击值。");
                    session.Send("B/Extra/SaveFragment");
                    string paste=session.Current.Components.Keys.Single(k=>k.StartsWith("B/Extra/Paste/",StringComparison.Ordinal));
                    session.Send(paste);
                    Check(Graph().Nodes.Count(n=>n.Folded)==2,"插入个人片段没有生成独立组合。");
                    string delete=paste.Replace("/Paste/","/Delete/");
                    session.Send(delete);session.Send("B/Extra/Keep");
                    Check(session.Current.Components.ContainsKey(paste),"取消移除片段后丢失了个人片段。");
                    session.Send(delete);
                    Check(session.Current.Components["StudioBack"].Text.Contains("取消删除")&&session.Current.Components.ContainsKey("DeleteFragment"),
                        "删除个人片段时没有提示 Esc 的取消范围。");
                    session.Send("Close");
                    Check(session.Visible()&&session.Current.Components.ContainsKey(paste)&&!session.Current.Components.ContainsKey("DeleteFragment")&&
                        Graph().Nodes.Count(n=>n.Folded)==2,"Esc 应只关闭片段删除确认，保留片段和已插入的组合。");
                    session.Send(delete);session.Send(paste.Replace("/Paste/","/Remove/"));
                    Check(!session.Current.Components.ContainsKey(paste)&&Graph().Nodes.Count(n=>n.Folded)==2,"删除个人片段影响已插入的组合。");
                    Gesture(session,DiagramGestureKind.Undo);
                    Check(Graph().Nodes.Count(n=>n.Folded)==1,"撤销插入没有只移除该副本。");
                    Gesture(session,DiagramGestureKind.EditField,"group:burst","attack/value",text:"7");
                    Gesture(session,DiagramGestureKind.OpenNode,"group:burst");
                    Check(Graph().Frames.Count==1&&Node("attack").Fields.Any(f=>f.Id=="value"&&f.Value=="7"),"折叠编辑没有写回内部攻击。");
                    break;
                case "CardStudioExpanded":
                    Check(Graph().Frames.Count==1&&Graph().Links.Single(l=>l.Output=="body").To=="attack","重复体不在展开组合中。");
                    break;
                case "CardStudioOverview":
                    Check(Graph().Nodes.Count(n=>n.Style=="entry")==3,"多入口蓝图丢失触发时点。");
                    session.Send("B/Extra/Go/discard");
                    Check(Node("discard").Selected,"丢弃入口没有定位。");
                    break;
                case "CardStudioIssues":
                    Check(Node("branch").Issue&&session.Current.Components.ContainsKey("CheckTitle"),"断开条件后未标出错误。");
                    Gesture(session,DiagramGestureKind.Connect,"test","result","branch","condition");
                    session.Send("Validate");
                    Check(!Node("branch").Issue&&session.Current.Components["StudioMessage"].Text.Contains("通过"),"重新接通条件后检查仍然失败。");
                    break;
                case "CardStudioTrial":
                    Check(session.Current.Components["StudioMessage"].Text.Contains("生命 12 → 8"),"练习使用者的生命为 80%，应走 6 点伤害分支。");
                    Check(session.Current.Components["StudioBack"].Text.Contains("退出试算")&&session.Current.Components.ContainsKey("PreviewExample"),
                        "试算时没有提示 Esc 的返回位置。");
                    session.Send("Close");
                    Check(session.Visible()&&!session.Current.Components.ContainsKey("PreviewExample")&&
                        session.Current.Components.ContainsKey("InspectorHeading")&&session.Current.Components["StudioBack"].Text.Contains("返回妙妙工具")&&
                        Graph().Nodes.Count==7&&Node("branch").Selected,"Esc 退出试算没有返回原蓝图的节点参数。");
                    break;
            }
        }
    }
}
