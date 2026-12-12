"""Procedural mesh primitives. Coordinates passed to the modeller are Unity metres."""
from math import cos, sin, tau

import bpy
from mathutils import Matrix, Vector

# Blender studio space: up +Z, front -Y. Unity reads FBX with a reflected X axis.
STUDIO = Matrix(((-1, 0, 0), (0, 0, -1), (0, 1, 0)))
FBX_REFLECTION = Matrix.Diagonal((-1, 1, 1))
X = Vector((1, 0, 0))
Y = Vector((0, 1, 0))
Z = Vector((0, 0, 1))


def lerp(a, b, t):
    return a + (b - a) * t


def rings_between(start, stop, count):
    return [lerp(start, stop, step / count) for step in range(count + 1)]


def srgb_linear(value):
    return value / 12.92 if value <= 0.04045 else ((value + 0.055) / 1.055) ** 2.4


def make_material(name, colour, metal, rough, emission=0):
    rgb = tuple(srgb_linear(int(colour.lstrip('#')[i:i + 2], 16) / 255) for i in (0, 2, 4))
    mat = bpy.data.materials.new(name)
    mat.diffuse_color = (*rgb, 1)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get('Principled BSDF')
    bsdf.inputs['Base Color'].default_value = (*rgb, 1)
    bsdf.inputs['Metallic'].default_value = metal
    bsdf.inputs['Roughness'].default_value = rough
    bsdf.inputs['Emission Color'].default_value = (*rgb, 1)
    bsdf.inputs['Emission Strength'].default_value = emission
    if name.startswith('Paint'):
        bsdf.inputs['Coat Weight'].default_value = .36
        bsdf.inputs['Coat Roughness'].default_value = .24
    return mat


# Shared appearance values are also read by the Unity asset builder.
class Mesh:
    def __init__(self, lod):
        self.lod = lod
        self.vertices = []
        self.faces = []
        self.styles = []

    def surface(self, rings, style, *, loop=False, cap=True, smooth=True):
        """Stitch equally sampled perimeter loops. Each item must be a complete ring."""
        start = len(self.vertices)
        sides = len(rings[0])
        self.vertices.extend(v for ring in rings for v in ring)
        for i in range(len(rings) if loop else len(rings) - 1):
            a = start + i * sides
            b = start + ((i + 1) % len(rings)) * sides
            slot = style(i) if callable(style) else style
            for j in range(sides):
                k = (j + 1) % sides
                self.faces.append((a + j, a + k, b + k, b + j))
                self.styles.append((slot, smooth))
        if not loop and cap:
            end = start + (len(rings) - 1) * sides
            self.faces.extend((tuple(reversed(range(start, start + sides))), tuple(range(end, end + sides))))
            self.styles.extend(((style(0) if callable(style) else style, False),
                                (style(len(rings) - 2) if callable(style) else style, False)))

    def build(self, name, parent, materials):
        reverse = [tuple(reversed(face)) for face in self.faces]
        inverse = parent.matrix_world.inverted()
        mesh = bpy.data.meshes.new(name)
        mesh.from_pydata([inverse @ (STUDIO @ Vector(v)) for v in self.vertices], [], reverse)
        used = list(dict.fromkeys(slot for slot, _ in self.styles))
        slots = {name: index for index, name in enumerate(used)}
        for slot in used:
            mesh.materials.append(materials[slot])
        for polygon, (slot, smooth) in zip(mesh.polygons, self.styles):
            polygon.material_index = slots[slot]
            polygon.use_smooth = smooth
        mesh.update()
        uv = mesh.uv_layers.new(name='Surface').uv
        for polygon in mesh.polygons:
            points = [Vector(self.vertices[index]) for index in polygon.vertices]
            normal = (points[1] - points[0]).cross(points[2] - points[0])
            axis = max(range(3), key=lambda i: abs(normal[i]))
            u, v = (axis + 1) % 3, (axis + 2) % 3
            # Procedural micro-normal mapping at a consistent scale in metres.
            for loop, point in zip(polygon.loop_indices, points):
                uv[loop].vector = (point[u] / .035, point[v] / .035)
        obj = bpy.data.objects.new(name, mesh)
        bpy.context.collection.objects.link(obj)
        obj.parent = parent
        mesh.calc_loop_triangles()
        return obj, len(mesh.loop_triangles)


class Bike:
    def __init__(self, spec, finishes):
        self.spec = spec
        self.g = spec['geometry']
        self.hp = spec['hardPoints']
        self.nodes = {}
        self.finishes = {}
        for name in spec['materials']:
            colour, metal, rough = finishes[name]
            if name == 'Paint':
                colour = spec['paint']['default']
            if name == 'PaintAccent':
                colour = spec['paint']['accent']
            emission = .18 if name.startswith('Lamp_') else 0
            self.finishes[name] = make_material(name, colour, metal, rough, emission)
        self.meshes = {}
        self.lod = 0

    def node(self, name, xyz, parent=None, *, up=Y):
        obj = bpy.data.objects.new(name, None)
        bpy.context.collection.objects.link(obj)
        obj.empty_display_size = .023
        if parent:
            obj.parent = self.nodes[parent]
        up = Vector(up).normalized()
        forward = X.cross(up)
        rotation = Matrix((X, up, forward)).transposed()
        matrix = (STUDIO @ rotation @ FBX_REFLECTION).to_4x4()
        matrix.translation = STUDIO @ Vector(xyz)
        obj.matrix_world = matrix
        self.nodes[name] = obj
        bpy.context.view_layer.update()
        return obj

    def hard_point(self, name, spec_key, parent):
        self.node(name, self.hp[spec_key], parent)

    def mesh(self, name):
        key = name, self.lod
        if key not in self.meshes:
            self.meshes[key] = Mesh(self.lod)
        return self.meshes[key]

    def count(self, high, medium, low):
        return (high, medium, low)[self.lod]

    def detail(self, last=1):
        return self.lod <= last

    def finish(self):
        missing = set(self.spec['nodes']['required']) - self.nodes.keys()
        if missing:
            raise ValueError(f'Missing rig nodes: {sorted(missing)}')
        objects = []
        totals = [0, 0, 0]
        used = set()
        for (part, lod), mesh in self.meshes.items():
            obj, triangles = mesh.build(f'{part}_LOD{lod}', self.nodes[part], self.finishes)
            objects.append(obj)
            totals[lod] += triangles
            used.update(slot for slot, _ in mesh.styles)
        for lod, triangles in enumerate(totals):
            if triangles > self.spec['lodTriangles'][f'lod{lod}']:
                raise ValueError(f'LOD{lod}: {triangles} exceeds budget')
        if used != self.finishes.keys():
            raise ValueError(f'Unused materials: {sorted(self.finishes.keys() - used)}')
        return objects, totals


def section(a, b, power=1):
    """Sample a regular ellipse or a rounded rectangle with the same winding."""
    def shape(angle):
        c, s = cos(angle), sin(angle)
        return a * abs(c)**power * (1 if c >= 0 else -1), b * abs(s)**power * (1 if s >= 0 else -1)
    return shape


def curve(points, subdivisions):
    """Sample a Catmull-Rom spline through the authored bend stations."""
    points = [Vector(point) for point in points]
    if subdivisions == 1:
        return points
    controls = [points[0], *points, points[-1]]
    result = []
    for a, b, c, d in zip(controls, controls[1:], controls[2:], controls[3:]):
        for i in range(subdivisions):
            t = i / subdivisions
            result.append(.5 * (2*b + (c-a)*t + (2*a-5*b+4*c-d)*t*t + (-a+3*b-3*c+d)*t*t*t))
    return [*result, points[-1]]


def tube(mesh, path, radii, style, sides, *, ref=None, square=1, closed=False):
    """Sweep a circular or oval section along a polyline with a consistent frame."""
    path = [Vector(point) for point in path]
    if mesh.lod == 2:
        sides = min(5, sides)
        if len(path) > 3 and not closed:
            indices = list(range(0, len(path)-1, 2)) + [len(path)-1]
            path = [path[index] for index in indices]
            if not isinstance(radii, (int, float)):
                radii = [radii[index] for index in indices]
    if isinstance(radii, (int, float)):
        radii = [radii] * len(path)
    tangent = (path[1] - path[0]).normalized()
    if ref is None:
        ref = X if abs(tangent.dot(X)) < .88 else Y
    frame = Vector(ref)
    rings = []
    for i, point in enumerate(path):
        before = path[i - 1] if i > 0 or closed else point
        after = path[(i + 1) % len(path)] if i + 1 < len(path) or closed else point
        tangent = (after - before).normalized()
        u = frame - tangent * frame.dot(tangent)
        if u.length < .00001:
            u = tangent.cross(Z if abs(tangent.dot(Z)) < .88 else Y)
        u.normalize()
        v = tangent.cross(u)
        frame = u
        radius = radii[i]
        shape = section(radius, radius, square) if isinstance(radius, (int, float)) else section(*radius, square)
        ring = []
        for j in range(sides):
            a, b = shape(tau * j / sides)
            ring.append(point + a * u + b * v)
        rings.append(ring)
    mesh.surface(rings, style, loop=closed)


def rod(mesh, a, b, radius, style, sides):
    tube(mesh, [a, b], radius, style, sides)


def cylinder(mesh, center, axis, depth, radius, style, sides, bevel=.002):
    center, axis = Vector(center), Vector(axis).normalized()
    a, b = center - depth / 2 * axis, center + depth / 2 * axis
    bevel = min(bevel, radius * .4, depth * .25) if mesh.lod < 2 else 0
    if bevel:
        tube(mesh, [a, a + bevel * axis, b - bevel * axis, b],
             [radius - bevel, radius, radius, radius - bevel], style, sides)
    else:
        rod(mesh, a, b, radius, style, sides)


def box(mesh, center, size, style, bevel=.004, axis=Z):
    center = Vector(center)
    axis = Vector(axis).normalized()
    width, height, length = size
    a, b = center - axis * length / 2, center + axis * length / 2
    bevel = min(bevel, width / 4, height / 4, length / 4) if mesh.lod < 2 else 0
    if bevel:
        inner = (width / 2 - bevel, height / 2 - bevel)
        outer = (width / 2, height / 2)
        tube(mesh, [a, a + bevel * axis, b - bevel * axis, b], [inner, outer, outer, inner],
             style, 8, square=.32)
    else:
        u = (X - axis * axis.dot(X)).normalized()
        if u.length < .00001:
            u = Y
        v = axis.cross(u)
        mesh.surface([[point + i * width/2 * u + j * height/2 * v
                       for i, j in ((-1,-1), (1,-1), (1,1), (-1,1))] for point in (a, b)], style, smooth=False)


def lathe(mesh, center, direction, profile, style, sides, *, torus=False):
    """Sweep an axial (offset, radius) profile around a wheel/lamp axis."""
    center, direction = Vector(center), Vector(direction).normalized()
    up = Y if abs(direction.dot(Y)) < .9 else Z
    u = (up - direction * direction.dot(up)).normalized()
    v = direction.cross(u)
    if mesh.lod == 2 and not torus and len(profile) > 3:
        profile = profile[:-1:2] + [profile[-1]]
        sides = min(sides, 8)
    rings = []
    for j in range(sides):
        angle = tau * j / sides
        ray = cos(angle) * u + sin(angle) * v
        rings.append([center + direction * offset + ray * radius for offset, radius in profile])
    # Surface expects transverse loops along its first argument. The profile runs
    # clockwise in axial/radial coordinates for the closed lathe winding.
    if torus:
        mesh.surface([list(reversed(ring)) for ring in rings], style, loop=True)
    else:
        axial_rings = [list(ring) for ring in zip(*rings)]
        mesh.surface(axial_rings, style)


def arc_shell(mesh, center, profile, start, stop, steps, style):
    """Curved sheet such as a mudguard. Profile is a closed (across, radius) section."""
    cx, cy, cz = center
    rings = [[(cx + x, cy + radius * cos(a), cz + radius * sin(a)) for x, radius in profile]
             for a in rings_between(start, stop, steps)]
    mesh.surface(rings, style)


def outlines(mesh, stations, samples, style, *, power=.72):
    """Loft horizontal transverse sections along Z. Each station is z, center y, half-width, half-height."""
    if mesh.lod == 2:
        stations = stations[:-1:2] + [stations[-1]]
    rings = []
    for z, y, width, height in stations:
        shape = section(width, height, power)
        rings.append([(x, y + dy, z) for x, dy in (shape(tau * i / samples) for i in range(samples))])
    mesh.surface(rings, style)


def side_plate(mesh, outline, x_inner, x_outer, style, bevel=.004):
    """Bevel a planar panel from a counter-clockwise (z, y) outline."""
    center = sum((Vector(p) for p in outline), Vector((0, 0))) / len(outline)
    outer = [Vector(p) for p in outline]
    signed_area = sum(a.x * b.y - a.y * b.x for a, b in zip(outer, outer[1:] + outer[:1]))
    if signed_area > 0:
        outer.reverse()
    inner = [point.lerp(center, min(.42, bevel / (point - center).length)) for point in outer]
    rings = [[(x, y, z) for z, y in path] for x, path in
             ((x_inner, inner), (x_inner + bevel, outer), (x_outer - bevel, outer), (x_outer, inner))]
    if mesh.lod == 2:
        rings = [[(x, y, z) for z, y in outer] for x in (x_inner, x_outer)]
    mesh.surface(rings, style, smooth=False)


def coil(mesh, start, end, radius, wire, turns, steps, style, sides):
    start, end = Vector(start), Vector(end)
    tangent = (end - start).normalized()
    u = (X - tangent * tangent.dot(X)).normalized()
    v = tangent.cross(u)
    points = []
    for j in range(steps + 1):
        t = j / steps
        angle = t * tau * turns
        points.append(start.lerp(end, t) + radius * (cos(angle) * u + sin(angle) * v))
    tube(mesh, points, wire, style, sides, ref=tangent)


def tyre(mesh, axle, radius, width, segments, style, sides, *, touring):
    """Rounded cross section with a fine, moulded sidewall shoulder."""
    half = width / 2
    if sides == 6:
        shape = [(-.72, .62), (-1, .34), (0, 0), (1, .34), (.72, .62), (0, .7)]
    else:
        shape = [(-.58, .82), (-.88, .70), (-1, .50), (-.94, .36), (-.72, .19),
                 (-.37, .055), (0, 0), (.37, .055), (.72, .19), (.94, .36),
                 (1, .50), (.88, .70), (.58, .82), (0, .88)]
    height = width * (.72 if touring else .58)
    profile = [(half * a, radius - height * b) for a, b in shape]
    lathe(mesh, axle, X, profile, style, segments, torus=True)


def hoop(mesh, axle, edge, width, height, style, sides):
    half = width / 2
    profile = [(-half, edge - height), (-half, edge - .002), (-half * .65, edge),
               (half * .65, edge), (half, edge - .002), (half, edge - height),
               (half * .7, edge - height - .002), (-half * .7, edge - height - .002)]
    if mesh.lod == 2:
        profile = [(-half, edge-height), (-half, edge), (half, edge), (half, edge-height)]
    lathe(mesh, axle, X, profile, style, sides, torus=True)


def tread(mesh, axle, radius, width, style, count, *, touring):
    """Moulded shoulder blocks. They follow the crown and stay within the design radius."""
    cx, cy, cz = axle
    height = width * (.72 if touring else .58)
    for i in range(count):
        angle = tau * i / count
        for sign in (-1, 1):
            a = angle + (tau / count * .5 if sign < 0 else 0)
            path = []
            for across, offset, depression in ((.35, -.013, .055), (.55, 0, .115), (.78, .025, .24)):
                r = radius - height * depression + (.0015 if touring else .002)
                path.append((cx + width / 2 * across * sign, cy + r * cos(a + offset), cz + r * sin(a + offset)))
            tube(mesh, path, .0014 if touring else .0022, style, 4, ref=X)
