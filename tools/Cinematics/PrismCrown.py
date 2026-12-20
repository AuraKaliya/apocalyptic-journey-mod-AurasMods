"""Author a frontal five-point crystal diadem. Render real, separable 3-D fragments in Blender."""
import argparse
from hashlib import sha256
import json
import math
from math import cos, sin, pi, exp, sqrt
from pathlib import Path
from random import Random
import sys
import tempfile

import bpy
from mathutils import Vector

if not bpy.app.background:
    raise RuntimeError("Use a separate Blender background process")

ROOT = Path(__file__).resolve().parents[2]
CACHE = ROOT / "build/Cinematics/PrismCrown"
SOURCE = ROOT / "src/resource/Terrias/GUI/Masters/SkillCinematics/Crown/Direction/Crystal.blend"
CACHE.mkdir(parents=True, exist_ok=True)
rng = Random(49297)
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.engine = 'CYCLES'
scene.cycles.samples = 8
scene.cycles.use_denoising = True
scene.cycles.max_bounces = 5
scene.cycles.glossy_bounces = 3
scene.cycles.transmission_bounces = 4
scene.render.fps = 24
scene.frame_start, scene.frame_end = 0, 47
scene.render.resolution_x, scene.render.resolution_y = 1280, 720
scene.render.resolution_percentage = 100
scene.render.film_transparent = True
scene.render.image_settings.file_format = 'PNG'
scene.render.image_settings.color_mode = 'RGBA'
scene.render.use_persistent_data = True
scene.view_settings.view_transform = 'AgX'
scene.view_settings.look = 'AgX - Very High Contrast'
scene.view_settings.exposure = -.79
scene.world = bpy.data.worlds.new("Unlit surround")
scene.world.color = (.113,.059,.024)

def mount(name, data=None):
    obj = bpy.data.objects.new(name, data)
    scene.collection.objects.link(obj)
    return obj

def paint(name, color, emit, metal, glass=0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    m.diffuse_color = (*color, 1)
    bsdf=m.node_tree.nodes.get("Principled BSDF")
    for key,value in [("Base Color",(*color,1)),("Emission Color",(*color,1)),("Emission Strength",emit),
                      ("Metallic",metal),("Transmission Weight",glass),("Roughness",.097),("IOR",1.64)]:
        bsdf.inputs[key].default_value=value
    return m

gold = paint("Auric foil",(1,.54,.105),.26,.94)
light = paint("Ivory caustic",(1,.81,.45),.56,.84)
sun = paint("Sunstruck edge",(1,.64,.205),2.4,.74)
glass = paint("Pale topaz",(1,.68,.205),.17,.18,.78)
amber = paint("Amber",(1,.39,.027),.09,.34,.64)
brass = paint("Ancient bronze",(.42,.115,.013),.04,.93)
ruby = paint("Spinel",(.93,.004,.009),.34,.39,.58)
ruby2 = paint("Pomegranate",(.4,.001,.004),.1,.57,.4)
hot = paint("Heartfire",(1,.022,.002),2.4,.18,.5)
pale = paint("Crystal",(1,.94,.79),.31,.15,.87)
gilt = [light,gold,brass,sun,gold,light,amber,gold]
quartz = [pale,glass,amber,light,glass,gold,pale,amber]
rig=mount("Gravity • contact 08 • break 11")
for n in range(48):
    t=min(n/8,1.)
    rig.location.z=.61*(1-.36*t-.64*t*t)-.15
    rig.keyframe_insert("location",frame=n)

def shape(name,coords,faces,palette,bevel=.004,scatter=False):
    pts=[Vector(v) for v in coords]
    center=sum(pts,Vector())/len(pts)
    mesh=bpy.data.meshes.new(name)
    mesh.from_pydata([p-center for p in pts],[],faces)
    mesh.update()
    o=mount(name,mesh)
    o.parent=rig
    for m in palette:
        mesh.materials.append(m)
    for i,f in enumerate(mesh.polygons):
        f.material_index=i%len(palette)
    if bevel:
        b=o.modifiers.new("Polish","BEVEL")
        b.segments=1
        b.width=bevel
        mesh.materials.append(sun if rng.random()<.4 else light)
        b.material=len(palette)
    # Pressure travels from the red keystone to the two wings. No piece moves or spins early.
    heart=name.startswith("Ruby")
    splinter=name in ("Spall","Lens")
    trim=name in ("Gilt rim","Swept edge","Back arc","Crest","Light seam","Bezel","Ruby vein")
    release=11 if heart else 13+int(abs(center.x)*.81+rng.random()*.49)
    direction=math.atan2(center.z+.29,center.x)+rng.uniform(-.91,.91)
    if scatter:
        direction=rng.uniform(-pi,pi)
    speed=rng.uniform(4.3,11.7) if scatter else rng.uniform(5.1,9.3)
    toward=rng.uniform(7,14) if rng.random()<.24 else rng.uniform(1.5,7)
    if heart:
        toward=rng.uniform(4,7)
        speed=6.9
        direction=(1.83 if center.z>-.21 else -1.19)
    elif splinter:
        speed=rng.uniform(.95,5.6)
        toward=rng.uniform(3.5,14.7)
    v=Vector((cos(direction)*speed,-toward,sin(direction)*speed*.78+.42))
    if splinter:
        v.z+=1.65
    if name=="Lens":
        v.y=-rng.uniform(10,14)
        v.x*=.58
    omega=Vector(tuple(rng.uniform(-6.3,6.3) for _ in range(3)))
    o.location=center
    o.rotation_euler=(0,0,0)
    for n in range(0,48):
        # Fast initial pressure, then ballistic motion in slow motion with drag.
        t=max(0,n-release)/24
        flight=.42*t+.15*(1-exp(-7*t))
        if heart:
            flight*=min(1,.14+6*t)
        travel=(1-exp(-.44*flight))/.44
        o.location=center+v*travel-Vector((0,0,2.75*flight**2))
        o.rotation_euler=omega*flight
        if n==0 or n>=release:
            # Slender gold seams burn out first. Leave the faceted volume and slow crystal spray.
            a,b=(.055,.30) if trim else (.27,.85) if not splinter and not scatter else (1.08,1.67)
            u=min(1,max(0,(t-a)/(b-a)))
            o.scale=(1-.9999*u*u*(3-2*u),)*3
            o.keyframe_insert("scale",frame=n)
            o.keyframe_insert("location",frame=n)
            o.keyframe_insert("rotation_euler",frame=n)
    return o

def point(x,z,d=0):
    # Elliptic curve of the front of the diadem.
    return Vector((x,-.76+.194*x*x+d,z))

def gem(name,base,tip,width,depth,palette=quartz,waist=.42):
    a,b=Vector(base),Vector(tip)
    axis=(b-a).normalized()
    side=Vector((axis.z,0,-axis.x)).normalized()
    high=side.cross(axis).normalized()
    mid=a.lerp(b,waist)
    rim=[mid+side*width*cos(j*pi/3)+high*depth*sin(j*pi/3) for j in range(6)]
    # Two solid cuts meet at the waist. Each has its own mass center and rotation after impact.
    for k,apex in enumerate([a,b]):
        faces=[(j,(j+1)%6,6) for j in range(6)]+[tuple(reversed(range(6)))]
        if k==1:
            faces=[f[::-1] for f in faces]
        shape(name,[*rim,apex],faces,palette[k:]+palette[:k],min(.006,width*.055))

def bar(name,a,b,w,h,palette=gilt):
    # Opposite oblique cuts on each side of the rail give the broken pieces pointed tips.
    tangent=(b-a).normalized()
    up=Vector((-tangent.z,0,tangent.x)).normalized()
    back=tangent.cross(up).normalized()
    pts=[p+up*w*cos(j*pi/3)+back*h*sin(j*pi/3)+
         tangent*(min((b-a).length*.38,w*1.15)*cos(j*pi/3)) for p in (a,b) for j in range(6)]
    faces=[(i,(i+1)%6,6+(i+1)%6,i+6) for i in range(6)]+[tuple(range(5,-1,-1)),tuple(range(6,12))]
    shape(name,pts,faces,palette,min(.003,w*.2))

def strand(name,fn,count,w,h,palette=gilt):
    ps=[fn(i/count) for i in range(count+1)]
    for a,b in zip(ps,ps[1:]):
        bar(name,a,b,w,h,palette)

def band_z(x):
    return -.606+.24*abs(x)+.045*x*x

def diadem():
    for sign in [-1,1]:
        for j in range(9):
            x1,x2=sign*j*.204,sign*(j+1)*.204
            a,b=point(x1,band_z(x1)),point(x2,band_z(x2))
            bar("Crystal arc",a,b,.144,.135,quartz if j%2==0 else [glass,pale,gold,glass,light,amber])
            gem("Faceted inlay",a+Vector((0,-.13,0)),b+Vector((0,-.13,0)),.085,.052,gilt)
        for offset in [-.144,.148]:
            strand("Gilt rim",lambda t:point(sign*1.84*t,band_z(1.84*t)+offset,-.076),10,.027,.031)
        # A pair of ogive-shaped openings flanks each prong.
        for j in (0,1):
            x=j*.84
            a,b=(.005,.962) if not j else (.986,1.913)
            def arc(t):
                u=a+(b-a)*t
                return point(sign*u,band_z(u)+.115+(.853 if not j else .73)*(1-t)**3+
                             (.748 if not j else .368)*t**3,-.015)
            strand("Crest",arc,7,.055,.051)
            strand("Light seam",lambda t:arc(t)+Vector((0,-.053,.064)),7,.011,.013,[light,sun])
            p=point(sign*(x+.48),band_z(x+.48)+.15,-.071)
            gem("Rosette",p-Vector((0,0,.18)),p+Vector((.075*sign,0,.29)),.099,.084)
            gem("Spark",p+Vector((0,-.115,-.125)),p+Vector((.042*sign,-.115,.178)),.045,.034,[sun,gold,light])
        # Glimpses of the inner curved gold hoop between the front facets.
        strand("Back arc",lambda t: Vector((sign*1.8*t,.89-.81*t*t,-.18+.146*t*t)),8,.025,.037,[brass,gold,brass,amber])
    for j in range(-2,3):
        i=abs(j)
        sign=-1 if j<0 else 1
        x=.816*j
        p=point(x,band_z(x),-.085)
        peak=Vector((sign*[0,1.091,2.208][i],p.y+.275,[1.36,1.112,.945][i]))
        width=[.366,.246,.19][i]
        foot=p-Vector((0,0,[.34,.197,.137][i]))
        gem("Spear",foot,peak,width,.194,quartz,.426)
        # The split contours around each central shaft keep the silhouette sharp and readable.
        for lane in (-1,1):
            q=p+Vector((lane*width*.22,-.125,-.133))
            m=foot.lerp(peak,.46)+Vector((lane*width*1.12,-.061,0))
            strand("Swept edge",lambda t:q.lerp(m,t)+Vector((lane*.036*sin(t*pi),0,0)),3,.034,.028)
            strand("Swept edge",lambda t:m.lerp(peak,t)+Vector((-lane*width*.34*sin(t*pi),0,0)),4,.022,.025)
        gem("Shaft",p+Vector((0,-.21,-.09)),peak+Vector((0,-.039,0)),width*.38,.061,
            [light,amber,sun,gold,glass,pale],.37)
        if i:
            gem("Heel",p+Vector((0,-.18,-.24)),p+Vector((sign*.143,-.18,.435)),width*.66,.103)
    gem("Seal",point(0,-1.04,-.274),point(0,.645,-.274),.369,.155,gilt,.5)
    gem("Ruby",point(0,-.94,-.449),point(0,.516,-.449),.268,.143,[ruby,hot,ruby2,ruby,hot,ruby],.52)
    gem("Ruby vein",point(0,-.763,-.588),point(0,.309,-.588),.043,.026,[hot,ruby,hot,light])
    for sign in (-1,1):
        p=point(0,-1.055,-.466)
        q=point(.371*sign,-.191,-.466)
        r=point(0,.667,-.402)
        for a,b in [(p,q),(q,r)]:
            bar("Bezel",a,b,.024,.028,[gold,sun,light,brass])
    # Small shards begin inside the opaque sections, then scatter independently.
    for i in range(97):
        x=rng.uniform(-1.74,1.74)
        a=point(x,band_z(x),.028)
        length=rng.uniform(.033,.164)
        shape("Chips",[a+Vector(tuple(length*rng.uniform(-.44,.44) for _ in range(3))) for _ in range(3)]+
              [a+Vector((.024,0,length))],[(0,1,2),(1,0,3),(2,1,3),(0,2,3)],
              [light,gold,glass,sun] if i%3 else [pale,brass,glass,light],.001,True)
    # Tapered, double-ended cuts fly from inside the broken band, with real depth and different axes.
    for i in range(93):
        lens=i>=77
        x=rng.uniform(-.54,.54) if lens else rng.uniform(-1.46,1.46)
        c=point(x,band_z(x),.048)
        axis=Vector((1,.1,rng.uniform(-.18,.18)+(.29 if x>0 else -.29))).normalized()
        l=rng.uniform(.27,.383) if lens else rng.uniform(.103,.315)
        w=l*rng.uniform(.16,.34)
        rim=[c+Vector((-.018*sin(j*1.2566),w*.71*cos(j*1.2566),w*sin(j*1.2566))) for j in range(5)]
        pts=rim+[c-axis*l,c+axis*.61*l+Vector((0,-.025,.011))]
        faces=[(j,5,(j+1)%5) for j in range(5)]+[(j,(j+1)%5,6) for j in range(5)]
        shape("Lens" if lens else "Spall",pts,faces,[glass,light,amber,pale,gold,pale,glass,brass,sun,amber],.002,True)

def studio():
    camera=mount("Contact",bpy.data.cameras.new("Contact"))
    scene.camera=camera
    camera.location=(0,-10.8,1.41)
    camera.rotation_euler=(Vector((0,0,.02))-camera.location).to_track_quat("-Z","Y").to_euler()
    camera.data.lens=55
    for name,pos,color,power,w,h in [
        ("Vault",(-2,-3,4),(1,.94,.85),510,4,.74),
        ("Cut",(3,-2.2,2.1),(1,.72,.36),350,.56,4),
        ("Rim",(-1.35,2.3,2.62),(1,.79,.41),770,2.8,1.4),
        ("Under",(0,-1.86,-2.46),(1,.24,.039),225,4,.33),
        ("Amber",(4,.5,-.22),(1,.45,.081),620,1.3,3),
        ("Front",(-.96,-6,1.3),(1,.91,.69),140,.32,4)]:
        lamp=mount(name,bpy.data.lights.new(name,'AREA'))
        lamp.location=pos
        lamp.rotation_euler=(-lamp.location).to_track_quat("-Z","Y").to_euler()
        lamp.data.color=color
        lamp.data.energy=power*.29
        lamp.data.shape='RECTANGLE'
        lamp.data.size=w
        lamp.data.size_y=h

def fingerprint(file):
    return sha256(file.read_bytes()).hexdigest()

def run():
    parser=argparse.ArgumentParser()
    parser.add_argument("--probe",type=int,nargs="+")
    parser.add_argument("--cpu",action="store_true")
    parser.add_argument("--author",action="store_true")
    parser.add_argument("--render",action="store_true")
    args=parser.parse_args(sys.argv[sys.argv.index("--")+1:])
    if args.probe and (args.author or args.render):
        parser.error("Keep probes separate from the editable scene and its validated output")
    if args.author or args.probe:
        diadem()
        studio()
        scene.frame_set(8)
        if args.author:
            if SOURCE.exists():
                raise FileExistsError("Save a new master explicitly to protect creator changes")
            bpy.context.preferences.filepaths.save_version=0
            bpy.ops.wm.save_as_mainfile(filepath=str(SOURCE),compress=True)
    elif args.render:
        bpy.ops.wm.open_mainfile(filepath=str(SOURCE),load_ui=False,use_scripts=False)
    s=bpy.context.scene
    if not args.cpu:
        prefs=bpy.context.preferences.addons["cycles"].preferences
        for driver in ("OPTIX","CUDA"):
            try:
                prefs.compute_device_type=driver
                prefs.refresh_devices()
                for dev in prefs.devices:
                    dev.use=dev.type==driver
                if any(d.use for d in prefs.devices):
                    s.cycles.device="GPU"
                    break
            except (ValueError,TypeError):
                continue
    print("Device",s.cycles.device,"objects",len(s.objects))
    if args.probe:
        s.cycles.samples=3
        s.render.resolution_percentage=75
        for n in args.probe:
            s.frame_set(n)
            s.render.filepath=str(CACHE/f"Probe{n}.png")
            bpy.ops.render.render(write_still=True)
    elif args.render:
        if (s.render.fps,s.render.fps_base,s.frame_start,s.frame_end,s.frame_step,s.render.resolution_percentage,
            s.render.resolution_x,s.render.resolution_y)!=(24,1,0,47,1,100,1280,720):
            raise ValueError("Check edited frame settings")
        s.render.image_settings.file_format='PNG'
        s.render.image_settings.color_mode='RGBA'
        s.render.film_transparent=True
        s.render.use_overwrite=True
        s.render.use_file_extension=True
        before=fingerprint(SOURCE)
        with tempfile.TemporaryDirectory(dir=CACHE,prefix="Rendering-") as tmp:
            batch=Path(tmp)
            s.render.filepath=str(batch/"Crystal")
            if 'FINISHED' not in bpy.ops.render.render(animation=True) or before!=fingerprint(SOURCE):
                raise RuntimeError("Incomplete or stale geometry pass")
            files=[batch/f"Crystal{i:04d}.png" for i in range(48)]
            for file in files:
                with file.open("rb") as stream:
                    header=stream.read(26)
                if (header[:8]!=b"\x89PNG\r\n\x1a\n" or header[25]!=6 or
                        header[16:24]!=bytes.fromhex("00000500000002d0")):
                    raise ValueError("Expected a 1280x720 RGBA frame")
            record=dict(source=before,tool=fingerprint(Path(__file__)),objects=len(s.objects),
                        frames=[fingerprint(f) for f in files])
            receipt=batch/"Crystal.json"
            receipt.write_text(json.dumps(record,indent=2),encoding="utf8")
            for item in files+[receipt]:
                item.replace(CACHE/item.name)

run()
