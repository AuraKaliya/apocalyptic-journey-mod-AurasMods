"""Offline action, inpaint and restoration graphs. Drafts and lab clips run separately."""
import json
from pathlib import Path
import subprocess

from H3Assets import HOME, REPORT, ROOT, WORKFLOWS, digest, preserve, verified
from H3Workflows import FFMPEG, graph, make, save
from TrackVideo import inspect_video, validate_source

PACKS = json.loads(Path(__file__).with_name("Finish.json").read_text(encoding="utf8"))
TIERS = {"draft": (512,288,4,True), "preview": (1024,576,20,False), "master": (1344,768,24,False)}
BENCH = ("KeyBench", "MotionBench", "EdgeBench", "RepairBench", "SeedBench")
STUDIO = REPORT / "Studio"


def read(path):
    return json.loads(path.read_text(encoding="utf8"))


def weight(pack, key):
    return Path(PACKS[pack]["files"][key]["file"]).name


def restore(name, file, factor=1.5, *, chunked=False):
    """Keep the source timing. Overlap latent windows for HD on the 16 GB workstation."""
    add, finish = graph(name)
    add(1,"LoadVideo","合格动作 · 无特效",0,0,325,360,[("VIDEO","VIDEO")],
        {"file":file},widgets=[file,"video"])
    add(2,"GetVideoComponents","按原帧率拆分",360,0,250,152,
        [("images","IMAGE"),("audio","AUDIO"),("fps","FLOAT"),("bit_depth","COMBO"),("color_space","COMBO")],
        inputs={"video":("VIDEO",(1,0))})
    add(3,"UNETLoader","SeedVR2 精修",0,460,390,90,[("MODEL","MODEL")],
        {"unet_name":weight("seed","restore"),"weight_dtype":"default"})
    add(4,"VAELoader","SeedVR2 编解码",0,600,390,75,[("VAE","VAE")],{"vae_name":weight("seed","restoreVae")})
    add(5,"ImageScaleBy","等比放大",690,0,270,120,[("IMAGE","IMAGE")],
        {"upscale_method":"lanczos","scale_by":factor},{"image":("IMAGE",(2,0))})
    add(6,"SeedVR2Preprocess","补边",1000,0,260,82,[("IMAGE","IMAGE")],
        inputs={"resized_images":("IMAGE",(5,0))})
    tiles = dict(tile_size=768, overlap=128, temporal_size=24, temporal_overlap=8) if chunked else {}
    add(7,"VAEEncodeTiled" if chunked else "VAEEncode","视频编码",1000,165,
        250 if chunked else 240,190 if chunked else 85,[("LATENT","LATENT")],
        tiles,inputs={"pixels":("IMAGE",(6,0)),"vae":("VAE",(4,0))})
    if chunked:
        add(12,"SeedVR2TemporalChunk","时间切片",1000,550,265,158,[("latents","LATENT"),("temporal_overlap","INT")],
            {"temporal_overlap":2,"chunking_mode":"manual","chunking_mode.frames_per_chunk":21},
            {"latent":("LATENT",(7,0))})
    latent=(12 if chunked else 7,0)
    add(8,"SeedVR2Conditioning","细节条件",1000,370,260,110,[("positive","CONDITIONING"),("negative","CONDITIONING")],
        inputs={"model":("MODEL",(3,0)),"vae_conditioning":("LATENT",latent)})
    add(9,"KSampler","连续帧精修",1340,200,290,310,[("LATENT","LATENT")],
        {"seed":31779,"steps":1,"cfg":1.0,"sampler_name":"euler","scheduler":"simple","denoise":1.0},
        {"model":("MODEL",(3,0)),"positive":("CONDITIONING",(8,0)),"negative":("CONDITIONING",(8,1)),
         "latent_image":("LATENT",latent)},[31779,"fixed",1,1.0,"euler","simple",1.0])
    if chunked:
        add(13,"SeedVR2TemporalMerge","交叠合并",1670,525,255,100,[("latent","LATENT")],
            inputs={"latents":("LATENT",(9,0)),"temporal_overlap":("INT",(12,1))})
    add(10,"VAEDecodeTiled" if chunked else "VAEDecode","视频解码",1690,220,
        255 if chunked else 235,220 if chunked else 82,[("IMAGE","IMAGE")],
        tiles,inputs={"samples":("LATENT",(13 if chunked else 9,0)),"vae":("VAE",(4,0))})
    add(11,"SeedVR2PostProcessing","对齐原片颜色",1980,140,325,158,[("IMAGE","IMAGE")],
        {"color_correction_method":"lab"},{"images":("IMAGE",(10,0)),"original_resized_images":("IMAGE",(5,0))})
    add(17,"CreateVideo","保留帧率 · 画面单轨",2350,90,305,196,[("VIDEO","VIDEO")],
        {"bit_depth":8,"color_space":"sRGB","chroma_subsampling":"auto"},
        {"images":("IMAGE",(11,0)),"audio":("AUDIO",None),"fps":("FLOAT",(2,2))},[24,8,"sRGB","auto"])
    add(18,"SaveVideo","精修对照",2740,85,425,385,[("video","VIDEO")],
        {"filename_prefix":"Review/"+name,"format":"mp4","format.codec":"auto"},{"video":("VIDEO",(17,0))})
    return finish()


def reviewed_skill(name):
    if name not in {"Amilia","Prayer"}:
        raise ValueError("Expected a character skill")
    folder=REPORT.parent/"Performance"
    source=ROOT/f"build/gui/SkillCinematics/Performance/{name}-Action.mp4"
    record=read(folder/(name+".json"))
    review=read(folder/(name+".review.json"))
    board=next(b for b in read(folder.parent/"Direction/Boards.json") if b["id"]==name)
    from Quality import action_cleared
    from Acting import source_frames
    from Performance import VERSO, keyframes
    spec=read(Path(__file__).with_name("Performance.json"))[name]
    receipt=review.get("screening",{})
    if (not (board["revisionKey"]==review["board"]==record["artwork"]) or
            not receipt.get("reviewer","").strip() or digest(folder/(name+".json"))!=receipt.get("edit") or
            record["edit"]!=spec or record["poses"]!=keyframes(name,spec) or
            digest(source.with_name(name+".mp4"))!=record["sha256"] or
            not action_cleared(review["raw"],digest(source)) or
            record["variants"]["Action"]["sha256"]!=digest(source) or
            inspect_video(source)!=(1024,576,48) or record["sha256"]!=receipt.get("sha256")):
        raise ValueError("Restore only the reviewed clean action for the current board")
    if name=="Amilia" and (board.get("continuousHand")!="left" or board["cardBack"]!=VERSO.name or
            not (record["verso"]==digest(VERSO)==read(VERSO.with_name("Origins.json"))["images"]["Verso"]["sha256"])):
        raise ValueError("Review the hand and decorative back again")
    takes=read(Path(__file__).with_name("ShortTakes.json"))
    if any(takes[cut[1]].get("motion") for cut in spec["cuts"]):
        raise ValueError("Expected only character takes")
    # Check live board, selected anchor art, prompts and take receipts even if gallery caches agree.
    if source_frames(board,spec,48,takes)[3]!=record["sources"]:
        raise ValueError("The original performance changed")
    return source,record


def candidate_plans(folder,jobs):
    """Regular H3 samples use the same approved keyframes, clock, prompts and seeds as the comparison edits."""
    takes=read(Path(__file__).with_name("ShortTakes.json"))
    records={name:reviewed_skill(name)[1] for name in dict.fromkeys(takes[j]["shot"] for j in jobs)}
    plans={}
    for job in jobs:
        name=takes[job]["shot"]
        source=next(src for src in records[name]["sources"] if src["job"]==job)
        draft=read(STUDIO/"Drafts"/source["take"]/(job+".request.json"))
        inputs=draft["9"]["inputs"]
        images=[draft[inputs[key][0]]["inputs"]["image"] for key in ("first_frame","last_frame") if key in inputs]
        plan=dict(route="keyframes",images=images,steps=24,turbo=False,prompt=inputs["prompt"])
        plans[job]=make(job+"-Regular",1024,576,takes[job]["frames"],seed=source["seed"],plan=plan)
    if folder is not None:
        folder.mkdir(parents=True,exist_ok=False)
    return plans


def restoration_plans(folder,names,regular=None):
    if regular:
        from SkillCandidates import selected
        sources={name:selected(name,regular) for name in names}
    else:
        sources={name:reviewed_skill(name)[0] for name in names}
    verified(pack=PACKS["seed"],receipt_name="seed-weights.json")
    folder.mkdir(parents=True,exist_ok=False)
    (HOME/"input").mkdir(parents=True,exist_ok=True)
    return {name:restore(name+"-Skill",preserve(HOME/"input"/path.name,path.read_bytes()).name,chunked=True)
            for name,path in sources.items()}


def source_pair(label):
    if not label.isalnum():
        raise ValueError("Invalid tracking label")
    receipt = read(STUDIO / (label + ".track.json"))
    spec = (*receipt["size"], receipt["frames"])
    if "original" not in receipt:
        raise ValueError("Run TrackVideo again for "+label)
    original=Path(receipt["original"])
    validate_source(original,receipt["frames"],label)
    if digest(original)!=receipt["source"] or receipt["fps"]!=24:
        raise ValueError("Track the changed source again")
    if label=="Eclipse" and (spec!=(512,288,22) or
            receipt["source"]!=read(REPORT/"Checks.json")["shots"]["Eclipse"]["sha256"]):
        raise ValueError("Run CheckH3 on the original Eclipse test first")
    files = []
    for key in ("video", "mask"):
        meta = receipt["files"][key]
        if Path(meta["file"]).name != meta["file"]:
            raise ValueError("Expected an imported file name")
        path = (HOME / "input" / meta["file"]).resolve(strict=True)
        if (not path.is_relative_to((HOME/"input").resolve()) or digest(path) != meta["sha256"]
                or inspect_video(path) != spec):
            raise ValueError("Changed or misaligned repair clip / mask")
        files.append(meta["file"])
    return (*files, *spec)


def bench():
    source,mask,w,h,n = source_pair("Eclipse")
    stills = []
    for i in [0,n//2,n-1]:
        frame = subprocess.check_output([FFMPEG,"-nostdin","-v","error","-i",str(HOME/"input"/source),
            "-vf",f"select=eq(n\\,{i})","-frames:v","1","-f","image2pipe","-vcodec","png","-"])
        stills.append(preserve(HOME/"input"/f"Bench-{i}.png",frame).name)
    base = dict(route="reference",images=[stills[0]],steps=4,
        prompt="Fixed shot of a solar eclipse. Slowly drifting scarlet clouds. Preserve the architecture. Wind only.")
    patch = dict(file=source,model=weight("control","union"))
    recipes = {
        "KeyBench": dict(base, route="keyframes",images=stills[::2],steps=8),
        "MotionBench": dict(base,video=source,images=stills[::2],guides=list(zip([0,n//2,n-1],stills)),
            prompt="Keep the sky in <Picture 1> and lighting in <Picture 2>. Follow the clouds in <Video 1>. Wind only."),
        "EdgeBench": dict(base,control=dict(patch,edges=True)),
        "RepairBench": dict(base,control=dict(patch,mask=mask),images=[],turbo=False,steps=20,
            prompt="A bright molten orange sun with a luminous yellow center and bubbling golden texture "
                   "shines in the middle of a scarlet sky between ancient cathedral arches. The solar disc "
                   "is filled with intense glowing red plasma. Static wide view. Low ambient wind."),
    }
    shots = {k:make(k,w,h,n,plan=v) for k,v in recipes.items()}
    shots["SeedBench"] = restore("SeedBench",source)
    return shots


def install(shots):
    index = {}
    for name,(ui,api) in shots.items():
        data=(json.dumps(ui,ensure_ascii=False,indent=2)+"\n").encode()
        index[name]=preserve(WORKFLOWS/("Aura-Studio-"+name+".json"),data).name
        save(HOME/(name+".api.json"),api)
    save(HOME/"Studio.json",index)
    return index


def camera_constraints(board):
    hand = board.get("continuousHand")
    if hand is None:
        return board["camera"]
    if hand not in ("left", "right"):
        raise ValueError("Use the character's anatomical side for a continuous hand")
    return (f"The same anatomical {hand} hand performs the entire action. "
            f"Keep it connected to the {hand} shoulder through the elbow and wrist. "
            + board["camera"])


def bridge_plan(board, first, last, images, direction=None):
    """Use the neighboring approved paintings as the two ends of a single H3 motion."""
    if images[0]==images[1]:
        raise ValueError("A sustained pose is not a transition")
    prompt=("A single continuous shot of a high detail painted fantasy scene. Smooth deliberate motion "
            "from the first image to the last, moving throughout the shot. No cuts or dissolves. "
            +camera_constraints(board)+" Starting position: "+first["cue"]+
            " Then smoothly: "+last["cue"]+" "+(direction+" " if direction else "")+
            "No pause before moving. No speech, music or text.")
    return dict(route="keyframes",images=images,steps=8,turbo=True,prompt=prompt)


def short_plan(board, take, files):
    """One restrained gesture, starting at an approved pose. Independent of the long board's timing."""
    if not 1<=len(files)<=2 or len(set(files))!=len(files) or take["frames"] not in (39,56):
        raise ValueError("Check the short take poses and duration")
    hand=board.get("continuousHand")
    constraint=(f"Her anatomical {hand} hand stays connected to her {hand} shoulder on screen right. "
                "The other hand is out of frame. " if hand else "")
    prompt=("One unbroken locked shot, delicate painted fantasy anime, natural subtle movement. "+
            constraint+take["cue"]+" Stable costume, anatomy and light. No camera motion, no cuts, "
            "no other objects, no text, no interface, no speech or music.")
    return dict(route="keyframes",images=files,steps=8,turbo=True,prompt=prompt)


def crystal_frames():
    base=ROOT/"build/Cinematics/PrismCrown"
    src=ROOT/"src/resource/Terrias/GUI/Masters/SkillCinematics/Crown/Direction/Crystal.blend"
    record=read(base/"Crystal.json")
    if (record["source"]!=digest(src) or record["tool"]!=digest(Path(__file__).with_name("PrismCrown.py"))
            or record["frames"]!=[digest(base/f"Crystal{n:04d}.png") for n in range(48)]):
        raise ValueError("Render the current 48 crystal frames before using them")
    return base,record


def crystal_motion(base,size,video):
    w,h=size
    subprocess.run([FFMPEG,"-nostdin","-v","error","-xerror","-y","-framerate","24","-start_number","0",
                    "-i",str(base/"Crystal%04d.png"),"-vf",f"scale={w}:{h},tpad=stop_mode=clone:stop=8",
                    "-frames:v","56","-pix_fmt","yuv420p","-crf","12","-an",str(video)],check=True)
    if inspect_video(video)!=(w,h,56):
        raise ValueError("Check reference motion")


def crystal_plan(take,size):
    base,record=crystal_frames()
    video=base/"Gravity.mp4"
    crystal_motion(base,size,video)
    motion=preserve(HOME/"input"/video.name,video.read_bytes())
    guides=[]
    for n in take["anchors"]:
        file=base/f"Crystal{n:04d}.png"
        guides.append((n,preserve(HOME/"input"/file.name,file.read_bytes()).name))
    return (dict(route="reference",images=[guides[1][1]],video=motion.name,guides=guides,
                 turbo=True,steps=4,prompt=take["cue"]),dict(source=record["source"],motion=digest(motion)))


def action_plans(seed=31779,folder=STUDIO,draft_jobs=(),draft_size=None,direction=None):
    """Compile current poses only. Keep decorative layers and studies out of the H3 inputs."""
    (HOME/"input").mkdir(parents=True,exist_ok=True)
    shots = {}
    manifest = {}
    takes = read(Path(__file__).with_name("ShortTakes.json"))
    root = (ROOT / "src/resource").resolve()
    for path in sorted(root.glob("*/GUI/Masters/SkillCinematics/*/Direction/Board.json")):
        board = read(path)
        shot = read(path.parents[1] / "Shot.json")
        name = shot["id"]
        if (board["status"] != "storyboard" or board["identity"] != shot["subject"]
                or board["receipt"] != shot["input"]["receipt"] or name in manifest):
            raise ValueError("Wrong board identity or state: "+name)
        origins = read(path.with_name("Origins.json"))["images"]
        imports = {}
        def picture(rel):
            src = (path.parent / rel).resolve(strict=True)
            if (src.suffix != ".png" or not src.is_relative_to(path.parents[1].resolve())
                    or src.is_relative_to(path.parent/"Studies") or rel==board.get("cardBack")
                    or src.stem in origins and digest(src)!=origins[src.stem]["sha256"]):
                raise ValueError("Review the changed pose or reference: "+rel)
            if rel not in imports:
                file = preserve(HOME/"input"/(name+"-"+src.name),src.read_bytes())
                imports[rel] = (file.name, digest(src))
            return imports[rel][0]
        refs = board["references"]
        images = [picture(item[0]) for item in refs]
        poses = board["poses"]
        duration = board["duration"]
        if not 1 <= len(refs) <= 5 or len(poses)<2 or poses[0]["start"]!=0:
            raise ValueError("Check board inputs and initial pose")
        cues, guides = [], []
        for i,p in enumerate(poses):
            end = poses[i+1]["start"] if i+1<len(poses) else duration
            if not p["start"] <= p["guide"] < end:
                raise ValueError("Out-of-order guide or beat")
            cues.append(f'[{p["start"]/1000:.2f}s-{end/1000:.2f}s] {p["cue"]}')
            image = picture(p["image"])
            guides.append((round(24*p["guide"]/1000),image))
        sections = {
            "subject_definitions": " ".join(f"<Picture {i+1}> {item[2]}" for i,item in enumerate(refs)),
            "summary": board["summary"],
            "retention_analysis": camera_constraints(board),
            "detailed_description": " ".join(cues)+" Hold the last pose to the cut.",
            "overall_soundscape": board["sound"]+" No voice or dialogue.",
            "non_diegetic_music": "None."
        }
        prompt = "\n".join(k+"\n"+v for k,v in sections.items())
        cut = (duration*24+999)//1000
        length = cut+(5-cut)%17
        if length > 362:
            raise ValueError("Split long shots before processing")
        manifest[name] = dict(status="storyboard", frames=length, fps=24, durationMs=duration,
                              guides=guides, inputs=imports, prompt=sections, board=digest(path))
        for tier,(w,h,steps,turbo) in TIERS.items():
            if tier=="draft" and draft_size:
                w,h=draft_size
            label = name+"-"+tier
            plan = dict(route="reference",images=images,guides=guides,turbo=turbo,steps=steps,prompt=prompt)
            shots[label] = make(label,w,h,length,seed=seed,plan=plan)
        for i,(first,last) in enumerate(zip(poses,poses[1:])):
            label=f'{name}-{first["id"]}-{last["id"]}'
            if label in draft_jobs:
                plan=bridge_plan(board,first,last,[guides[i][1],guides[i+1][1]],direction)
                shots[label+"-draft"]=make(label,*(draft_size or TIERS["draft"][:2]),39,seed=seed,plan=plan)
        for label in draft_jobs:
            take=takes.get(label)
            if not take or take["shot"]!=name:
                continue
            if take.get("motion")=="Crystal":
                plan,manifest[name]["crystal"]=crystal_plan(take,draft_size)
            else:
                by_id={pose["id"]:guide[1] for pose,guide in zip(poses,guides)}
                plan=short_plan(board,take,[by_id[p] for p in take["poses"]])
            shots[label+"-draft"]=make(label,*draft_size,take["frames"],seed=seed,plan=plan)
            manifest[name].setdefault("takes",{})[label]=take
    if any(j+"-draft" not in shots for j in draft_jobs):
        raise ValueError("The transition must follow consecutive poses from the current board")
    folder.mkdir(parents=True,exist_ok=not draft_jobs)
    save(folder / "Action.json",manifest)
    return shots


def follow_up(label, description, mode):
    source,mask,w,h,n = source_pair(label)
    if min(w,h)<256 or w%32 or h%32 or n%17!=5:
        raise ValueError("Prepare 24 fps material on the H3 grid first")
    control=dict(file=source,model=weight("control","union"))
    if mode=="repair":
        control["mask"]=mask
    if mode=="edges":
        control["edges"]=True
    name="Track-"+label
    plan=dict(route="reference",images=[],prompt=description,steps=20,turbo=False,control=control)
    return {name:make(name,w,h,n,plan=plan),name+"-restore":restore(name+"-restore",source)}


def prepare_studio(track=None,description=None,mode="repair",include_bench=False):
    STUDIO.mkdir(exist_ok=True,parents=True)
    WORKFLOWS.mkdir(exist_ok=True,parents=True)
    for name,pack in PACKS.items():
        verified(pack=pack,receipt_name=name+"-weights.json")
    (HOME/"input").mkdir(exist_ok=True)
    shots=action_plans()
    if include_bench:
        if not (STUDIO/"Eclipse.track.json").exists():
            raise ValueError("Run TrackVideo.py on the verified Eclipse clip to enable lab graphs")
        shots.update(bench())
    if track:
        shots.update(follow_up(track,description,mode))
    install(shots)
    return shots
