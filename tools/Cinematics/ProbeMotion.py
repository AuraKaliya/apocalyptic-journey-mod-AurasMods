"""Exercise the exported one-shot curves with the installed host Cubism Core, outside Unity."""
import argparse
import ctypes as c
import json
import math
from pathlib import Path

def check(value, what):
    if not value:
        raise ValueError(what)

def allocate(n):
    owner = c.create_string_buffer(n+63)
    return owner, (c.addressof(owner)+63) & ~63

def probe(dll):
    api = c.CDLL(str(dll.resolve(strict=True)))
    ptr, num, scalar = c.c_void_p, c.c_int, c.c_float

    def call(name, result, *args):
        f = getattr(api, 'csm'+name)
        f.argtypes, f.restype = args, result
        return f

    folder = Path(__file__).resolve().parents[2]/"build/Cinematics/Cubism"
    def read(file):
        return json.loads((folder/file).read_text(encoding='utf-8'))
    ref = read('Prayer.model3.json')['FileReferences']
    clip = read(ref['Motions']['DawnAnswer'][0]['File'])
    meta = clip['Meta']
    check(meta['Duration']==2.5 and not meta['Loop'] and meta['Fps']==60, 'Wrong motion timing')
    check(all((folder/p).is_file() for p in ref['Textures']), 'Missing atlas')
    data = (folder/ref['Moc']).read_bytes()
    moc_storage, address = allocate(len(data))
    c.memmove(address,data,len(data))
    check(call('HasMocConsistency',num,ptr,num)(address,len(data)), 'Inconsistent moc')
    moc = call('ReviveMocInPlace',ptr,ptr,num)(address,len(data))
    check(moc, 'Cannot revive moc')
    size = call('GetSizeofModel',num,ptr)(moc)
    model_storage, buf = allocate(size)
    model = call('InitializeModelInPlace',ptr,ptr,ptr,num)(moc,buf,size)
    check(model,'Cannot initialize model')

    def array(name, dtype):
        return call('Get'+name, c.POINTER(dtype),ptr)(model)
    n = call('GetParameterCount',num,ptr)(model)
    count = call('GetDrawableCount',num,ptr)(model)
    curves = {v['Id']:v['Segments'] for v in clip['Curves'] if v['Target']=='Parameter'}
    ids = [s.decode() for s in array('ParameterIds',c.c_char_p)[:n]]
    check(len(curves)==meta['CurveCount']==len(clip['Curves']) and set(curves)<=set(ids), 'Binding mismatch')
    for curve in curves.values():
        check(len(curve)==452 and all(t==0 for t in curve[2::3]),'Expected linear samples')
        check(all(abs(t-i/60)<1e-5 for i,t in enumerate(curve[::3])), 'Non-monotonic sample')
    params = array('ParameterValues',scalar)
    lower = array('ParameterMinimumValues',scalar)
    upper = array('ParameterMaximumValues',scalar)
    update = call('UpdateModel',None,ptr)
    counts = array('DrawableVertexCounts',num)[:count]
    positions = array('DrawableVertexPositions',c.POINTER(scalar))
    alpha = array('DrawableOpacities',scalar)
    moving, lighting = set(),set()
    for frame in range(151):
        for i,name in enumerate(ids):
            if name not in curves:
                continue
            val = curves[name][frame*3+1]
            check(math.isfinite(val) and lower[i]-.0001<=val<=upper[i]+.0001, f'{frame}: {name} {val} outside {lower[i]}..{upper[i]}')
            params[i] = val
        update(model)
        if frame in (0,29,63,89,115,150):
            meshes = [v[:2*l] for v,l in zip(positions[:count],counts)]
            check(all(math.isfinite(x) for mesh in meshes for x in mesh), 'Invalid vertex')
            check(all(0<=a<=1 for a in alpha[:count]), 'Invalid opacity')
            if frame==0:
                base, opacity = meshes, alpha[:count]
            moving.update(j for j,mesh in enumerate(meshes) if mesh!=base[j])
            lighting.update(j for j,a in enumerate(alpha[:count]) if abs(a-opacity[j])>.001)
    check(len(moving)>10 and lighting,'No observable movement')
    return dict(parameterCount=n, tracks=len(curves), drawableCount=count, animatedMeshes=len(moving),
                opacityChanges=len(lighting), evaluatedPoses=151, checkedMeshPoses=6, loop=meta['Loop'],
                sdk=hex(call('GetVersion',c.c_uint)()))

if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('dll',type=Path)
    result = probe(parser.parse_args().dll)
    dest = Path(__file__).resolve().parents[2]/'build/reports/SkillCinematics'
    dest.mkdir(parents=True, exist_ok=True)
    (dest/'Motion.json').write_text(json.dumps(result, indent=2), encoding='utf-8')
    print(result)
