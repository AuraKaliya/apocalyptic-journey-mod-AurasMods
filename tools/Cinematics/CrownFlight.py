"""One crown, one physical take. The lower tip stops before the crest pitches forward."""
import argparse
from hashlib import sha256
import json
from math import sin,cos,pi,exp,radians
from pathlib import Path
import sys
from random import Random
import bpy
from mathutils import Vector,Euler
from bpy_extras.object_utils import world_to_camera_view

ROOT=Path(__file__).resolve().parents[2]
MC=ROOT/'src/resource/Terrias/GUI/Masters/SkillCinematics/Crown'
D3=MC/'Motion'
D4=MC/'Finish'
CACHE=ROOT/'build/Cinematics/CrownFinish'
W,H=1920,1080
if not bpy.app.background:raise RuntimeError('Background rendering only')
p=argparse.ArgumentParser()
op=p.add_mutually_exclusive_group(required=True)
op.add_argument('--author',action='store_true')
op.add_argument('--proof',nargs='+',type=int)
op.add_argument('--frames',nargs=2,type=int)
p.add_argument('--cpu',action='store_true')
args=p.parse_args(sys.argv[sys.argv.index('--')+1:])
TARGET=D4/'Crown.blend'
def digest(p):return sha256(p.read_bytes()).hexdigest()
def load(p):return json.loads(p.read_text('utf-8-sig'))
def ramp(x):
    u=max(0,min(1,x))
    return u*u*(3-2*u)
base=D3/'Collapse.blend'
uid=digest(base)
if uid!=load(D3/'Takes.json')['geometry']:raise ValueError('Different accepted source')
if args.author and TARGET.exists():raise FileExistsError('Preserve edited source')
bpy.ops.wm.open_mainfile(filepath=str(base if args.author or args.proof else TARGET))
scene=bpy.context.scene
rig=next(o for o in scene.objects if o.name.startswith('Axial descent'))
body=sorted([o for o in scene.objects if o.get('mass_layer')=='body'],key=lambda o:o.name)
crown=next(o for o in body if o.name=='Crest • sun spear')
heart=next(o for o in body if o.name=='Heart • high')
foot=next(o for o in body if o.name=='Heart • low')
assert len(body)==23
prisms=[o for o in scene.objects if o.name.startswith('Near shard')]
assert len(prisms)==8
def pose(o,f,location,rotation):
    o.location=location
    o.rotation_euler=rotation
    for prop in ['location','rotation_euler']:
        o.keyframe_insert(prop,frame=f)
def linear(o):
    for layer in o.animation_data.action.layers:
        for strip in layer.strips:
            for group in strip.channelbags:
                for curve in group.fcurves:
                    if curve.data_path!='hide_render':
                        for key in curve.keyframe_points:key.interpolation='LINEAR'
def metal(label,col,bright,metallic=.59,roughness=.129):
    m=bpy.data.materials.new(label)
    if not m.node_tree:m.use_nodes=True
    g=m.node_tree
    node=g.nodes.get("Principled BSDF")
    for name,v in [('Base Color',(*col,1)),('Roughness',roughness),('Metallic',metallic),
                   ('Emission Color',(*col,1)),('Emission Strength',bright),
                   ('Coat Weight',.37),('Coat Roughness',.08)]:
        node.inputs[name].default_value=v
    return m

def facets():
    # Keel, table and two offset girdles. The outer facets catch the light
    # in succession as the crystal rolls toward and past the lens.
    mats=[bpy.data.materials[n] for n in ['Honeyed edge','Amber core','Fresh cut • bright','Dormant brass','Broken gilt']]
    mats.extend([metal('Warm caustic',(1,.863,.59),2.6),
                 metal('Bright honey',(1,.533,.147),1.24),
                 metal('Clouded topaz',(.535,.144,.036),.415),
                 metal('Ochre in shade',(.138,.025,.006),.19)])
    # Initial point, drift, velocity towards the camera, length and width,
    # initial inclination, angular velocity about the lens axis, release frame.
    paths=[
        ((-110,-100,105),(-251,340),3010,140,19,.8,1.53,27),
        (( 92,-63,43),(339,275),3070,120,19,-.7,-2.57,28),
        ((-110,-60,32),(-134,278),2540,117,16,.38,-2.49,28),
        ((-48,-43,79),(-534,429),2610,99,15,.11,-3.,27),
        (( 140,-90,141),(380,426),2160,92,13,.2,3.,29),
        (( 27,-60,105),(-297,229),2480,193,23,1.73,-1.51,30),
        ((-64,-40,67),(-260,512),2290,96,14,1.3,4.,28),
        (( 81,-35,121),(399,97),2240,95,16,.22,1.1,31)]
    for i,(o,params) in enumerate(zip(sorted(prisms,key=lambda el:el.name),paths)):
        start,drift,v,length,width,yaw,spin,release=params
        rng=Random(1945+i)
        o.animation_data_clear()
        points=[]
        edges=6
        for row,(h,radius) in enumerate([(-.18,.81),(.059,1.),(.264,.601)]):
            for j in range(edges):
                a=j*2*pi/edges+.13*row
                r=radius*width*rng.uniform(.865,1.092)
                points.append((r*cos(a),r*.72*sin(a),length*(h+rng.uniform(-.057,.057))))
        points.extend([(width*.51,-width*.24,.541*length),(-width*.37,width*.15,-.51*length)])
        faces=[];slots=[]
        for j in range(edges):
            k=(j+1)%edges
            for a in [0,6]:
                faces.extend([(a+j,a+k,a+6+j),(a+6+j,a+k,a+6+k)])
                slots.extend([rng.choice([0,1,2,3,4,5,7]),rng.choice([1,2,3,5,6,7,8])])
            faces.extend([(12+j,12+k,18),(k,j,19)])
            slots.extend([[4,2,7,0,6,5][j],[2,1,4,8,6,3][j]])
        d=bpy.data.meshes.new('Gauntlet %d'%i)
        d.from_pydata(points,[],faces)
        for mat in mats:d.materials.append(mat)
        for face,slot in zip(d.polygons,slots):face.material_index=slot
        d.update()
        o.data=d
        o['release']=release
        o['kind']='flyby'
        o['local_origin']=start
        o['impulse']=(drift[0],-v,drift[1])
        o['angular']=(.54,spin,3.12)
        o.hide_render=True;o.keyframe_insert('hide_render',frame=release-1)
        o.hide_render=False;o.keyframe_insert('hide_render',frame=release)
        for f in range(release,96):
            t=(f-release)/48
            dist=.63*t+.105*(1-exp(-6*t))
            x,y,z=start
            # A distinct trajectory for each piece, with perspective acceleration.
            pos=(x+drift[0]*dist,y-v*dist,z+drift[1]*dist-620*dist*dist)
            theta=(.51*sin(.91*i+3.11*dist),yaw+spin*dist,.17+3.12*dist)
            pose(o,f,pos,theta)
        linear(o)


# A short focal length makes the sweep of the rear band legible during the fall.
# Pivot and camera are in world space. The camera looks along +Y, Z is up.
pivot=Vector((0,-68,-109))
def attitude(f):
    u=min(f/13,1.)
    fall=.25*u+.75*u*u
    depth=262*(1.-fall)
    pitch=-6.+11.*fall+64.*min(1,max(0,(f-13)/12))**1.42
    a=Euler((radians(pitch),radians(-2.1*(1-fall)+2.8*ramp((f-13)/12)),radians(1.6*fall)))
    tip=Vector((0,depth-68,221*(1.-fall)-109))
    return a,tip
def place_piece(o):
    minor=o['mass_layer']=='splinter'
    r=max(25,24+(o['release']-16))
    o['release']=r
    start=Vector(o['local_origin'])
    vel=Vector(o['impulse'])
    spin=Vector(o['angular'])
    o.animation_data_clear()
    if minor:
        o.hide_render=True;o.keyframe_insert('hide_render',frame=r-1)
        o.hide_render=False;o.keyframe_insert('hide_render',frame=r)
    prev=None
    for f in range(r if minor else 0,96):
        orient,tip=attitude(min(f,r))
        q=orient.to_quaternion()
        pivoted=tip+q@(start-pivot)
        t=max(0,(f-r)/48)
        tau=.48*t+.105*(1-exp(-10*t))
        distance=(1-exp(-.41*tau))/.41
        acceleration=Vector((0,0,-655*tau*tau))
        # Vertical angular momentum carries the prongs over the contact point.
        v=Vector((vel.x*1.19,vel.y,vel.z))
        if not minor:
            v.y-=345
            if o['section']=='point':v.z-=418
        pos=pivoted+v*distance+acceleration
        rot=Euler(spin*tau).to_quaternion()@q
        if o in (heart,foot):
            # As the band shears away, both halves of the garnet stay on the
            # same trajectory. The cut only opens as the stone skims the lens.
            centre=Vector((0,-88,54))
            rot=Euler((-1.21*ramp(t/.51),1.59*t+.29*t*t+.44*ramp((t-.617)/.445),-.08*sin(t*5))).to_quaternion()@q
            # Roll the long cleavage axis through the key, revealing depth.
            rot=rot@Euler((0,0,1.42*ramp((t-.465)/.625))).to_quaternion()
            offset=Vector((0,0,(1 if o==heart else -1)*14*ramp((t-.53)/.49)))
            path=Vector((34*t+162*t*t,-1090*t,136*(1-exp(-t*4.6))-53*t*t))
            pos=tip+q@(centre-pivot)+path+rot@(start-centre+offset)
            if o==heart:
                spin_off=ramp((t-.605)/.363)
                rot=rot@Euler((.048*spin_off,.129*spin_off,-.067*spin_off)).to_quaternion()
        if f==r:o['first']=tuple(pivoted)
        prev=rot.to_euler('XYZ',prev) if prev else rot.to_euler()
        pose(o,f,pos,prev)
    linear(o)

def choreograph():
    for face in heart.data.polygons:
        mats=heart.data.materials
        if mats[face.material_index].name=='Oxblood lining':
            assert mats.find('Red hot cleavage')>=0
            face.material_index=mats.find('Red hot cleavage')
    cam=scene.camera
    for o in (cam,cam.data,rig):
        o.animation_data_clear()
    rig.name='Axial descent • fulcrum'
    rig.location=(0,0,0);rig.rotation_euler=(0,0,0)
    for marker in list(scene.timeline_markers):scene.timeline_markers.remove(marker)
    for f,name in [(0,'Drop'),(13,'Tip locks'),(20,'Tilt'),(24,'Fault'),(27,'Break'),(54,'Garnet'),(82,'Embers')]:
        scene.timeline_markers.new(name,frame=f)
    for f in range(96):
        u=min(f/13,1.)
        fall=.25*u+.75*u*u
        cam.location=(0,-1650,104-9*ramp((f-13)/12)+20*ramp((f-18)/7)-81*ramp((f-25)/12))
        cam.data.lens=36*1650/920*(.498+.156*fall-.019*ramp((f-16)/9)+.168*ramp((f-25)/6)-.139*ramp((f-31)/16))
        cam.keyframe_insert('location',frame=f)
        cam.data.keyframe_insert('lens',frame=f)
    linear(cam);linear(cam.data)
    for piece in list(scene.objects):
        if 'mass_layer' in piece and piece not in prisms:
            place_piece(piece)
    facets()
    for o in scene.objects:
        if o.type=='LIGHT' and o.data.animation_data:
            o.data.animation_data_clear()
            for f,p in [(0,0),(12,8000),(13,236000),(18,43000),(23,310000),(26,1850000),(31,295000),(44,0)]:
                o.data.energy=p
                o.data.keyframe_insert('energy',frame=f)
    # Narrow travelling reflections tie the flash to the descending ring.
    for sign in (-1,1):
        light=bpy.data.lights.new('Grazing ivory','AREA')
        light.shape='RECTANGLE';light.size=70;light.size_y=540
        light.color=(1,.87,.67)
        lamp=bpy.data.objects.new('Falling rim',light)
        scene.collection.objects.link(lamp)
        for f,power in [(0,240000),(12,680000),(19,720000),(25,1700000),(31,740000),(45,320000),(72,0)]:
            lamp.location=(sign*(630-310*ramp(f/20)),120-300*ramp(f/20),645-611*ramp(f/28))
            lamp.rotation_euler=(Vector((0,0,112))-lamp.location).to_track_quat('-Z','Y').to_euler()
            lamp.keyframe_insert('location',frame=f)
            lamp.keyframe_insert('rotation_euler',frame=f)
            light.energy=power
            light.keyframe_insert('energy',frame=f)
    scene['source']=uid
    scene.frame_set(19)
    scene.render.resolution_x=W;scene.render.resolution_y=H
    scene.cycles.samples=12

if args.author or args.proof:
    choreograph()
    if args.author:
        D4.mkdir(exist_ok=True)
        bpy.context.preferences.filepaths.file_preview_type='NONE'
        bpy.ops.wm.save_as_mainfile(filepath=str(TARGET),compress=True)
        print('Saved',TARGET,digest(TARGET))
else:
    assert scene['source']==uid

if not args.author:
    fstart,fend=args.frames or (0,95)
    assert 0<=fstart<=fend<=95
    output=CACHE/('Proof' if args.proof else 'Geometry')
    output.mkdir(parents=True,exist_ok=True)
    scene.cycles.device="CPU"
    if not args.cpu:
        cfg=bpy.context.preferences.addons["cycles"].preferences
        for family in ("OPTIX","CUDA"):
            try:
                cfg.compute_device_type=family
                cfg.refresh_devices()
                for d in cfg.devices:d.use=d.type==family
                if any(d.use for d in cfg.devices):
                    scene.cycles.device="GPU"
                    break
            except (ValueError,TypeError):
                continue
    scene.render.resolution_percentage=45 if args.proof else 100
    scene.cycles.samples=4 if args.proof else 12
    hashid=digest(TARGET) if not args.proof else 'proof'
    for frame in args.proof or range(fstart,fend+1):
        scene.frame_set(frame)
        bpy.context.view_layer.update()
        assert 0<=frame<=95
        file=output/f'{frame:03d}.png'
        scene.render.filepath=str(file)
        info=dict(frame=frame,fps=48,source=hashid,engine=scene.cycles.device,samples=scene.cycles.samples,
                  rig=list(rig.location),lens=scene.camera.data.lens,pieces=[],grains=0)
        for piece in scene.objects:
            if 'mass_layer' not in piece:continue
            is_chip=piece['mass_layer']=='splinter'
            if is_chip:
                if piece.hide_render:continue
                info['grains']+=1
                if piece.get('kind')!='flyby':continue
            center=world_to_camera_view(scene,scene.camera,piece.matrix_world.translation)
            row=dict(name=piece.name,section=piece.get('section','flyby'),projected=[center.x,1-center.y,center.z],
                     release=piece['release'],position=list(piece.location),angle=list(piece.rotation_euler),
                     travel=(piece.location-Vector(piece.get('first',piece['local_origin']))).length)
            if piece in (crown,heart,foot) or is_chip or (frame<=25 and piece['mass_layer']=='body'):
                pts=[world_to_camera_view(scene,scene.camera,piece.matrix_world@v.co) for v in piece.data.vertices]
                row['bounds']=[min(pt.x for pt in pts),1-max(pt.y for pt in pts),max(pt.x for pt in pts),1-min(pt.y for pt in pts)]
                if piece==crown:
                    apex=max(pts,key=lambda pt:pt.y)
                    row['apex']=[apex.x,1-apex.y,apex.z]
                if piece in (heart,foot):
                    tip=min(pts,key=lambda pt:pt.y)
                    row['lowest']=[tip.x,1-tip.y]
            info['pieces'].append(row)
        bpy.ops.render.render(write_still=True)
        info['sha256']=digest(file)
        file.with_suffix('.json').write_text(json.dumps(info,ensure_ascii=False,indent=1),encoding='utf8')
        print('FRAME',frame,info['grains'],file,flush=True)
