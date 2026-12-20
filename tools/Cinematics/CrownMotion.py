"""Author and render a moving, fractured diadem. Blender 5.2, background only.

Coordinates in the cutting patterns are measured on the accepted frontal design
with a 1000 unit width. The map describes the exterior enamel, not a movie layer.
An annular wall, layered fracture faces, back surfaces, prongs and a cut jewel
are independent solids. The pieces travel and turn in perspective.
"""
from math import pi, exp, cos, sin, sqrt, atan2, radians
from pathlib import Path
from random import Random
import argparse
import sys
import json
import hashlib

import bpy
from mathutils import Vector, Euler
from mathutils.geometry import tessellate_polygon
from bpy_extras.object_utils import world_to_camera_view

ROOT = Path(__file__).resolve().parents[2]
MASTER = ROOT / "src/resource/Terrias/GUI/Masters/SkillCinematics/Crown"
SOURCE = MASTER / "Impact"
OUTPUT = MASTER / "Motion/Collapse.blend"
CACHE = ROOT / "build/Cinematics/CrownMotion"
FPS = 48
SIZE = (1600, 900)
CAM = 1800.
if not bpy.app.background:
    raise RuntimeError("Run Blender in background")
p = argparse.ArgumentParser()
p.add_argument("--author", action="store_true")
p.add_argument("--proof", type=int, nargs="+")
p.add_argument("--frames", type=int, nargs=2)
p.add_argument("--cpu", action="store_true")
p.add_argument("--samples", type=int)
p.add_argument("--scale", type=int)
args = p.parse_args(sys.argv[sys.argv.index("--")+1:])
if sum(bool(i) for i in (args.author, args.proof, args.frames)) != 1:
    p.error("Choose a new source, a proof, or a range from the saved source")
rng = Random(35867)
CACHE.mkdir(parents=True, exist_ok=True)
def digest(file):
    return hashlib.sha256(file.read_bytes()).hexdigest()

def obj(name, data=None, coll=None):
    item = bpy.data.objects.new(name, data)
    (coll or scene.collection).objects.link(item)
    return item

def group(name):
    coll = bpy.data.collections.new(name)
    scene.collection.children.link(coll)
    return coll

def alloy(name, color, gloss, metal, heat, enamel=False):
    material = bpy.data.materials.new(name)
    if not material.node_tree:
        material.use_nodes = True
    material.diffuse_color=(*color,1)
    g=material.node_tree
    base=g.nodes.get('Principled BSDF')
    for key,value in (("Base Color",(*color,1)),("Roughness",gloss),("Metallic",metal),
                      ("Emission Color",(*color,1)),("Emission Strength",heat),("IOR",1.75)):
        base.inputs[key].default_value=value
    if enamel:
        tx=g.nodes.new('ShaderNodeTexImage')
        tx.image=texture
        tx.interpolation='Linear'
        tx.location=(-590,220)
        for key in ('Base Color','Emission Color'):
            g.links.new(tx.outputs['Color'],base.inputs[key])
        bump=g.nodes.new('ShaderNodeBump')
        bump.inputs['Strength'].default_value=.34
        bump.inputs['Distance'].default_value=.56
        bump.location=(-250,-120)
        g.links.new(tx.outputs['Color'],bump.inputs['Height'])
        g.links.new(bump.outputs['Normal'],base.inputs['Normal'])
    return material

def stone(source):
    # Rock-grain on rotating cleavage planes. Bind the detail in object space,
    # never in screen space. A slanted cut catches a different slice at each depth.
    for index,(x,y,w,h,power) in {
            2:(.11,.30,.126,.24,.96),3:(.15,.34,.075,.209,1.58),
            4:(.196,.34,.050,.189,3.15),5:(.22,.28,.068,.116,1.2),
            6:(.67,.38,.07,.097,.37),7:(.427,.476,.073,.166,1.75),
            8:(.465,.44,.042,.2,.77),9:(.428,.54,.064,.125,1.75),
            10:(.645,.434,.092,.134,1.76)}.items():
        g=metals[index].node_tree
        def node(name,x,y):
            q=g.nodes.new('ShaderNode'+name)
            q.location=(x,y)
            return q
        def wire(a,b):
            g.links.new(a,b)
        texture=node('TexImage',-380,330)
        texture.image=source
        split=node('SeparateXYZ',-1170,220)
        wire(node('TexCoord',-1410,220).outputs['Generated'],split.inputs[0])
        vector=node('CombineXYZ',-610,190)
        for j,(axis,width,offset) in enumerate([(0,w,x),(2,h,y)]):
            slant=node('Math',-1000,300-j*230)
            slant.operation='MULTIPLY_ADD'
            wire(split.outputs[1],slant.inputs[0])
            slant.inputs[1].default_value=.53 if j else .31
            wire(split.outputs[axis],slant.inputs[2])
            scale=node('Math',-800,300-j*230)
            scale.operation='MULTIPLY_ADD'
            wire(slant.outputs[0],scale.inputs[0])
            scale.inputs[1].default_value=width
            scale.inputs[2].default_value=offset
            wire(scale.outputs[0],vector.inputs[j])
        wire(vector.outputs[0],texture.inputs[0])
        base=g.nodes.get('Principled BSDF')
        for k in ('Base Color','Emission Color'):
            wire(texture.outputs[0],base.inputs[k])
        base.inputs['Emission Strength'].default_value=power

def ramp(v):
    t=max(0.,min(1.,v))
    return t*t*(3-2*t)

def setup():
    global scene,rig,shell,gem,cuttings,texture,metals,lamps
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene=bpy.context.scene
    scene.render.engine='CYCLES'
    scene.render.fps=FPS
    scene.frame_start=0
    scene.frame_end=95
    scene.render.resolution_x,scene.render.resolution_y=SIZE
    scene.render.resolution_percentage=100
    scene.render.image_settings.file_format='PNG'
    scene.render.image_settings.color_mode='RGBA'
    scene.render.image_settings.compression=18
    scene.render.film_transparent=True
    scene.render.use_persistent_data=True
    scene.cycles.samples=10
    scene.cycles.use_denoising=True
    scene.cycles.max_bounces=3
    scene.cycles.glossy_bounces=2
    scene.cycles.sample_clamp_indirect=3.
    scene.view_settings.view_transform='Standard'
    scene.view_settings.exposure=-.36
    scene.world=bpy.data.worlds.new('Warm night')
    scene.world.color=(.095,.042,.036)
    shell=group('I    Chased crown and broken setting')
    gem=group('II   Garnet and heart')
    cuttings=group('III  Amber, gold and garnet splinters')
    lamps=group('IV   Light and camera')
    rig=obj('Axial descent • contact 12 • release 16')
    texture=bpy.data.images.load(str(SOURCE/'Relic.png'))
    assert digest(SOURCE/'Relic.png')==json.loads((SOURCE/'Artwork.json').read_text('utf8'))['images']['Relic']['sha256']
    texture.pack()
    metals=[
        alloy('Chased sun gold',(.98,.41,.07),.26,.69,1.03,True),
        alloy('Garnet enamel',(.84,.012,.013),.17,.56,1.15,True),
        alloy('Broken gilt',(.94,.27,.026),.24,.76,.27),
        alloy('Honeyed edge',(1,.54,.126),.205,.8,.48),
        alloy('Fresh cut • bright',(1,.73,.37),.185,.72,1.32),
        alloy('Amber core',(.75,.095,.006),.22,.42,.36),
        alloy('Oxblood lining',(.085,.002,.005),.19,.56,.27),
        alloy('Red hot cleavage',(1,.039,.001),.22,.38,1.58),
        alloy('Garnet • dark',(.245,.001,.004),.14,.43,.56),
        alloy('Garnet • fire',(.94,.004,.002),.115,.54,1.07),
        alloy('Dormant brass',(.29,.059,.007),.19,.71,.16),
        alloy('Incandescent vein',(1,.205,.001),.24,.26,5.2)]
    grain=bpy.data.images.load(str(SOURCE/'Surfaces.png'))
    grain.pack()
    stone(grain)
    cam=bpy.data.cameras.new('Collapse • perspective')
    cam.sensor_width=36
    cam.clip_end=10000
    scene.camera=obj('Impact',cam,lamps)
    scene.camera.location=(0,-CAM,0)
    scene.camera.rotation_euler=(pi/2,0,0)
    for f in range(96):
        u=min(f/12,1.)
        # Initially approach from depth. A following lens opens the frame after rupture.
        descent=1-.43*u-.57*u*u
        rebound=max(0,f-12)
        # Track the first contact with the complete prongs in frame. Push in
        # only during rupture. The lens does not drive the falling trajectory.
        push=ramp((f-16)/4)
        zoom=.334+.328*(1-descent)+.238*push-.147*ramp((f-20)/6)+.079*ramp((f-32)/34)
        tip=.349+.369*(1-descent)+.035*ramp(rebound/4)
        dz=113+(.5-tip)*517.5*(1+240*descent/CAM)/zoom
        rig.location=(0,240*descent,dz*(1-push)+push*14)
        rig.rotation_euler=(.026*descent,0,0)
        rig.keyframe_insert("location",frame=f)
        rig.keyframe_insert("rotation_euler",frame=f)
        cam.lens=36*CAM/920*zoom
        cam.keyframe_insert("lens",frame=f)
        scene.camera.location.z=98*ramp((f-16)/7)+32*ramp((f-25)/9)
        scene.camera.keyframe_insert("location",frame=f)
    for f,name in [(0,'Fall'),(12,'Touch'),(16,'First crack'),(18,'Impulse'),(22,'Broken crest'),(41,'Pass'),(70,'Fade')]:
        scene.timeline_markers.new(name,frame=f)
    def light(name,loc,color,power,size,target=(0,0,70)):
        data=bpy.data.lights.new(name,'AREA')
        data.energy=power
        data.shape='DISK'
        data.size=size
        data.color=color
        item=obj(name,data,lamps)
        item.location=loc
        item.rotation_euler=(Vector(target)-item.location).to_track_quat('-Z','Y').to_euler()
        return data
    light('Soft gold',(-680,-470,580),(1,.72,.42),500000,500)
    light('Skylight',(80,-220,770),(1,.8,.55),480000,410)
    light('Grazing rim',(490,240,180),(1,.4,.12),520000,310)
    light('White rim',(-380,420,250),(1,.68,.39),440000,340)
    light('Hot floor',(0,95,-430),(1,.12,.03),225000,180)
    flash=light('Point of rupture',(20,-188,-160),(1,.38,.091),0,95,(0,0,80))
    for frame,energy in [(0,0),(11,0),(12,95000),(15,36000),(17,52000),(18,840000),(21,370000),(25,64000),(32,16000),(45,0)]:
        flash.energy=energy
        flash.keyframe_insert("energy",frame=frame)

def movement(item,center,release,v,omega,minor=False):
    item.parent=rig
    item['release']=release
    item['impulse']=tuple(v)
    item['angular']=tuple(omega)
    item['local_origin']=tuple(center)
    item['mass_layer']='splinter' if minor else 'body'
    item.location=center
    item.keyframe_insert('location',frame=0)
    item.keyframe_insert('rotation_euler',frame=0)
    # A brief high velocity impulse falls into a near slow-motion ballistic flight.
    for f in range(release,96):
        t=(f-release)/FPS
        tau=.47*t+.132*(1-exp(-11*t))
        distance=(1-exp(-.6*tau))/.6
        item.location=center+v*distance-Vector((0,0,830*tau*t))
        item.rotation_euler=omega*tau
        item.keyframe_insert('location',frame=f)
        item.keyframe_insert('rotation_euler',frame=f)
    if minor:
        # Loose grains appear only on exposed cuts. No pop of free debris before contact.
        item.hide_render=True
        item.keyframe_insert("hide_render",frame=release-1)
        item.hide_render=False
        item.keyframe_insert("hide_render",frame=release)
    for layer in item.animation_data.action.layers:
        for strip in layer.strips:
            for bag in strip.channelbags:
                for curve in bag.fcurves:
                    for point in curve.keyframe_points:
                        point.interpolation='LINEAR' if curve.data_path!='hide_render' else 'CONSTANT'

def solid(name,xyz,faces,materials,uv,collection,center=None):
    center=center if center is not None else sum(xyz,Vector())/len(xyz)
    mesh=bpy.data.meshes.new(name)
    mesh.from_pydata([p-center for p in xyz],[],faces)
    mesh.update()
    order=sorted(set(materials))
    for i in order:
        mesh.materials.append(metals[i])
    for f,m in zip(mesh.polygons,materials):
        f.material_index=order.index(m)
    if uv:
        layer=mesh.uv_layers.new(name='Sun engraving')
        for loop in mesh.loops:
            layer.data[loop.index].uv=uv[loop.vertex_index]
    return obj(name,mesh,collection),center

def depth(px,py,zone):
    a=abs(px-500)
    if zone=='jewel':
        # A faceted double pyramid with a sharp front ridge.
        return -68-50*max(0,1-a/38-abs(py-304)/(88 if py<304 else 212))
    if zone=='inside':
        return 249+253*sqrt(max(0,1-(a/268)**2))-(411-py)*1.17
    if zone=='rail':
        return 213-259*sqrt(max(0,1-(a/279)**2))+abs(306-py)*.175
    if zone=='socket':
        return -56+a*.09
    if zone=='point':
        return -13+a*.24-8*sin(.047*px)
    ang=1-min(1,a/(277+max(0,320-py)*.55))**2
    return 239-253*sqrt(ang)+7*sin(.043*px+.024*py)

def world(x,y,d):
    return Vector(((x-500)*(1+d/CAM),d,(403-y)*(1+d/CAM)))

def cut(name,poly,zone,thickness,release,velocity,spin,flip=1):
    # Each cut is a fully enclosed volume. Subdivide the visible surface so
    # the circular band and the underside keep their depth through rotation.
    if flip==-1:
        poly=[(1000-x,y) for x,y in poly]
    jewel=zone=='jewel'
    n=len(poly)
    triangles=tessellate_polygon([[Vector(a) for a in poly]])
    assert len(triangles)==n-2,name
    coords=[]
    table={}
    faces=[]
    slots=[]
    uv=[]
    center=sum((Vector(c) for c in poly),Vector((0,0)))/n
    detail=6 if zone in ('inside','rail','jewel') else 3
    def vertex(x,y,band=0):
        key=round(x,3),round(y,3),band
        if key in table:
            return table[key]
        k=len(coords)
        table[key]=k
        taper=[0,.023,.088,.13][band]
        if band==2:
            taper+=rng.uniform(-.035,.046)
        d=depth(x,y,zone)
        pos=world(x,y,d)
        if band:
            pos.y+=thickness*[0,.16,.62,1][band]
            pos.x+=(center.x-x)*taper
            pos.z-=(center.y-y)*taper
        coords.append(pos)
        uv.append((x/1000,1-(y/1000)*texture.size[0]/texture.size[1]))
        return k
    def tri(ids,mat):
        a,b,c=(coords[i] for i in ids)
        if (b-a).cross(c-a).length>1e-5:
            faces.append(ids)
            slots.append(mat)
    def sample(a,b,t):
        return (a[0]*(1-t)+b[0]*t,a[1]*(1-t)+b[1]*t)
    for ijk in triangles:
        a,b,c=[poly[i] for i in ijk]
        for band in (0,3):
            def idx(i,j):
                return vertex(a[0]+((b[0]-a[0])*i+(c[0]-a[0])*j)/detail,
                              a[1]+((b[1]-a[1])*i+(c[1]-a[1])*j)/detail,band)
            for i in range(detail):
                for j in range(detail-i):
                    m=(8 if jewel else (6 if zone=='inside' else 10)) if band else int(jewel)
                    tri([idx(i,j),idx(i,j+1),idx(i+1,j)][::-1 if band else 1],m)
                    if i+j+2<=detail:
                        tri([idx(i+1,j),idx(i,j+1),idx(i+1,j+1)][::-1 if band else 1],m)
    for i,a in enumerate(poly):
        b=poly[(i+1)%n]
        tones=[(9,8,8),(9,7,8),(7,9,8)] if jewel else [(3,2,10),(4,5,6),(2,10,6),(3,5,6),(4,2,5)]
        tones=tones[(i+int(center.x))%len(tones)]
        for j in range(detail):
            v0=sample(a,b,j/detail)
            v1=sample(a,b,(j+1)/detail)
            for band in range(3):
                l,r,h,k=vertex(*v0,band),vertex(*v1,band),vertex(*v1,band+1),vertex(*v0,band+1)
                sel=([8,9,8,7,9,6] if jewel else ([3,4,3,2,4] if band==0 else
                     [5,2,5,6,10,7,2,5] if band==1 else [6,10,6,5,10,5]))
                sparkle,second=rng.choice(sel),rng.choice(sel)
                tri([l,r,k],sparkle if j==1 and band==1 and i%3==1 else tones[band])
                tri([r,h,k],second if j==detail-2 and band==0 else tones[band])
    item,centroid=solid(name,coords,faces,slots,uv,gem if jewel else shell)
    item['section']=zone
    v=Vector(velocity);v.x*=flip
    omega=Vector(spin)
    omega.y*=flip;omega.z*=flip
    movement(item,centroid,release,v,omega)

def crown():
    # Shared fracture profiles across neighbouring sections.
    cut('Crest • sun spear',[(500,4),(549,129),(539,155),(511,175),(503,165),(474,193),(450,152)],
        'point',43,18,(-368,-1500,428),(1.15,-2.2,-1.6))
    for side in (1,-1):
        def wing(name,points,sector,size,frame,v,w):
            k=1 if side==1 else rng.uniform(.81,1.34)
            cut(name,points,sector,size,frame,tuple(part*k for part in v),
                tuple(part*(1 if side==1 else rng.uniform(.59,1.68)) for part in w),side)
        wing('Sun spear • cleft',[(450,152),(474,193),(503,165),(500,220),(478,262),(466,277),(441,240),(429,239),(397,218),(430,181)],'point',41,18,(-847,-960,187),(5.9,4.8,-1.8))
        wing('Side prong • chased',[(264,55),(310,109),(358,153),(381,169),(397,214),(366,210),(353,250),(328,235),(315,238),(290,216),(268,221),(273,177)],'outer',48,19,(-657,-1660,274) if side==1 else (-912,-1220,-45),(-3.1,-2.8,2.6) if side==1 else (1.78,1.97,-3.6))
        wing('Side prong • foot',[(268,221),(290,216),(315,238),(328,235),(353,250),(366,210),(397,214),(429,239),(441,240),(466,277),(447,313),(365,300),(310,280),(277,257)],'outer',46,18,(-855,-690,-87),(4.6,-2.2,2.5))
        wing('Wing • bright end',[(117,89),(160,141),(206,178),(236,194),(251,230),(230,232),(216,288),(196,264),(185,269),(156,202)],'outer',47,19,(-923,-1040,165),(1.3,-5.3,-3.6))
        wing('Wing • base',[(185,269),(196,264),(216,288),(230,232),(251,230),(283,257),(316,283),(283,305),(228,356),(207,321)],'outer',40,19,(-1164,-1200,-286),(1.1,2.8,-2.1))
        wing('Arc • fluted outside',[(237,374),(226,345),(243,318),(276,299),(301,290),(349,282),(367,292),(356,311),(362,316),(348,331),(303,336),(263,350)],'rail',47,18,(-1240,-1460,-336) if side==1 else (-1240,-1430,-95),(-2.19,1.24,2.25) if side==1 else (2.2,-.93,-2.2))
        wing('Arc • inner',[(349,282),(367,292),(398,295),(447,307),(472,373),(470,395),(438,357),(400,339),(348,331),(362,316),(356,311)],'rail',48,17,(-1030,-1500,-329) if side==1 else (-990,-1260,-47),(2.91,-1.45,1.6))
        wing('Garnet setting',[(500,219),(478,255),(461,280),(437,296),(459,332),(474,407),(484,420),(464,304)],'socket',36,17,(-658,-1820,-453),(4.56,3.74,-4.23))
        wing('Distant rim',[(228,347),(258,322),(350,304),(388,335),(371,373),(346,383),(334,406),(279,394),(240,377)],'inside',39,19,(-955,-1130,-170),(2.76,-2.2,-2.9))
        wing('Recess',[(350,304),(428,301),(500,329),(500,414),(402,411),(334,406),(346,383),(371,373),(388,335)],'inside',52,18,(-846,-1370,54) if side==1 else (-908,-1790,-33),(2.99,3.91,-4.26))
    crack=[(467,334),(483,342),(491,332),(494,338),(510,318),(518,323),(534,314)]
    cut('Heart • high',[(500,217),(539,304)]+crack[::-1]+[(461,304)],'jewel',49,16,(312,-585,364),(2.4,1.85,-.86))
    cut('Heart • low',crack+[(500,516)],'jewel',45,16,(-233,-853,-382),(-1.63,1.54,1.12))

def spall():
    for j in range(275):
        major=j<45
        near=j%9==3
        hot=j%7==0
        size=rng.uniform(12,34) if major else rng.uniform(1.4,12)
        # Secondary cuts start in a cone around the broken shoulder.
        angle=2*pi*(j/1.61803399)+rng.uniform(-.15,.15)
        origin=Vector((rng.uniform(37,195)*cos(angle),rng.uniform(4,285),85+sin(angle)*rng.uniform(12,110)))
        idx=rng.randrange(4,7)
        length=size*rng.uniform(1.36,2.94)
        tilt=Euler((rng.uniform(-1.3,1.3),pi*.5-angle+rng.uniform(-.6,.6),rng.uniform(-.6,1.2)))
        def turn(a,b,c):
            q=Vector((a,b,c));q.rotate(tilt)
            return q+origin
        points=[turn(size*cos(2*pi*i/idx)*.61,.435*size*sin(2*pi*i/idx),rng.uniform(-.18,.23)*length) for i in range(idx)]
        points.extend([turn(.16*size,0,length*.67),turn(-.21*size,0,-length*.67)])
        faces=[[i,(i+1)%idx,idx] for i in range(idx)]+[[(i+1)%idx,i,idx+1] for i in range(idx)]
        pal=[8,8,6,9,9,7,3,11] if hot else [2,3,3,4,5,6,10,3,11,4]
        item,centroid=solid('Flying crystal',points,faces,[rng.choice(pal) for _ in faces],None,cuttings)
        speed=rng.uniform(345,1180) if not near else rng.uniform(390,1020)
        v=Vector((cos(angle)*speed,-rng.uniform(2800,4670) if near else -rng.uniform(120,2310),sin(angle)*speed*.78+rng.uniform(85,349)))
        movement(item,centroid,rng.choice([18,19,19,20,20,20,21,22]),v,Vector(tuple(rng.uniform(-13,13) for _ in range(3))),True)

def foreground():
    # Each chipped spear is a new closed solid with a ridge, several adjacent
    # facets and a broken tip. Vary timing and depth for a few close flybys.
    for i,(f,start,velocity,size,spin) in enumerate([
        (19,(-118,74,110),(-265,-3590,463),56,(2.71,1.26,3.1)),
        (20,( 105,44,98),(220,-4210,332),46,(3.46,2.22,-3.1)),
        (19,( -44,58,140),(-194,-4300,248),31,(5.,-3.9,.86)),
        (22,( 124,79,148),(187,-3440,290),35,(3.,-1.32,4.1)),
        (20,( -78,78,98),(-94,-3030,497),45,(4.1,3.,-2.48)),
        (21,(  51,22,121),(76,-3240,476),34,(-2.9,3.,-3.16)),
        (19,( -32,81,128),(-72,-2870,511),30,(1.85,2.78,5.94)),
        (21,(  88,44,76),(51,-2650,625),26,(-2.1,4.,-.4))]):
        pos=Vector(start)
        tilt=Euler((.47+i*.4,.8-i*.32,1.7*i))
        ring=[]
        for j in range(6):
            r=size*rng.uniform(.59,1.06)
            ring.append((.43*r*cos(j*pi/3),.32*r*sin(j*pi/3),size*rng.uniform(-.38,.14)))
        points=[]
        for xyz in ring+[(.29*size,-.185*size,1.49*size),(-.18*size,.07*size,-.86*size)]:
            offset=Vector(xyz)
            offset.rotate(tilt)
            points.append(offset+pos)
        faces=[[j,(j+1)%6,6] for j in range(6)]+[[(j+1)%6,j,7] for j in range(6)]
        palette=[2,3,4,10,3,2,4,10,2,6,3,5] if i!=2 else [8,9,7,8,9,6,5,8,9,9,7,8]
        item,center=solid('Near shard',points,faces,palette,None,cuttings)
        movement(item,center,f,Vector(velocity),Vector(spin),True)

if args.author or args.proof:
    setup()
    crown()
    spall()
    foreground()
    scene['uv_art']=digest(SOURCE/'Relic.png')
    scene['stone_art']=digest(SOURCE/'Surfaces.png')
    scene.frame_set(12)
    for area in bpy.context.screen.areas if bpy.context.screen else []:
        if area.type=='VIEW_3D':
            area.spaces.active.region_3d.view_perspective='CAMERA'
            area.spaces.active.clip_end=12000
    if args.author:
        if OUTPUT.exists():
            raise FileExistsError('Do not replace the editable source')
        OUTPUT.parent.mkdir(exist_ok=True)
        bpy.context.preferences.filepaths.file_preview_type='NONE'
        bpy.ops.wm.save_as_mainfile(filepath=str(OUTPUT),compress=True)
        print('Authored',len(scene.objects),'objects',digest(OUTPUT))
else:
    bpy.ops.wm.open_mainfile(filepath=str(OUTPUT))
    scene=bpy.context.scene
    assert scene['uv_art']==digest(SOURCE/'Relic.png')
    assert scene['stone_art']==digest(SOURCE/'Surfaces.png')
    rig=next(o for o in scene.objects if o.name.startswith("Axial descent"))

if not args.author:
    fstart,fend=args.frames or (0,95)
    assert 0<=fstart<=fend<=95
    output=CACHE/('Proof' if args.proof else 'Geometry')
    output.mkdir(exist_ok=True)
    scene.cycles.device="CPU"
    if not args.cpu:
        cfg=bpy.context.preferences.addons["cycles"].preferences
        for family in ("OPTIX","CUDA"):
            try:
                cfg.compute_device_type=family
                cfg.refresh_devices()
                for d in cfg.devices:
                    d.use=d.type==family
                if any(d.use for d in cfg.devices):
                    scene.cycles.device="GPU"
                    break
            except (ValueError,TypeError):
                continue
    print('Rendering',scene.cycles.device,len(scene.objects),'objects',flush=True)
    scene.render.resolution_percentage=args.scale or (60 if args.proof else 100)
    scene.cycles.samples=args.samples or (4 if args.proof else 10)
    uid=digest(OUTPUT) if not args.proof else 'proof'
    for frame in args.proof or range(fstart,fend+1):
        scene.frame_set(frame)
        bpy.context.view_layer.update()
        file=output/f'{frame:03d}.png'
        scene.render.filepath=str(file)
        info=dict(frame=frame,fps=FPS,samples=scene.cycles.samples,source=uid,engine=scene.cycles.device,
                  rig=list(rig.location),lens=scene.camera.data.lens,pieces=[],grains=0)
        for piece in scene.objects:
            if 'mass_layer' not in piece:continue
            if piece['mass_layer']=='splinter':
                if not piece.hide_render: info['grains']+=1
                continue
            center=world_to_camera_view(scene,scene.camera,piece.matrix_world.translation)
            record=dict(name=piece.name,section=piece['section'],projected=[center.x,1-center.y],
                        release=piece['release'],position=list(piece.location),angle=list(piece.rotation_euler),
                        travel=(piece.location-Vector(piece['local_origin'])).length)
            if piece.name.startswith('Heart'):
                points=[world_to_camera_view(scene,scene.camera,piece.matrix_world@vert.co) for vert in piece.data.vertices]
                tip=min(points,key=lambda pt:pt.y)
                record['lowest']=[tip.x,1-tip.y]
            if piece.name=='Crest • sun spear':
                record['highest']=min(1-world_to_camera_view(scene,scene.camera,piece.matrix_world@vert.co).y for vert in piece.data.vertices)
            info['pieces'].append(record)
        bpy.ops.render.render(write_still=True)
        info['sha256']=digest(file)
        file.with_suffix('.json').write_text(json.dumps(info,ensure_ascii=False,indent=1),encoding='utf8')
        print('FRAME',frame,info['grains'],file,flush=True)
