using System;
using Aura.Core.Presentation;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        sealed partial class Showcase
        {
            bool currentOriginal=true;
            int illustration=2;
            string roleQuery="",materialQuery="",lastGrid="MaterialOverview",returnTarget="",sourceQuery="";
            void SelectOption(string key,bool selected)
            {
                if(nodes[key].TryGetComponent<CommonSkin>(out var skin)){skin.Paint(selected,false,false,false,false);return;}
                if(nodes[key].Find("Selection") is {} layer)
                {
                    layer.SetAsFirstSibling();
                    layer.gameObject.SetActive(selected);
                }
            }
            void DetailState(string name)
            {
                foreach(var row in sample.Values.Where(p=>p.Resource=="settings.segments"))WireSegments(row,false);
                if(name=="Settings-records"||sample.ContainsKey("LogGroupsPanel"))WireFormFields(false);
                foreach(var toggle in sample.Values.Where(p=>p.Kind=="Button"&&p.Role=="Switch"))
                {
                    string id=toggle.Key=="ToggleEnabled"?"Toggle/Core/Media.RoleSkin.Enabled":toggle.Key.Split('@')[0];
                    if(!switches.ContainsKey(id))switches[id]=toggle.Selected;
                    var target=nodes[toggle.Key];
                    SetSwitch(target,switches[id]);
                    Bind(target,()=>SetSwitch(target,switches[id]=!switches[id]));
                }
            }
            void OpenEntry(string id)
            {
                if(SceneSettingsEntry(id))return;
                string file=id switch
                {
                    StartRoute=>StartOverview,
                    "Open/tool:AuraTools/Media.Skin"=>"RoleOverview",
                    "Open/tool:AuraTools/Media.Scenery"=>"FieldSettingsMoon",
                    "Open/tool:AuraTools/Media.Frame"=>"VisualCards",
                    "Open/tool:AuraTools/Media.Sound"=>"MediaMusic",
                    "Open/tool:AuraTools/Media.CardSound"=>"MediaEffects",
                    "Open/tool:AuraTools/Media.Voice"=>"MediaVoice",
                    "Open/tool:AuraTools/Media.Scene"=>"MediaSkill",
                    "Open/tool:AuraTools/Media.CardScene"=>"MediaCard",
                    "Open/tool:AuraTools/PixelEmoji"=>"EmojiHome",
                    "Open/page:records"=>"Settings-records",
                    "Open/page:logs"=>LogEntry(),
                    "Open/page:sources"=>"SourceDirectory",
                    StudioRoute=>"CardStudioWelcome",
                    _=>""
                };
                if(file.Length==0)
                {
                    // An unavailable business operation must not accidentally invoke a real edit.
                    Caption("ReturnHint","此入口仅展示控件位置    ·    Esc 返回");
                    return;
                }
                roleQuery=materialQuery=returnTarget=sourceQuery="";
                lastGrid="MaterialOverview";
                Remember();Launch(file);
            }
            void Launch(string file)
            {
                if(OpeningSample(file))EnterOpening(file);
                if(IsStudio(file))EnterStudio(file);
                detail=file;Draw();
            }
            void ReturnDetail()
            {
                if(IsStudio(detail)){ReturnStudio();return;}
                if(OpeningSample(detail))
                {
                    var escape=presenter.Render().Escape;
                    SendOpening(escape==""?"Back":escape);return;
                }
                if(detail=="RoleOverview"&&roleQuery.Length!=0){roleQuery="";Draw();return;}
                if(detail=="SourceDirectory"&&sourceQuery.Length!=0){sourceQuery="";Draw();return;}
                if(detail is "MaterialOverview" or "MaterialSecond"&&materialQuery.Length!=0){materialQuery="";Draw();return;}
                detail=detail switch {"MaterialPreview"=>lastGrid,
                    "MediaPicker"=>"MediaEffects","MediaOptions"=>"MediaMusic","MediaVoiceSettings"=>"MediaVoice",
                    "MaterialOverview" or "MaterialSecond" or "MaterialSounds" or "MaterialSoundChoice"=>"SourceDirectory",
                    _ when detail.StartsWith("Role",StringComparison.Ordinal)&&detail!="RoleOverview"=>"RoleOverview",_=>""};
                Draw();
                if(returnTarget.Length>0&&nodes.TryGetValue(returnTarget,out var previous)&&previous.TryGetComponent<Button>(out var button))
                    button.Select();
                returnTarget="";
            }

            void DrawDetail()
            {
                var backdrop=Pic(content,"Window",null,new Color32(7,6,26,255));
                Anchor(backdrop,0,0,1,1);
                if(OpeningSample(detail)){DrawOpening(detail,content,true);return;}
                if(IsStudio(detail)){DrawStudio(detail,content,true);return;}
                if(!Exists(detail))
                {
                    string path=Path.Combine(Output,detail+".png");
                    var area=Rect("StudioSample",backdrop);
                    Anchor(area,0,0,1,1,30,90,-30,-12);
                    if(File.Exists(path))Picture(area,path);
                    else TextAt(area,"未生成此样张，请运行 unity-studio。",26);
                    TextAt(Box(content,"Source",-590,-480,560,52),"编辑器样张    ·    只读",20,TextAnchor.MiddleLeft);
                    var back=Action(content,"Back","返回",ReturnDetail);
                    back.sizeDelta=new Vector2(180,54);back.anchoredPosition=new Vector2(720,-480);
                    return;
                }
                DrawWindow(detail,content);
            }

            void DrawWindow(string name,RectTransform host)
            {
                if(OpeningSample(name)){DrawOpening(name,host,false);return;}
                if(IsStudio(name)){DrawStudio(name,host,false);return;}
                var tree=Tree(name,host);
                Anchor(tree,0,0,1,1,14,14,-14,-14);
                void On(string key,Action open)
                {
                    if(nodes.TryGetValue(key,out var item))Bind(item,open);
                }
                On("Close",()=>{detail="";Draw();});
                On("CloseMaterials",()=>{detail="";Draw();});
                On("Back",ReturnDetail);
                if(name.StartsWith("FieldSettings",StringComparison.Ordinal)){FieldControls(name);return;}
                if(name.StartsWith("Media",StringComparison.Ordinal)&&nodes.ContainsKey("PlaybackTools"))
                {
                    // Real captured views, without any player device, preference write or network request.
                    if(name is "MediaMusic" or "MediaOptions")
                        On("ShowOptions",()=>Launch(name=="MediaOptions"?"MediaMusic":"MediaOptions"));
                    if(name is "MediaVoice" or "MediaVoiceSettings")
                        On("ShowOptions",()=>Launch(name=="MediaVoiceSettings"?"MediaVoice":"MediaVoiceSettings"));
                    if(name is "MediaEffects" or "MediaPicker")
                        On("Objects",()=>Launch(name=="MediaEffects"?"MediaPicker":"MediaEffects"));
                    return;
                }
                if(!MediaExample(name))DetailState(name);
                if(name=="SourceDirectory")
                {
                    On("BrowseMaterials",()=>Launch("MaterialOverview"));
                    void Sources(string term)
                    {
                        sourceQuery=term;
                        foreach(var row in sample.Values.Where(s=>s.Key.StartsWith("Resource/",StringComparison.Ordinal)))
                            nodes[row.Key].gameObject.SetActive(row.Children.Any(t=>t.Text.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0));
                    }
                    SearchField(nodes["Search"],sourceQuery,Sources);
                    Sources(sourceQuery);
                }
                if(name=="RoleOverview")
                {
                    foreach(var role in sample["RoleGrid"].Children)
                    {
                        string key=role.Children[0].Key;
                        On(key,()=>
                        {
                            returnTarget=key;
                            Launch(key=="Registered/HeroBeta"?currentOriginal?"RoleInitial":"RoleApplied":"Role"+key.Substring("Registered/".Length));
                        });
                    }
                    On("Subject",()=>{returnTarget="Subject";Launch("RoleGeneral");});
                    void FilterRoles(string value)
                    {
                        roleQuery=value;
                        foreach(var tile in sample["RoleGrid"].Children)
                            nodes[tile.Key].gameObject.SetActive(tile.Children[0].Text.Contains(value));
                    }
                    SearchField(nodes["SubjectSearch"],roleQuery,FilterRoles);
                    FilterRoles(roleQuery);
                }
                if(name is "RoleInitial" or "RoleSelection" or "RoleOptions" or "RoleMap" or "RoleBattle")
                {
                    On("Pick/PaletteLab/Alt",()=>Launch("RoleSelection"));
                    On("SkinTab/立绘",()=>Launch("RoleSelection"));
                    On("SkinTab/动作",()=>Launch("RoleOptions"));
                    On("SkinTab/地图形象",()=>Launch("RoleMap"));
                    On("SkinTab/战斗表现",()=>Launch("RoleBattle"));
                    On("CancelTry",()=>Launch("RoleInitial"));
                    if(sample["Save"].Enabled)
                        On("Save",()=>{currentOriginal=false;Launch("RoleApplied");});
                }
                if(name.StartsWith("Visual",StringComparison.Ordinal))
                {
                    On("View/场景",()=>Launch("VisualScale"));On("View/对照",()=>Launch("VisualCards"));
                    On("SubSlot.CardMaterial",()=>Launch("VisualEffects"));On("SubSlot.CardFrame",()=>Launch("VisualCards"));
                    On("Area/已应用外观",()=>Launch("VisualApplied"));On("Area/外观编辑",()=>Launch("VisualCards"));
                    On("Area/个人素材",()=>Launch("VisualMaterials"));On("Mode/批量",()=>Launch("VisualBatch"));On("Mode/规则",()=>Launch("VisualRule"));
                    On("Save",()=>Launch("VisualApplied"));On("Discard",()=>Launch("VisualCards"));
                }
                if(name.StartsWith("Emoji",StringComparison.Ordinal))
                {
                    foreach(var item in sample.Values.Where(x=>x.Key.StartsWith("Open/",StringComparison.Ordinal)))On(item.Key,()=>Launch("EmojiCanvas"));
                    On("ResumeEmoji",()=>Launch("EmojiCanvas"));On("Library",()=>Launch("EmojiHome"));On("Releases",()=>Launch("EmojiFavorites"));
                    On("Play",()=>Launch(name=="EmojiPlayback"?"EmojiCanvas":"EmojiPlayback"));
                    On("Onion",()=>Launch(name=="EmojiOnion"?"EmojiCanvas":"EmojiOnion"));
                    On("SaveFavorite",()=>Launch("EmojiUpdate"));On("ReplaceFavorite",()=>Launch("EmojiFavorites"));
                }
                if(name=="RoleApplied")
                    On("Reset",()=>{currentOriginal=true;Launch("RoleInitial");});
                if(name is "MaterialOverview" or "MaterialSecond")
                {
                    lastGrid=name;
                    var tiles=sample["ResourceGrid"].Children;
                    int[] items=new int[tiles.Length];
                    for(int i=0;i<tiles.Length;i++)
                    {
                        int slot=i;
                        string key=tiles[i].Children[0].Key;
                        On(key,()=>{illustration=items[slot];returnTarget=key;Launch("MaterialPreview");});
                    }
                    On("MaterialSounds",()=>{materialQuery="";Launch("MaterialSounds");});
                    On("MaterialRefresh",Draw);
                    int at=name=="MaterialSecond"?1:0;
                    var prev=Bind(nodes["ResourcePrev"],()=>Launch("MaterialOverview"));
                    var next=Bind(nodes["ResourceNext"],()=>Launch("MaterialSecond"));
                    void FilterImages(string value)
                    {
                        if(value!=materialQuery)at=0;
                        materialQuery=value;
                        var matches=Enumerable.Range(0,ExampleIllustrations.Length).Where(i=>
                        {
                            Illustration(i,out string source);
                            return (ExampleIllustrations[i].title+" "+source).IndexOf(value,StringComparison.OrdinalIgnoreCase)>=0;
                        }).ToArray();
                        int pages=Math.Max(1,(matches.Length+tiles.Length-1)/tiles.Length);
                        at=Math.Min(at,pages-1);
                        lastGrid=at==0?"MaterialOverview":"MaterialSecond";
                        Caption("ResourcePage",(at+1)+" / "+pages);
                        nodes["ResourcePages"].gameObject.SetActive(pages>1);
                        Enable(prev,at>0);Enable(next,at+1<pages);
                        for(int i=0;i<tiles.Length;i++)
                        {
                            var tile=tiles[i];
                            int n=at*tiles.Length+i;
                            nodes[tile.Key].gameObject.SetActive(n<matches.Length);
                            if(n>=matches.Length)continue;
                            items[i]=matches[n];
                            var path=Illustration(items[i],out string source);
                            Caption(tile.Children[0].Key,ExampleIllustrations[items[i]].title);
                            Caption(tile.Children[2].Key,source);
                            var parent=nodes[tile.Children[1].Key];
                            var art=parent.Find("BoundPicture");
                            if(art&&art.GetComponent<Image>().sprite.name==path)continue;
                            if(art)UnityEngine.Object.DestroyImmediate(art.gameObject);
                            ExamplePicture(parent,path,pageAssets);
                        }
                    }
                    SearchField(nodes["ResourceSearch"],materialQuery,FilterImages);
                    FilterImages(materialQuery);
                }
                if(name is "MaterialSounds" or "MaterialSoundChoice")
                {
                    On("MaterialImages",()=>Launch("MaterialOverview"));
                    On("MaterialRefresh",()=>Launch("MaterialSounds"));
                    foreach(var entry in sample.Values.Where(s=>s.Key.StartsWith("ResourceOption/",StringComparison.Ordinal)))
                        if(entry.Text.StartsWith("铃声",StringComparison.Ordinal))On(entry.Key,()=>Launch("MaterialSoundChoice"));
                }
                if(name=="MaterialPreview")
                {
                    On("MaterialBack",ReturnDetail);
                    On("MaterialPlay",ReturnDetail);
                }
                // Do not connect the isolated simulation to real playback or profile services.
                foreach(var item in sample.Values.Where(p=>p.Kind=="Button"))
                {
                    var target=nodes[item.Key];
                    if(target.GetComponent<Button>())continue;
                    if(target.TryGetComponent<CommonSkin>(out var skin))
                        skin.Paint(item.Selected,false,false,false,true);
                    else if(target.TryGetComponent<Image>(out var glyph))
                        glyph.raycastTarget=false;
                }
            }
        }
    }
}
