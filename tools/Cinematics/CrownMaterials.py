"""Static material coupons for the crown design. Run with Blender in background, never a game build."""
import argparse
import math
from pathlib import Path
import sys
from random import Random

import bpy
from mathutils import Vector

ROOT = Path(__file__).resolve().parents[2]
MASTER = ROOT / "src/resource/Terrias/GUI/Masters/SkillCinematics/Crown/Impact"
PREVIEW = ROOT / "build/gui/SkillCinematics/Impact"
if not bpy.app.background:
    raise RuntimeError("Use an isolated background Blender process.")
cmd = argparse.ArgumentParser()
cmd.add_argument('--author', action='store_true')
cmd.add_argument('--proof', action='store_true')
cmd.add_argument('--cpu', action='store_true')
args = cmd.parse_args(sys.argv[sys.argv.index('--') + 1:])
if args.author and args.proof:
    cmd.error("Proofs must not replace an editable source.")
PREVIEW.mkdir(parents=True, exist_ok=True)
model = MASTER / 'CrownStudy.blend'
sample = MASTER / 'Alloys.png'
if args.author and (model.exists() or sample.exists()):
    raise FileExistsError("Preserve a hand-edited source or select a new revision.")
rng = Random(30477)


def material(name, color, metal, rough, emit=0., glass=0., relief=0.):
    mat = bpy.data.materials.new(name)
    if mat.node_tree is None:
        mat.use_nodes = True
    mat.diffuse_color = (*color, 1)
    graph = mat.node_tree
    base = graph.nodes.get("Principled BSDF")
    for socket,value in (("Base Color",(*color,1)),("Roughness",rough),("Metallic",metal),
                         ("Transmission Weight",glass),("IOR",1.77),
                         ("Emission Color",(*color,1)),("Emission Strength",emit)):
        base.inputs[socket].default_value = value
    if relief:
        # One scale of hammered dimples, a much finer scale for polishing marks.
        last = None
        for i,(freq,dist) in enumerate(((9.,relief),(140.,.001))):
            noise = graph.nodes.new("ShaderNodeTexNoise")
            noise.inputs["Scale"].default_value = freq
            noise.inputs["Detail"].default_value = 3
            noise.location = (-1150+i*430, 40-i*360)
            bump = graph.nodes.new("ShaderNodeBump")
            bump.location = (-930+i*430, 40-i*360)
            bump.inputs["Strength"].default_value = .65
            bump.inputs["Distance"].default_value = dist
            graph.links.new(noise.outputs["Fac"],bump.inputs["Height"])
            if last:
                graph.links.new(last,bump.inputs["Normal"])
            last = bump.outputs["Normal"]
        graph.links.new(last,base.inputs["Normal"])
    return mat


def mount(name, data, group, loc=(0,0,0)):
    obj = bpy.data.objects.new(name, data)
    group.objects.link(obj)
    obj.location = loc
    return obj


def mesh(name, points, faces, colors, group, parent, width=.01):
    data = bpy.data.meshes.new(name)
    data.from_pydata(points, [], faces)
    for m in dict.fromkeys(colors):
        data.materials.append(m)
    for f,m in zip(data.polygons, colors, strict=True):
        f.material_index = data.materials.find(m.name)
    data.update()
    obj = mount(name,data,group)
    obj.parent = parent
    if width:
        bevel = obj.modifiers.new("Polished arrises", "BEVEL")
        bevel.width, bevel.segments, bevel.harden_normals = width, 3, True
    return obj


def layer(name, contour, front, back, palette, side, group, parent, edge=.009, center=None):
    # Polygons are counter-clockwise in XZ when seen from the negative Y axis.
    def ring(y):
        return [(x, y(x,z) if callable(y) else y, z) for x,z in contour]
    verts = ring(front)+ring(back)
    n=len(contour)
    faces=[tuple(range(2*n-1,n-1,-1))]
    mats=[side[0]]
    if center is not None:
        verts.append(center)
    else:
        faces.append(tuple(range(n)))
        mats.append(palette[0])
    for i in range(n):
        j=(i+1)%n
        if center is not None:
            faces.append((i,j,2*n))
            mats.append(palette[i%len(palette)])
        faces.append((j,i,n+i,n+j))
        mats.append(side[i%len(side)])
    return mesh(name,verts,faces,mats,group,parent,edge)


def author():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    s=bpy.context.scene
    s.name="Sun gold • garnet • inner rim"
    s.render.engine='CYCLES'
    s.cycles.samples=40
    s.cycles.use_denoising=True
    s.cycles.max_bounces=9
    s.cycles.transmission_bounces=7
    s.render.resolution_x,s.render.resolution_y=1920,1080
    s.render.resolution_percentage=100
    s.render.image_settings.file_format='PNG'
    s.render.image_settings.color_mode='RGB'
    s.view_settings.view_transform='AgX'
    s.view_settings.look='AgX - Very High Contrast'
    s.view_settings.exposure=-1.08
    s.world=bpy.data.worlds.new("Dark surround")
    s.world.color=(.012,.002,.018)
    def section(name,loc,angles):
        group=bpy.data.collections.new(name)
        s.collection.children.link(group)
        parent=mount(name,None,group,loc)
        parent.rotation_euler=tuple(map(math.radians,angles))
        return group,parent
    gild=material('Chased sun gold',(1,.49,.085),.91,.235,.045,relief=.036)
    edge=material('Polished honey bevel',(1,.74,.28),.86,.13,.14,relief=.004)
    dusk=material('Old gold in shadow',(.34,.077,.006),.84,.29,.07,relief=.021)
    dark=material('Oxblood enamel',(.113,.002,.012),.29,.174,.05,relief=.015)
    groove=material('Oxidised engraving',(.085,.018,.003),.4,.35)
    glass=material('Amber fracture',(1,.18,.003),.59,.145,.063,.28,.014)
    fire=material('Molten seam',(1,.18,.001),.18,.19,3.9)
    ruby=material('Deep red garnet',(.221,.002,.009),.30,.093,.02,.79)
    cherry=material('Heart of the ruby',(.62,.001,.012),.29,.088,.099,.63)
    scar=material('Cool cleavage plane',(.95,.026,.07),.47,.058,.097,.29)
    # Gold tooth. Two halves use the same irregular break line.
    a,p=section('01   Crown tooth',(-3.04,0,-.05),(-14,-16,-8))
    seam=[(-1.02,-.42),(-.47,-.65),(-.25,-.57),(.02,-.74),(.19,-.57),(.65,-.47),(.85,-.28)]
    outline=seam+[(.45,.43),(.05,2.46),(-.63,.66)]
    face=lambda x,z:-.16+.027*z
    layer('Gold lamina',outline,face,.015,[gild,edge,gild,dusk,edge,gild,gild,edge,gild,dusk],[dusk,edge],a,p,.017,(-.05,-.42,-.44))
    layer('Crystal substrate',outline,.018,.38,[glass],[glass,fire,glass,dark],a,p)
    layer('Dark backing',outline,.38,.56,[dark],[dark],a,p)
    base=seam[::-1]+[(-.52,-1.17),(-.18,-2.02),(.12,-1.56),(.57,-.97)]
    for name,lo,hi,mat in [('Shell',-.16,.01,gild),('Interior',.01,.38,glass),('Underside',.38,.56,dark)]:
        chip=layer("Detached root · "+name,base,lo,hi,[mat],[dusk,mat,edge] if mat==gild else [mat],a,p)
        chip.location=(.15,.016,-.31)
        chip.rotation_euler.x=.15
    # Raised dark-cut rays and a narrow edge glint on both front faces.
    center=Vector((-.05,-.42,-.44))
    for idx in (7,8):
        v1,v2=[Vector((x,face(x,z),z)) for x,z in outline[idx:idx+2]]
        for t in (.18,.41,.69):
            root=center.lerp(v1.lerp(v2,t),.10)
            tip=center.lerp(v1.lerp(v2,t),.74)
            rim=center.lerp(v1.lerp(v2,t+.033),.79)
            mesh("Sun incision",[q+Vector((0,-.003,0)) for q in [root,tip,rim]],[(0,1,2)],[groove],a,p,0)
    # Long double-pointed central stone, precision flat facets, internal hot fissure.
    a,p=section('02   Ruby and inclusion',(0,0,.07),(-6,3,-21))
    def gem(name,w,depth,top,bottom,shine):
        verts=[(0,0,top),(0,0,bottom)]
        faces=[]; colors=[]
        for i in range(8):
            theta=math.tau*i/8
            verts.append((w*math.cos(theta),depth*math.sin(theta),.41+.05*(i%2)))
            verts.append((w*.66*math.cos(theta+.30),depth*.76*math.sin(theta+.30),-.70+.10*(i%2)))
        for i in range(8):
            j=(i+1)%8
            m,n=2+2*i,2+2*j
            faces.extend([(0,m,n),(m,m+1,n),(n,m+1,n+1),(1,n+1,m+1)])
            colors.extend([shine] * 4 if shine else [ruby if i%2 else cherry,scar if i in (4,7) else ruby,cherry,ruby if i%3 else scar])
        return mesh(name,verts,faces,colors,a,p,.008)
    cut=gem('Garnet | 32 facets',.85,.55,2.44,-2.55,None)
    gem('Incandescent inclusion',.155,.09,1.21,-1.9,fire)
    # Fine, tapering luminous seams are projected only on the ruby facets.
    core=material("Solar kernel",(1,.69,.13),0,.14,12.)
    scene_deps=bpy.context.evaluated_depsgraph_get()
    def hairline(chain,width,mat,margin):
        vertices=[];faces=[]
        for j in range(len(chain)-1):
            for k in range(9):
                t=k/9
                x,z=Vector(chain[j]).lerp(Vector(chain[j+1]),t)
                u=(j+t)/(len(chain)-1)
                half=width*(.03+math.sin(u*math.pi)**2)
                for off in (-half,half):
                    hit,at,normal,_=cut.ray_cast((x+off,-2,z),(0,1,0),depsgraph=scene_deps)
                    if not hit:
                        raise ValueError("Fissure escaped ruby")
                    vertices.append((at.x,at.y-margin,at.z))
                n=len(vertices)
                if n>=4:
                    faces.append((n-4,n-3,n-1,n-2))
        mesh("Splinter of light",vertices,faces,[mat]*len(faces),a,p,0)
    for seq,w in [([(-.07,-1.72),(.007,-1.02),(-.07,-.72),(.06,-.30),(-.026,-.124),(.072,.21),(-.025,.50),(.105,1.37)],.044),
                  ([(-.43,.69),(-.23,.41),(-.21,.28),(-.026,-.124),(.205,-.35),(.24,-.67)],.021),
                  ([(-.4,-.78),(-.25,-.38),(-.185,-.34),(-.026,-.124),(.34,.39)],.014)]:
        hairline(seq,w,fire,.003)
        hairline(seq,w*.26,core,.004)
    # Trapped irregular bright planes below the garnet table.
    for i in range(18):
        x=rng.uniform(-.18,.18)
        z=rng.uniform(-1.1,.90)
        y=-.32+.076*abs(z)
        mesh("Inclusion",[(x,y,z),(x-.062,y+.02,z+.076),(x*.43,y+.087,z+.42),
                          (x+.07,y+.04,z+.21),(x,y-.061,z+.11)],
             [(0,1,4),(1,2,4),(2,3,4),(3,0,4),(3,2,1,0)],[cherry,rng.choice((ruby,fire,scar)),fire,ruby,scar],a,p,0)
    # Exposed section of the front band. Shell, basal glass and dark enamel separate at the break.
    a,p=section('03   Broken rim',(3.1,0,.025),(-25,1,-13))
    band=[(-1.12,-.92),(-.85,-1.59),(-.46,-1.14),(-.32,-1.25),(-.03,-.67),(.24,-.88),(.81,-.23),(1.06,1.72),(-.12,1.11),(-1.14,.86)]
    layer('Exposed backplate',band,.39,.76,[dark],[dark],a,p,.035)
    layer('Split core',band,-.35,.35,[glass],[glass,fire,dark,glass,glass,fire,glass],a,p,.016)
    layer('Infrared vein',band,.35,.39,[fire],[fire],a,p,.002)
    layer('Gilt shell',band,-.61,-.35,[dusk,gild,dusk,edge,gild,gild,edge,gild,edge,gild],[dusk,edge],a,p,.018,(.09,-.70,.42))
    for i,((x,z),(x2,z2)) in enumerate(zip(band[:6],band[1:7])):
        xz=lambda t: (x+(x2-x)*t, z+(z2-z)*t)
        verts=[(xx,y,zz) for t,y in ((0,-.35),(0,.39),(1,.39),(1,-.35)) for xx,zz in [xz(t)]]
        verts.append(((x+x2)*.5,rng.uniform(-.20,.25),min(z,z2)-rng.uniform(.065,.31)))
        mesh('Exposed cleavage',verts,[(0,1,4),(1,2,4),(2,3,4),(3,0,4)],[glass,dark,glass,fire if i%3==0 else glass],a,p,.003)
    # Outcropping crystal wedges follow the crown cross-section, with a jagged lower edge.
    for i in range(6):
        pt = Vector((band[i][0],0,band[i][1]))
        q = Vector((band[i+1][0],0,band[i+1][1]))
        for j in range(3):
            mid=pt.lerp(q,(j+.48)/3)
            h=rng.uniform(.075,.192)
            apex=mid+Vector((-.15, rng.uniform(-.27,.32),-rng.uniform(.12,.42)))
            pts=[mid+Vector((h*math.cos(k*math.tau/5),.32*math.sin(k*math.tau/5),-.014)) for k in range(5)]
            mesh("Cleaved citrine",pts+[apex],[(k,5,(k+1)%5) for k in range(5)]+[(4,3,2,1,0)],
                 [rng.choice((glass,glass,glass,dark,fire,dusk)) for _ in range(6)],a,p,.004)
    p.scale=(.94,.96,.93)
    p.location.x=2.93
    # Bend all local coordinates together so the gold skin and the hot interior have one curvature.
    for part in a.objects:
        if part.type!='MESH':
            continue
        for v in part.data.vertices:
            x,y,z=v.co
            v.co=(x+.33*z+.108*z*z, y+.24*x*x-.24*z,z+.29*x-.22*x*x)
        part.data.update()
    return s

def light_rig(scene):
    group=bpy.data.collections.new("Photometric studies")
    scene.collection.children.link(group)
    def aim(obj,target=(0,0,0)):
        obj.rotation_euler=(Vector(target)-obj.location).to_track_quat('-Z','Y').to_euler()
    def panel(name,xyz,color,power,w,h,target=(0,0,0)):
        light=bpy.data.lights.new(name,"AREA")
        light.energy=power
        light.shape='RECTANGLE'
        light.size,light.size_y=w,h
        light.color=color
        obj=mount(name,light,group,xyz)
        aim(obj,target)
    panel("Ivory strip",(-5,-3,4.8),(1.,.83,.63),590,4.8,.48)
    panel("Pale sliver",(4,-3,1.1),(.93,.77,.75),160,.34,3.2)
    panel("Gold arc",(0,.2,4.1),(1,.54,.13),680,6,.37)
    panel("Ember",(-3,1,-2.8),(1,.035,.002),284,3,.52)
    panel("Raking light",(-6,-2,-1),(1,.47,.23),320,.56,4)
    panel("Heart",(0,2,.6),(1,.003,.002),38,.4,2)
    panel("Lower bounce",(0,-4,-4),(1,.22,.036),180,5,.38)
    panel('Cold rim',(5,.7,-.43),(.79,.63,1),64,.21,2)
    cam=bpy.data.cameras.new("Coupon lens")
    cam.type="ORTHO"
    cam.ortho_scale=10.6
    scene.camera=mount("Coupon lens",cam,group,(0,-18,.72))
    aim(scene.camera)
    for view in bpy.context.screen.areas if bpy.context.screen else ():
        if view.type=='VIEW_3D':
            view.spaces.active.region_3d.view_perspective='CAMERA'


if args.author or args.proof:
    scene=author()
    light_rig(scene)
    if args.author:
        bpy.ops.wm.save_as_mainfile(filepath=str(model))
else:
    bpy.ops.wm.open_mainfile(filepath=str(model))
    scene=bpy.context.scene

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
if args.proof:
    scene.render.resolution_percentage=60
    scene.cycles.samples=12
dest=sample if args.author else PREVIEW/('Proof.png' if args.proof else 'Reopened.png')
scene.render.filepath=str(dest)
bpy.ops.render.render(write_still=True)
print("Crown study",scene.cycles.device,len(scene.objects),len(bpy.data.materials),dest)
