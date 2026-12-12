# Traffic car meshes for the Unity client (lane U6). Reads OpenCity's LOD2 vehicle GLBs (public/vehicle-assets/<model>_lod2.glb,
# OpenCity's own generated cars: Mote hatch, Vireo coupe, Halden SUV), merges every part into one mesh, tags each face with a part id
# (0 paint, 1 trim and wheels, 2 glass, 3 head lamp, 4 tail lamp) and writes two files per model:
#   <model>.near.bytes   the LOD2 mesh as it is (about 7.5k triangles)
#   <model>.far.bytes    the same, collapsed to about 1.1k triangles (the far band)
# The one-material car shader reads the part id from the vertex colour (red = part / 255 * 51 ... see OCCAR1 below) and paints part 0
# from the renderer's Shader User Value.
#
#   blender -b -P tools/traffic/export_cars.py -- <vehicle-assets dir> <out dir>
#
# OCCAR1 file (little endian): "OCCAR1\0\0" | u32 vertices | u32 indices | f32 length, width, height, wheelbase-less bounds minZ maxZ |
#   vertices x { f32 x, y, z (OpenCity frame: right-handed, y up, +z forward), f32 nx, ny, nz, u8 part } | u16 indices (triangles).
# The Unity reader negates x and flips the winding.
import bpy, bmesh, sys, os, struct, mathutils
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import occar   # the OCCAR1 repair: no triangles without area, no zero normals (a NaN pixel in URP)

args = sys.argv[sys.argv.index('--') + 1:]
src, out = args[0], args[1]
os.makedirs(out, exist_ok=True)
MODELS = ['mote_hatch', 'vireo_coupe', 'halden_suv']
FAR_TRIS = 1100

def part_of(name, z):
    n = name.lower()
    if n == 'paint' or n.startswith('paint'): return 0
    if 'glass' in n: return 2
    if 'lamp' in n or 'led' in n and 'atlas' not in n:
        return 3 if z >= 0 else 4
    return 1

for model in MODELS:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=os.path.join(src, model + '_lod2.glb'))
    meshes = [o for o in bpy.context.scene.objects if o.type == 'MESH']
    # forward: the head lamp objects (Lamp_Head_L / _R) sit at +z of the OpenCity frame (z = -blender y); flip the car when they do not
    head_z, head_n = 0.0, 0
    for o in meshes:
        if o.name.lower().startswith('lamp_head'):
            for v in o.data.vertices:
                head_z += -(o.matrix_world @ v.co).y; head_n += 1
    flip = head_n > 0 and head_z < 0
    # a model that keeps its glass in a shared atlas material (Halden): the glass objects get a material of their own
    glass_mat = bpy.data.materials.new('Glass_Object')
    trim_mat = bpy.data.materials.new('Trim_Object')
    # a lamp material on a body, door or hatch mesh is the side marker or the rim detail, not a head or tail lamp: it becomes trim
    for o in meshes:
        if o.name.lower().startswith('lamp'): continue
        for i, slot in enumerate(o.material_slots):
            if slot.material and 'lamp' in slot.material.name.lower(): slot.material = trim_mat
    for o in meshes:
        if 'glass' in o.name.lower():
            o.data.materials.clear()
            o.data.materials.append(glass_mat)
            for p in o.data.polygons: p.material_index = 0
    bpy.ops.object.select_all(action='DESELECT')
    for o in meshes: o.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    bpy.ops.object.parent_clear(type='CLEAR_KEEP_TRANSFORM')
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    me = obj.data
    slot_names = [s.material.name if s.material else 'trim' for s in obj.material_slots]

    def centre(p):
        return sum((me.vertices[i].co for i in p.vertices), mathutils.Vector()) / len(p.vertices)
    parts = []
    for p in me.polygons:
        z = -centre(p).y
        if flip: z = -z
        parts.append(part_of(slot_names[p.material_index], z))
    me.materials.clear()   # clearing resets every face's slot, so the part ids are written after it
    for pid in range(5): me.materials.append(bpy.data.materials.new('part%d' % pid))
    for k, p in enumerate(me.polygons): p.material_index = parts[k]
    me.update()
    def dump(path, ob):
        deps = bpy.context.evaluated_depsgraph_get()
        ev = ob.evaluated_get(deps)
        mm = ev.to_mesh()
        mm.calc_loop_triangles()
        # smooth normals from the (possibly split) corner normals
        mm.calc_normals_split() if hasattr(mm, 'calc_normals_split') else None
        verts, index, remap = [], [], {}
        minz = 1e9; maxz = -1e9; minx = 1e9; maxx = -1e9; maxy = -1e9
        for t in mm.loop_triangles:
            part = mm.polygons[t.polygon_index].material_index
            for loop in t.loops:
                vi = mm.loops[loop].vertex_index
                co = mm.vertices[vi].co
                nn = mm.corner_normals[loop].vector if hasattr(mm, 'corner_normals') else mm.vertices[vi].normal
                x, y, z = co.x, co.z, -co.y   # blender -> OpenCity frame
                nx, ny, nz = nn.x, nn.z, -nn.y
                if flip:
                    x, z, nx, nz = -x, -z, -nx, -nz
                key = (round(x, 4), round(y, 4), round(z, 4), round(nx, 2), round(ny, 2), round(nz, 2), part)
                if key not in remap:
                    remap[key] = len(verts)
                    verts.append((x, y, z, nx, ny, nz, part))
                index.append(remap[key])
                minz = min(minz, z); maxz = max(maxz, z); minx = min(minx, x); maxx = max(maxx, x); maxy = max(maxy, y)
        ev.to_mesh_clear()
        # the decimated meshes keep collapsed triangles and corner normals of zero length; URP normalises the normal per pixel, so a
        # triangle drawn with zero normals is NaN (a white bloom blob on LOW); occar.repair drops the one and rebuilds the other
        verts, index = occar.repair(verts, index)
        occar.write(path, (maxz - minz, maxx - minx, maxy, minz), verts, index)
        print(f'EXPORT {model} {os.path.basename(path)} parts {sorted(set(v[6] for v in verts))} verts {len(verts)} tris {len(index)//3} length {maxz-minz:.2f} width {maxx-minx:.2f} height {maxy:.2f} minz {minz:.2f} flip {flip} headn {head_n}')

    dump(os.path.join(out, model + '.near.bytes'), obj)
    far = obj.copy(); far.data = obj.data.copy(); bpy.context.collection.objects.link(far)
    tris = sum(len(p.vertices) - 2 for p in far.data.polygons)
    mod = far.modifiers.new('far', 'DECIMATE')
    mod.ratio = min(1.0, FAR_TRIS / tris)
    dump(os.path.join(out, model + '.far.bytes'), far)
