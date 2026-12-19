"""Blender background authoring and rendering of the independent crown element."""
import argparse
import hashlib
import json
from uuid import uuid4
from math import sin, cos, pi, exp
from pathlib import Path
from random import Random
import sys

import bpy
from mathutils import Vector

root = Path(__file__).resolve().parents[2]
master = root / "src/resource/Terrias/GUI/Masters/SkillCinematics/Crown/Regalia.blend"
cache = root / "build/Cinematics/Crown"
parser = argparse.ArgumentParser()
parser.add_argument("--author", action="store_true", help="explicitly regenerate the editable scene")
parser.add_argument("--render", action="store_true")
parser.add_argument("--frame", type=int, default=11)
args = parser.parse_args(sys.argv[sys.argv.index("--")+1:])
if not bpy.app.background:
    raise RuntimeError("Only run on a background instance")
rand = Random(6679)
TAU = 2*pi
Z = Vector((0,0,1))

def material(name, rgb, metal, glow):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    shader = m.node_tree.nodes.get("Principled BSDF")
    shader.inputs["Base Color"].default_value = (*rgb, 1)
    shader.inputs["Roughness"].default_value = .172
    shader.inputs["Metallic"].default_value = metal
    shader.inputs["Emission Color"].default_value = (*rgb, 1)
    shader.inputs["Emission Strength"].default_value = glow
    m.diffuse_color = (*rgb, 1)
    return m

def mount(name, data):
    obj = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(obj)
    return obj

def point(a, r, z):
    return Vector((sin(a)*r, -cos(a)*r, z))

def fragment(name, vertices, faces, palette, bevel=0):
    pivot = sum(vertices, Vector()) / len(vertices)
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata([v-pivot for v in vertices], [], faces)
    mesh.update()
    obj = mount(name, mesh)
    obj.parent = spin
    for m in palette:
        mesh.materials.append(m)
    for i, face in enumerate(mesh.polygons):
        face.material_index = i % len(palette)
    if bevel:
        mod = obj.modifiers.new("Burnished rim", "BEVEL")
        mod.width, mod.segments = bevel, 2
    # All pieces stay locked to the turning crown until the stress wave reaches them.
    start = rand.randint(17,21)
    radial = Vector((pivot.x,pivot.y,0)).normalized()
    impulse = (radial * rand.uniform(1.7,5.8) + radial.cross(Z)*rand.uniform(-2,2)
               + Z * (rand.uniform(-1,5.4) + pivot.z*2.7))
    omega = Vector([rand.uniform(-7,7) for _ in range(3)])
    for f in [1,start,*range(start+1,61)]:
        t = max(0, (f-start)/30)
        obj.location = pivot + impulse*((1-exp(-.38*t))/.38) - Z*4.905*t*t
        obj.rotation_euler = omega*t
        obj.keyframe_insert("location", frame=f)
        obj.keyframe_insert("rotation_euler", frame=f)

def lance(name, angle, base, top, width, depth, palette, heart=.42, r=1.36, flare=.08):
    middle = base+(top-base)*heart
    p = point(angle,r+flare*heart,middle)
    side = point(angle+pi/2,width,0)
    front = point(angle,depth,0)
    pts = [point(angle,r,base), p+side,p+front,p-side,p-front,point(angle,r+flare,top)]
    faces = [(0,i,1+i%4) for i in range(1,5)] + [(5,1+i%4,i) for i in range(1,5)]
    fragment(name,pts,faces,palette,.005)

def band(name,a,b,r,z1,z2,thickness,palette):
    points = [point(q,x,z) for q in (a,b) for x,z in
              ((r,z1),(r+thickness,z1),(r+thickness,z2),(r,z2))]
    faces = [(i, i+4,4+(i+1)%4,(i+1)%4) for i in range(4)]
    fragment(name,points,faces+[(0,1,2,3),(7,6,5,4)],palette,.009)

def fillet(name, path, radius, palette):
    rings = []
    for i, p in enumerate(path):
        tangent = (path[min(i+1,len(path)-1)]-path[max(i-1,0)]).normalized()
        normal = tangent.cross(Z).normalized()
        for j in range(5):
            theta = j*TAU/5
            rings.append(p+radius*(normal*cos(theta)+normal.cross(tangent)*sin(theta)))
    faces = [(i+j,i+(j+1)%5,i+5+(j+1)%5,i+5+j) for i in range(0,len(rings)-5,5) for j in range(5)]
    fragment(name,rings,faces,palette)

def studio():
    global spin
    bpy.ops.wm.read_factory_settings(use_empty=True)
    s = bpy.context.scene
    spin = mount("Solstice",None)
    for f, angle, drop in [(1,-.23,.51),(12,-.052,.04),(17,0,0),(24,.07,-.05),(60,.36,-.27)]:
        spin.rotation_euler = (.065, .015,angle)
        spin.location.z = drop
        spin.keyframe_insert("rotation_euler", frame=f)
        spin.keyframe_insert("location", frame=f)
    leaf = material("Champagne",(1,.68,.205),.89,.14)
    bronze = material("Old gold",(.44,.118,.014),.88,.06)
    gold = material("Sun gold",(.97,.435,.04),.84,.09)
    ivory = material("White gold",(1,.86,.55),.87,.21)
    fire = material("Sunlight",(1,.477,.055),.5,3.1)
    blood = material("Wine enamel",(.185,.0013,.011),.6,.13)
    garnet = material("Garnet",(.63,.0001,.005),.69,.19)
    ember = material("Fireheart",(1,.006,.001),.63,1.3)
    step = TAU/12
    for j in range(36):
        a,b = (j-.5)*step/3,(j+.5)*step/3
        band("Diadem",a,b,1.245,-.54,-.215,.115,[bronze,leaf,blood,gold])
        for z in [-.56,-.27]:
            band("Gilt",a,b,1.29,z,z+.061,.113,[gold,ivory,leaf])
    for j in range(12):
        a=j*step
        royal = j==0
        high = 1.5 if royal else (.99 if j%2==0 else .69)
        lance("Spire",a,-.625,high,.258,.133,[bronze,leaf,gold,ivory],.38,1.36,.38)
        lance("Needle",a,-.29,high+.12,.065,.073,[ivory,gold,fire,leaf],.46,1.52,.28)
        lance("Thorn",a+step/2,-.37,.47,.096,.075,[leaf,bronze,gold,ivory],.52,1.35,.19)
        for k in [-1,1]:
            lance("Iris",a+.078*k,-.18,high*.71,.084,.055,[bronze,leaf,ivory,gold],.55,1.45,.19)
            sample=[i/9 for i in range(10)]
            path=[point(a+step*k*.5*u,1.43+.13*u,-.49+.78*u**2) for u in sample]
            fillet("Gothic arch", path,.043,[leaf,bronze,ivory,gold])
            path=[point(a+step*k*.5*u,1.465+.075*u,.27-.72*sin(u*pi/2)) for u in sample]
            fillet("Cusp",path,.025,[gold,leaf,ivory])
        lance("Pendant",a,-1.19 if royal else -.77,.63 if royal else .31,
              .318 if royal else .19,.11,[ivory,gold,leaf,bronze],.48,1.47,.18)
        lance("Jewel",a,-.98 if royal else -.61,.387 if royal else .16,
              .232 if royal else .107,.098,[garnet,ember,blood,garnet,ember,blood],.49,1.595,.139)
        lance("Gleam",a,-.58,-.091,.041,.022,[fire,ivory],.47,1.74,.043)
        for k in (-1,1):
            path = []
            for n in range(13):
                u=n/12
                path.append(point(a+k*(.01+.19*u), 1.72+.045*u, -(.99 if royal else .64)+(.96 if royal else .65)*u**.62))
            fillet("Mandorla",path,.018,[leaf,ivory,fire,bronze])
            path=[point(a+k*(.06+.077*sin(u*pi)),1.65+.085*u, high*.02+high*.62*u) for u in sample]
            fillet("Trefoil",path,.018,[gold,ivory,leaf])
            lance("Dust",a+k*.135,-.25,-.09,.036,.03,[leaf,fire,ivory],.43,1.675,.028)
        lance("Light",a,.34 if royal else .124,high,.027,.024,[fire,leaf,ivory],.52,1.695,.137)
    camera=mount("Portrait",bpy.data.cameras.new("Portrait"))
    camera.location=(0,-10,2.85)
    camera.rotation_euler=(Vector((0,0,.05))-camera.location).to_track_quat("-Z","Y").to_euler()
    camera.data.lens=43
    s.camera=camera
    for name,x,y,z,color,power,size in [
        ("Skylight",-3,-4,5,(1,.89,.72),620,3.5), ("Crimson",4,-1,.2,(1,.07,.015),610,3),
        ("Rim",-1,2,3,(1,.5,.09),1100,2), ("Blade",2,-4,2,(1,.89,.65),240,1),
        ("Reflection",0,-3,-2,(1,.28,.044),165,1.3)]:
        light=mount(name,bpy.data.lights.new(name,"AREA"))
        light.location=(x,y,z)
        light.rotation_euler=(-light.location).to_track_quat("-Z","Y").to_euler()
        light.data.color=color
        light.data.energy=power*.34
        light.data.size=size
    world=s.world=bpy.data.worlds.new("Reflections")
    world.color=(.074,.019,.012)
    s.view_settings.view_transform='AgX'
    s.view_settings.look='AgX - Very High Contrast'
    s.view_settings.exposure=-.25
    s.render.engine='CYCLES'
    s.cycles.samples=6
    s.cycles.max_bounces=3
    s.cycles.use_denoising=True
    s.render.resolution_x,s.render.resolution_y=1280,720
    s.render.resolution_percentage=100
    s.render.fps=30
    s.render.image_settings.file_format='PNG'
    s.render.image_settings.color_mode='RGBA'
    s.render.film_transparent=True
    s.frame_start,s.frame_end=1,60
    s.frame_set(11)
    s.render.filepath="//../../../../../../../build/Cinematics/Crown/"
    bpy.context.preferences.filepaths.save_version=0
    bpy.ops.wm.save_as_mainfile(filepath=str(master))

def digest(file):
    with file.open("rb") as stream:
        return hashlib.file_digest(stream,"sha256").hexdigest()

def dependencies():
    return {"source":digest(master), "generator":digest(Path(__file__))}

before = None if args.author or not master.exists() else dependencies()
if args.author or not master.exists():
    studio()
else:
    bpy.ops.wm.open_mainfile(filepath=str(master), load_ui=False, use_scripts=False)
scene=bpy.context.scene
options=bpy.context.preferences.addons['cycles'].preferences
for driver in ('OPTIX','CUDA'):
    try:
        options.compute_device_type=driver
        options.refresh_devices()
        for device in options.devices:
            device.use=device.type==driver
        if any(d.use for d in options.devices):
            scene.cycles.device='GPU'
            break
    except (ValueError,TypeError):
        continue
cache.mkdir(parents=True,exist_ok=True)
print("Device",scene.cycles.device,"Objects",len(scene.objects))
if args.render:
    before = before or dependencies()
    if (scene.frame_start,scene.frame_end,scene.frame_step,scene.render.fps,scene.render.fps_base)!=(1,60,1,30,1):
        raise ValueError("Expected 60 continuous frames at 30 fps")
    # A per-invocation name prevents a format change or an interrupted write from
    # promoting any previous PNG into a fresh source receipt.
    prefix=uuid4().hex+"-"
    scene.render.use_overwrite=True
    scene.render.use_multiview=False
    scene.render.use_file_extension=True
    scene.render.use_border=False
    scene.render.resolution_x,scene.render.resolution_y=1280,720
    scene.render.resolution_percentage=100
    scene.render.image_settings.file_format='PNG'
    scene.render.image_settings.color_mode='RGBA'
    scene.render.film_transparent=True
    scene.render.filepath=str(cache/prefix)
    scene.render.use_persistent_data=True
    if "FINISHED" not in bpy.ops.render.render(animation=True) or dependencies()!=before:
        raise ValueError("Incomplete render or changed source")
    files=[cache/f"{prefix}{n:04d}.png" for n in range(1,61)]
    for file in files:
        with file.open("rb") as stream:
            header=stream.read(26)
        if header[:8]!=b"\x89PNG\r\n\x1a\n" or header[25]!=6 or header[16:24]!=bytes.fromhex("00000500000002d0"):
            raise ValueError(f"Unexpected image in render pass: {file}")
    stamp={**before,"frames":[digest(file) for file in files]}
    for n,file in enumerate(files,1):
        file.replace(cache/f"{n:04d}.png")
    (cache/"Source.json").write_text(json.dumps(stamp,indent=2),encoding="utf-8")
else:
    scene.frame_set(args.frame)
    scene.render.filepath=str(cache/"Probe.png")
    bpy.ops.render.render(write_still=True)
