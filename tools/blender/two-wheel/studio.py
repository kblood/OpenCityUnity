"""Neutral studio review cameras and orthographic hard-point annotations."""
import bpy
from mathutils import Matrix, Vector

from mesh import STUDIO, make_material


def position(x, y, z):
    return STUDIO @ Vector((x, y, z))


def aim(obj, where):
    obj.rotation_euler = (Vector(where) - obj.location).to_track_quat('-Z', 'Y').to_euler()


def softbox(name, xyz, target, power, size, colour):
    data = bpy.data.lights.new(name, 'AREA')
    data.shape = 'DISK'
    data.energy = power
    data.size = size
    data.color = colour
    obj = bpy.data.objects.new(name, data)
    bpy.context.collection.objects.link(obj)
    obj.location = STUDIO @ Vector(xyz)
    aim(obj, STUDIO @ Vector(target))


def setup():
    scene = bpy.context.scene
    scene.render.engine = 'CYCLES'
    scene.cycles.device = 'CPU'
    scene.cycles.samples = 24
    scene.cycles.use_denoising = True
    scene.cycles.max_bounces = 5
    scene.render.threads_mode = 'FIXED'
    scene.render.threads = 4
    scene.render.image_settings.file_format = 'JPEG'
    scene.render.image_settings.quality = 89
    scene.view_settings.view_transform = 'AgX'
    scene.view_settings.exposure = -.48
    scene.world = bpy.data.worlds.new('Studio ambient')
    scene.world.use_nodes = True
    background = scene.world.node_tree.nodes.get('Background')
    background.inputs['Color'].default_value = (.58, .62, .68, 1)
    background.inputs['Strength'].default_value = .35
    bpy.ops.mesh.primitive_plane_add(size=200, location=(0, 0, -.006))
    bpy.context.object.name = 'Studio sweep'
    bpy.context.object.data.materials.append(make_material('Studio concrete', '#A8A9AA', 0, .8))

    softbox('Large key', (2.1, 3.8, 2.5), (0, .5, 0), 590, 4.0, (1, .95, .88))
    softbox('Backdrop and rim', (-1.9, 3.0, -1.6), (0, .6, 0), 550, 3.2, (.88, .94, 1))
    softbox('Long fill', (2.8, 1.65, -2.35), (0, .48, 0), 245, 2.9, (1, .98, .93))
    softbox('Left bounce', (-2.0, 1.28, 1.8), (0, .36, 0), 115, 2.2, (.92, .95, 1))

    cam = bpy.data.objects.new('Review camera', bpy.data.cameras.new('Review camera'))
    bpy.context.collection.objects.link(cam)
    cam.data.lens = 55
    scene.camera = cam
    return scene, cam


def camera(cam, eye, target, *, ortho=None):
    cam.location = STUDIO @ Vector(eye)
    aim(cam, STUDIO @ Vector(target))
    cam.data.type = 'ORTHO' if ortho else 'PERSP'
    if ortho:
        cam.data.ortho_scale = ortho


def render(scene, filename, width, height):
    scene.render.resolution_x = width
    scene.render.resolution_y = height
    scene.render.resolution_percentage = 100
    scene.render.filepath = str(filename)
    print(f'[two-wheel] rendering {filename.name}', flush=True)
    bpy.ops.render.render(write_still=True)


def overlay_material(name, colour):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    nodes.clear()
    emission = nodes.new('ShaderNodeEmission')
    emission.inputs['Color'].default_value = (*colour, 1)
    out = nodes.new('ShaderNodeOutputMaterial')
    mat.node_tree.links.new(emission.outputs[0], out.inputs[0])
    return mat


def link_overlay(obj):
    bpy.context.collection.objects.link(obj)
    obj.visible_shadow = False
    return obj


def wire(name, points, material, width=.0017):
    shape = bpy.data.curves.new(name, 'CURVE')
    shape.dimensions = '3D'
    shape.bevel_depth = width
    shape.bevel_resolution = 2
    spline = shape.splines.new('POLY')
    spline.points.add(len(points) - 1)
    for vertex, point in zip(spline.points, points):
        vertex.co = (*point, 1)
    shape.materials.append(material)
    return link_overlay(bpy.data.objects.new(name, shape))


def text(name, label, xy, material, *, align='LEFT', size=.036, depth=.67):
    data = bpy.data.curves.new(name, 'FONT')
    data.body = label
    data.align_x = align
    data.size = size
    data.materials.append(material)
    obj = link_overlay(bpy.data.objects.new(name, data))
    obj.location = position(depth, xy[1], xy[0])
    # Font local X points right along the screen, local Y points up.
    obj.rotation_euler = Matrix(((0, 0, -1), (-1, 0, 0), (0, 1, 0))).to_euler()
    return obj


def annotations(bike):
    ink = overlay_material('Annotation ink', (.026, .071, .090))
    pin = overlay_material('Annotation pins', (.030, .390, .433))
    title = overlay_material('Annotation title', (.035, .063, .076))
    basalt = bike.spec['id'] == 'basalt_roadster'
    items = [
        ('Seat', ['HP_Seat'], -.51, 1.100),
        ('Grips L / R', ['HP_Grip_L', 'HP_Grip_R'], .06, 1.220),
        ('Front axle', ['HP_FrontAxle'], 1.07 if basalt else .89, .245),
        ('Rear axle', ['HP_RearAxle'], -1.14 if basalt else -.99, .245),
        ('Headlamp', ['HP_LampHead'], .94 if basalt else .86, 1.075 if basalt else .91),
        ('Tail lamp', ['HP_LampTail'], -1.20 if basalt else -1.06, .94 if basalt else .75),
        ('Stand pivot', ['Kickstand'], -.48, -.10),
        ('Foot-down L', ['HP_FootDown_L'], .19, -.105),
    ]
    if basalt:
        items.extend([
            ('Pegs L / R', ['HP_Foot_L', 'HP_Foot_R'], .39, .145),
            ('Indicators F', ['HP_Indicator_FL', 'HP_Indicator_FR'], .99, .85),
            ('Indicators R', ['HP_Indicator_RL', 'HP_Indicator_RR'], -1.19, .57),
        ])
    else:
        items.extend([
            ('Pedal L', ['HP_Foot_L'], -.20, .58),
            ('Pedal R', ['HP_Foot_R'], .16, .30),
        ])
    objects = [text('Review heading', bike.spec['name'].upper() + ' / MODEL HARD POINTS',
                    (-1.25, 1.365), title, size=.049)]
    for label, names, lx, ly in items:
        world = bike.nodes[names[0]].matrix_world.translation
        z, y = -world.y, world.z
        align = 'RIGHT' if lx < z else 'LEFT'
        shoulder = lx + (.016 if align == 'RIGHT' else -.016)
        line_y = ly + .014
        objects.append(text(label, label, (lx, ly), ink, align=align))
        objects.append(wire(label + ' leader', [
            position(.62, y, z), position(.62, line_y, (z + shoulder) / 2),
            position(.62, line_y, shoulder),
        ], ink))
        for dz, dy in ((.010, 0), (0, .010)):
            objects.append(wire(label + ' pin', [position(.65, y - dy, z - dz),
                                                  position(.65, y + dy, z + dz)], pin, .0026))
    return objects


def strip(scene, cam, meshes, out):
    clones = []
    bpy.context.view_layer.update()
    for obj in meshes:
        lod = int(obj.name[-1])
        copy = obj.copy()
        bpy.context.collection.objects.link(copy)
        copy.parent = None
        copy.matrix_world = obj.matrix_world.copy()
        copy.location += position(0, 0, (lod - 1) * 2.43)
        copy.hide_render = False
        copy.hide_set(False)
        clones.append(copy)
        obj.hide_render = True
    ink = overlay_material('LOD caption ink', (.035, .063, .076))
    for lod in range(3):
        clones.append(text('LOD caption', f'LOD {lod}', ((lod - 1) * 2.43, 1.33),
                           ink, size=.085, align='CENTER'))
    camera(cam, (7, .655, 0), (0, .655, 0), ortho=7.37)
    render(scene, out, 1440, 365)
    for obj in clones:
        bpy.data.objects.remove(obj, do_unlink=True)


def review(identifier, bike, meshes, output):
    scene, cam = setup()
    for obj in meshes:
        obj.hide_render = not obj.name.endswith('_LOD0')
        obj.hide_set(False)
    prefix = 'tallow' if identifier == 'tallow_city' else 'basalt'
    target_y = .55 if prefix == 'basalt' else .51
    camera(cam, (2.43, 1.47, 2.88), (0, target_y, 0))
    render(scene, output / f'{prefix}-front.jpg', 1024, 726)
    camera(cam, (2.78 if prefix == 'tallow' else -2.78, 1.73, -2.53), (0, target_y, -.035))
    render(scene, output / f'{prefix}-rear.jpg', 1024, 726)

    panel = bpy.data.meshes.new('Orthographic studio backing')
    panel.from_pydata([position(-3, y, z) for y, z in ((-2,-5),(3,-5),(3,5),(-2,5))], [], [(0,1,2,3)])
    panel.materials.append(overlay_material('Orthographic backdrop', (.52, .54, .56)))
    link_overlay(bpy.data.objects.new('Orthographic studio backing', panel))
    points = annotations(bike)
    camera(cam, (6, .625, 0), (0, .625, 0), ortho=3.10)
    render(scene, output / f'{prefix}-side.jpg', 1240, 710)
    for obj in points:
        bpy.data.objects.remove(obj, do_unlink=True)
    strip(scene, cam, meshes, output / f'{prefix}-lods.jpg')
