"""Native H3 graphs. Emit both ComfyUI canvas files and API prompts from a single recipe."""
import json
from pathlib import Path
import subprocess
import uuid
import sys
sys.path.insert(0,str(Path(__file__).resolve().parent))
from H3Assets import HOME, MODELS, REPORT, ROOT, SPEC, WORKFLOWS, acquire, preserve, digest
FFMPEG = "D:/ThirdLibrary/ffmpeg/ffmpeg-8.1-essentials_build/bin/ffmpeg.exe"
SHOTS = {
    "Eclipse": ("keyframes","Eclipse.png",
        "Locked wide shot. A motionless black eclipsed sun hangs between perfectly still cathedral arches. "
        "Scarlet clouds roll slowly clockwise around its golden rim. Tiny orange sparks drift upwards, "
        "beautifully detailed painted fantasy sky. Quiet wind. No dialogue or music."),
    "Amilia": ("reference","Invocation.png",
        "Preserve the composition and costume in <Picture 1>. Close shot of an adult white-haired witch in "
        "a wide violet hat. She looks down at the small, steady, glowing crystal over her open palm. "
        "A single breeze lifts a few fine silver hair strands. She blinks once, then looks at the crystal. "
        "Keep her face, hat, hand and crystal in the same positions. Fixed camera, dark empty space on the "
        "left, no lettering, no cards, no speech. A soft bell chime."),
    "Regalia": ("reference","Eclipse.png",
        "Locked shot. Use the red storm, sun and gothic arches in <Picture 1> as the immobile background. "
        "Use the golden crown in <Video 1> as the foreground, following its exact motion. The ruby diadem "
        "drops and shatters in a burst of golden crystal splinters. Only tiny drifting sparks remain. "
        "High detail painted fantasy art, crystalline shatter sound. No speech, no text.")
}

def save(file, data):
    file.write_text(json.dumps(data,ensure_ascii=False,indent=2)+"\n",encoding="utf-8")

def model(key):
    return Path(SPEC["files"][key]["file"]).name

def make(name, width=512, height=288, length=56, seed=31779):
    route, image, prompt = SHOTS[name]
    inputs=json.loads((HOME/"Sources.json").read_text(encoding="utf-8"))
    image=inputs[image]
    ref = route=="reference"
    video = name=="Regalia"
    nodes, links, api = {}, [], {}
    def add(n,kind,title,x,y,w,h,outputs,params=None,inputs=None,widgets=None):
        params=params or {}
        inputs=inputs or {}
        entry={"id":n,"type":kind,"title":title,"pos":[x,y],"size":[w,h],"flags":{},
               "order":len(nodes),"mode":0,"inputs":[],
               "outputs":[{"name":alias,"type":typ,"links":[],"slot_index":i}
                          for i,(alias,typ) in enumerate(outputs)],
               "properties":{"Node name for S&R":kind},
               "widgets_values":list(params.values()) if widgets is None else widgets}
        values=dict(params)
        for i,(key,(typ,wire)) in enumerate(inputs.items()):
            link=None
            if wire is not None:
                prev,index=wire
                src=nodes[prev]["outputs"][index]
                if src["type"]!=typ:
                    raise ValueError(f"{kind}.{key}: {src['type']} -> {typ}")
                link=len(links)+1
                src["links"].append(link)
                links.append([link,prev,index,n,i,typ])
                values[key]=[str(prev),index]
            entry["inputs"].append({"name":key,"type":typ,"link":link})
        nodes[n]=entry
        api[str(n)]={"class_type":kind,"inputs":values,"_meta":{"title":title}}
    add(1,"UNETLoader","多参考模型" if ref else "首尾帧模型",20,0,425,90,[("MODEL","MODEL")],
        {"unet_name":model(route),"weight_dtype":"default"})
    add(2,"LoraLoaderModelOnly","快速采样",500,0,435,90,[("MODEL","MODEL")],
        {"lora_name":model(route+"Turbo"),"strength_model":1.0},{"model":("MODEL",(1,0))})
    add(3,"CLIPLoader","视觉与文本编码",20,170,425,121,[("CLIP","CLIP")],
        {"clip_name":model("encoder"),"type":"minimax","device":"default"})
    for i,key,label in [(4,"video","画面解码"),(5,"audio","声音解码")]:
        add(i,"VAELoader",label,20,358+(i-4)*132,425,72,[("VAE","VAE")],{"vae_name":model(key)})
    add(6,"LoadImage","构图原画",20,640,425,350,[("IMAGE","IMAGE"),("MASK","MASK")],
        {"image":image},widgets=[image,"image"])
    if video:
        add(7,"LoadVideo","动作参考 · 24 帧",20,1080,425,330,[("VIDEO","VIDEO")],
            {"file":inputs["CrownMotion.mp4"]},widgets=[inputs["CrownMotion.mp4"],"video"])
        add(8,"GetVideoComponents","读取动作",520,1050,300,158,
            [("images","IMAGE"),("audio","AUDIO"),("fps","FLOAT"),("bit_depth","COMBO"),("color_space","COMBO")],
            inputs={"video":("VIDEO",(7,0))})
    params={"prompt":prompt,"width":width,"height":height,"length":length}
    ins={"clip":("CLIP",(3,0)),"vae":("VAE",(4,0))}
    if ref:
        params["ref_image_size"]="match"
        ins.update({"audio_vae":("VAE",(5,0)),"ref_images.ref_image_0":("IMAGE",(6,0)),
                    "ref_images.ref_image_1":("IMAGE",None),
                    "ref_videos.ref_video_0":("IMAGE",(8,0) if video else None),
                    "ref_video_audios.ref_video_audio_0":("AUDIO",None),"ref_audios.ref_audio_0":("AUDIO",None)})
    else:
        ins.update({"first_frame":("IMAGE",(6,0)),"last_frame":("IMAGE",None)})
    add(9,"MiniMaxH3ReferenceToVideo" if ref else "MiniMaxH3ImageToVideo",
        "角色与动作参考" if ref else "首帧与可选尾帧",510,260,420,580,
        [("positive","CONDITIONING"),("LATENT","LATENT")],params,ins)
    add(10,"BasicGuider","正向引导",1020,220,275,83,[("GUIDER","GUIDER")],
        inputs={"model":("MODEL",(2,0)),"conditioning":("CONDITIONING",(9,0))})
    add(11,"BasicScheduler","步数与调度",1020,0,275,148,[("SIGMAS","SIGMAS")],
        {"scheduler":"simple","steps":4 if ref else 6,"denoise":1.0},{"model":("MODEL",(2,0))})
    add(12,"KSamplerSelect","采样方法",1020,385,275,78,[("SAMPLER","SAMPLER")],{"sampler_name":"res_multistep"})
    add(13,"RandomNoise","固定随机种子",1020,550,275,102,[("NOISE","NOISE")],{"noise_seed":seed},widgets=[seed,"fixed"])
    add(14,"SamplerCustomAdvanced","音画联合采样",1380,225,285,166,[("output","LATENT"),("denoised_output","LATENT")],
        inputs={"noise":("NOISE",(13,0)),"guider":("GUIDER",(10,0)),"sampler":("SAMPLER",(12,0)),
                "sigmas":("SIGMAS",(11,0)),"latent_image":("LATENT",(9,1))})
    for i,typ,label in [(15,"IMAGE","画面"),(16,"AUDIO","音频")]:
        add(i,"VAEDecode" if i==15 else "VAEDecodeAudio",label,1740,230+(i-15)*210,220,85,[(typ,typ)],
            inputs={"samples":("LATENT",(14,0)),"vae":("VAE",(i-11,0))})
    add(17,"CreateVideo","合成 24 帧视频",2030,244,268,180,[("VIDEO","VIDEO")],
        {"fps":24.0,"bit_depth":8,"color_space":"sRGB","chroma_subsampling":"auto"},
        {"images":("IMAGE",(15,0)),"audio":("AUDIO",(16,0))})
    add(18,"SaveVideo","本地试片 · "+name,2380,240,450,415,[("video","VIDEO")],
        {"filename_prefix":"Review/"+name,"format":"mp4","format.codec":"auto"},{"video":("VIDEO",(17,0))})
    ui={"id":str(uuid.uuid5(uuid.NAMESPACE_URL,"aura-cinematics/h3/"+name)),
        "revision":0,"last_node_id":18,"last_link_id":len(links),"nodes":list(nodes.values()),"links":links,
        "groups":[],"config":{},"extra":{"ds":{"scale":.41,"offset":[76,94]}},"version":.4}
    return ui,api

def model_config():
    settings={"H3":{"base_path":MODELS.as_posix(),"is_default":True,
        **{d:d for d in ("text_encoders","diffusion_models","vae","loras")}}}
    return preserve(HOME/"paths.yaml",(json.dumps(settings,indent=2)+"\n").encode())

def prepare():
    assets=ROOT/"src/resource"
    inputs=HOME/"input"
    for d in [WORKFLOWS,HOME/"output",HOME/"temp",inputs,REPORT]:
        d.mkdir(parents=True,exist_ok=True)
    sources={}
    for rel in ["Terrias/GUI/Masters/SkillCinematics/Crown/Eclipse.png",
                "AuraTools/GUI/Masters/SkillCinematics/Amilia/Invocation.png"]:
        name=Path(rel).name
        sources[name]=preserve(inputs/name,(assets/rel).read_bytes()).name
    # Motion reference comes from our Blender pass, before any post-effects.
    source=ROOT/"build/Cinematics/Crown"
    if not (source/"Source.json").is_file():
        raise FileNotFoundError("Run Crown.py --render before generating the Regalia workflow")
    stamp=json.loads((source/"Source.json").read_text(encoding="utf-8"))
    if (stamp["source"]!=digest(assets/"Terrias/GUI/Masters/SkillCinematics/Crown/Regalia.blend")
        or stamp["generator"]!=digest(Path(__file__).with_name("Crown.py"))
        or stamp["frames"]!=[digest(source/f"{i:04}.png") for i in range(1,61)]):
        raise ValueError("Re-render the changed crown before using this reference")
    comparison=HOME/"CrownReference.mp4"
    subprocess.run([FFMPEG,"-nostdin","-y","-v","error","-framerate","30","-start_number","1",
        "-i",str(source/"%04d.png"),"-vf","fps=24,scale=512:288,format=yuv420p",
        "-frames:v","48","-crf","14","-c:v","libx264",str(comparison)],check=True)
    sources["CrownMotion.mp4"]=preserve(inputs/"CrownMotion.mp4",comparison.read_bytes()).name
    save(HOME/"Sources.json",sources)
    model_config()
    index={}
    for name in SHOTS:
        ui,api=make(name)
        preset=preserve(WORKFLOWS/("Aura-H3-"+name+".json"),
                        (json.dumps(ui,ensure_ascii=False,indent=2)+"\n").encode())
        index[name]=preset.name
        save(HOME/(name+".api.json"),api)
    save(HOME/"Presets.json",index)
    print(WORKFLOWS,index,flush=True)

if __name__=='__main__':
    with acquire():
        prepare()
