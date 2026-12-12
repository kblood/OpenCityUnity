"""Tallow's step-through frame, utility fittings and hub-drive wheels."""
from math import cos, radians, sin, tau

from mathutils import Vector

from mesh import (X, Y, Z, arc_shell, box, coil, curve, cylinder, hoop, lathe,
                  outlines, rod, side_plate, tread, tube, tyre)


def wheel(bike, end, axle, radius):
    rigid = bike.mesh(f'Wheel_{end}')
    rubber = bike.mesh(f'Tire_{end}')
    width = bike.g['tyreWidthM']
    segments = bike.count(88, 48, 24)
    tyre(rubber, axle, radius, width, segments, 'Rubber', bike.count(14, 14, 6), touring=True)
    hoop(rigid, axle, radius - .015, .025, .017, 'Aluminium', bike.count(88, 48, 16))
    if bike.detail(0):
        tread(rubber, axle, radius, width, 'Rubber', 68, touring=True)
    rear = end == 'R'
    x, y, z = axle
    hub_radius = .039 if rear else .024
    hub = [(-.075, .009), (-.061, .012), (-.044, .014), (-.041, hub_radius),
                          (-.031, hub_radius), (-.026, hub_radius * .71), (.023, hub_radius * .71),
                          (.028, hub_radius), (.041, hub_radius), (.044, .014), (.065, .012)]
    if not bike.detail():
        hub = [(-.060, hub_radius*.75), (-.035, hub_radius), (.035, hub_radius), (.060, hub_radius*.75)]
    lathe(rigid, axle, X, hub,
          lambda i: 'Chrome' if i in (0, 3, 7, 9) else 'Aluminium', bike.count(24, 16, 8))
    spokes = bike.count(36, 24, 10)
    for i in range(spokes):
        angle = tau * i / spokes
        side = -1 if i % 2 else 1
        lace = -.25 if i % 4 < 2 else .25
        hub = (x + .035 * side, y + (hub_radius - .003) * cos(angle + lace),
               z + (hub_radius - .003) * sin(angle + lace))
        rim = (x + side * .005, y + (radius - .030) * cos(angle), z + (radius - .030) * sin(angle))
        rod(rigid, hub, rim, .00145 if bike.detail() else .002, 'Spokes', bike.count(6, 4, 3))
        if bike.detail(0):
            rod(rigid, Vector(rim).lerp(Vector(hub), .042), rim, .00225, 'Chrome', 5)
    if bike.detail():
        for angle in (.92, .92 + tau / 2):
            center = Vector((0, y + .235 * cos(angle), z + .235 * sin(angle)))
            box(rigid, center, (.040, .008, .016), 'Reflector', axis=(0, -sin(angle), cos(angle)))
        valve = (0, y - .305, z)
        rod(rigid, valve, (0, y - .322, z), .003, 'Chrome', 6)
    if rear:
        cylinder(rigid, (.057, y, z), X, .014, .042, 'Chain', bike.count(22, 14, 8))
        if bike.detail():
            cylinder(rigid, (.072, y, z), X, .011, .018, 'Aluminium', bike.count(12, 8, 6))


def frame(bike):
    g = bike.g
    body = bike.mesh('Body')
    fine = bike.count(14, 10, 6)
    bracket = g['bottomBracket']
    rear = g['rearAxle']
    seatpost = (0, .756, -.279)
    head_b = g['headTubeBottom']
    head_t = g['headTubeTop']
    axis = Vector(g['steeringAxisDir'])
    cylinder(body, (Vector(head_b) + Vector(head_t)) / 2, axis, .201, .030, 'Paint', fine)
    for point in (head_b, head_t):
        cylinder(body, point, axis, .020, .033, 'Chrome', fine)
    tube(body, [(0, .64, .397), (0, .579, .362), (0, .481, .296), (0, .391, .196),
                (0, .331, .057), (0, .303, -.053), bracket],
         [(.026, .035), (.027, .035), (.028, .037), (.027, .035),
          (.026, .033), (.025, .031), (.023, .028)], 'Paint', fine)
    tube(body, [(0, .545, .339), (0, .470, .269), (0, .405, .171), (0, .374, .041),
                (0, .377, -.095), (0, .411, -.145)], [.014, .015, .017, .017, .017, .016], 'Paint', fine)
    cylinder(body, bracket, X, .081, .030, 'Paint', fine)
    rod(body, bracket, seatpost, .0225, 'Paint', fine)
    post_end = (0, .825, -.306)
    rod(body, seatpost, post_end, .0128, 'Chrome', fine)
    cylinder(body, seatpost, (0, 1, -.33), .019, .025, 'PaintAccent', fine)
    for side in (-1, 1):
        x = side * .064
        tube(body, [(side * .035, .292, -.111), (side * .048, .288, -.252),
                    (x, .328, -.47), (x, rear[1], rear[2])],
             [.012, .0125, .012, .013], 'Paint', fine)
        tube(body, [(side * .012, .672, -.253), (side * .034, .585, -.324),
                    (x, .421, -.493), (x, rear[1], rear[2])],
             [.009, .0105, .010, .013], 'Paint', fine)
        cylinder(body, (x, rear[1], rear[2]), X, .013, .020, 'Paint', fine)
    saddle(bike, body)
    rear_kit(bike, body)
    drive(bike, body)
    if bike.detail(0):
        tube(body, [(0, .558, .354), (-.016, .496, .308), (-.018, .429, .241),
                    (-.023, .357, .093), (-.023, .328, -.123), (-.039, .367, -.342),
                    (-.056, .416, -.503)], .002, 'BlackPlastic', 5)


def saddle(bike, body):
    # A short nose, a widened rear and two exposed saddle springs.
    _, top, z = bike.g['saddleTop']
    saddle = [(-.486, top - .015, .043, .010), (-.471, top - .014, .086, .013),
              (-.432, top - .015, .097, .015), (-.389, top - .016, .081, .014),
              (-.343, top - .017, .054, .012), (-.299, top - .017, .034, .010),
              (-.253, top - .016, .029, .011), (-.236, top - .017, .018, .008)]
    outlines(body, saddle, bike.count(20, 12, 8), 'Saddle', power=.43)
    if bike.detail():
        outlines(body, [(a, y - .011, x * .95, h * .33) for a, y, x, h in saddle],
                 bike.count(16, 8, 6), 'BlackPlastic', power=.5)
    for side in (-1, 1):
        tube(body, [(side * .022, .840, -.274), (side * .020, .818, -.322),
                    (side * .044, .811, -.396), (side * .054, .828, -.446)],
             .0035, 'Chrome', bike.count(8, 6, 4))
        lower, upper = (side * .055, .801, z - .061), (side * .061, .848, z - .085)
        if bike.detail():
            coil(body, lower, upper, .013, .0026, 5, bike.count(42, 24, 10), 'Chrome', bike.count(6, 4, 3))
        else:
            rod(body, lower, upper, .013, 'Chrome', 6)


def fender(bike, part, axle, start, end):
    shape = [(-.027, .365), (-.024, .376), (-.014, .382), (0, .384),
             (.014, .382), (.024, .376), (.027, .365),
             (.024, .367), (.021, .374), (.012, .380), (0, .382),
             (-.012, .380), (-.021, .374), (-.024, .367)]
    if not bike.detail():
        shape = [(-.026, .367), (-.019, .380), (0, .384), (.019, .380), (.026, .367),
                 (.024, .369), (0, .381), (-.024, .369)]
    shape = [(x, radius - .014) for x, radius in shape]
    arc_shell(part, axle, list(reversed(shape)), radians(start), radians(end),
              bike.count(54, 28, 7), 'PaintAccent')
    x, y, z = axle
    for side in (-1, 1):
        a = radians(start + 14)
        rod(part, (side * .060, y, z), (side * .024, y + .356 * cos(a), z + .356 * sin(a)),
            .0025, 'Chrome', bike.count(8, 5, 3))


def rear_kit(bike, body):
    fender(bike, body, bike.g['rearAxle'], -117, 64)
    fine = bike.count(10, 8, 5)
    for side in (-1, 1):
        x = side * .080
        tube(body, [(side * .057, .752, -.425), (x, .756, -.461), (x, .756, -.773),
                    (side * .059, .748, -.819), (side * .032, .746, -.829)],
             .0068, 'Paint', fine)
        tube(body, [(side * .063, .36, -.55), (side * .079, .723, -.74), (x, .751, -.777)],
             .0058, 'Paint', fine)
        if bike.detail():
            rod(body, (side * .052, .716, -.430), (x, .750, -.481), .004, 'Chrome', fine)
    crossbars = (-.442, -.503, -.569, -.635, -.701, -.766, -.819) if bike.detail() else (-.442, -.569, -.701, -.819)
    for z in crossbars:
        rod(body, (-.076, .754, z), (.076, .754, z), .0047, 'Paint', fine)
    rod(body, (0, .748, -.814), (0, .616, -.798), .006, 'Aluminium', fine)
    x, y, z = bike.hp['lampTail']
    box(body, (x, y, z + .010), (.064, .032, .024), 'BlackPlastic')
    box(body, (x, y, z - .006), (.057, .025, .013), 'Lamp_Tail')
    box(body, (x, y - .019, z), (.047, .010, .013), 'Reflector', .002)
    kick = bike.mesh('Kickstand')
    pivot = bike.hp['kickstandPivot']
    cylinder(kick, pivot, X, .024, .017, 'Aluminium', fine)
    tube(kick, [pivot, (-.092, .244, -.212), (-.108, .222, -.344), (-.113, .207, -.432)],
         [.008, .007, .006, .007], 'Aluminium', fine)
    box(kick, (-.113, .205, -.435), (.024, .023, .033), 'BlackPlastic', .003)


def drive(bike, body):
    fine = bike.count(12, 8, 6)
    front = bike.g['bottomBracket']
    # The curved top of the right-hand guard floats above the chain and follows the chainring.
    side_plate(body, [(-.594, .379), (-.541, .398), (-.208, .375), (-.126, .395),
                      (-.064, .389), (-.016, .361), (.007, .315), (.002, .265), (-.03, .220),
                      (-.086, .198), (-.145, .204), (-.189, .24), (-.206, .293), (-.580, .334)],
               .076, .096, 'PaintAccent', .004)
    side_plate(body, [(-.54, .376), (-.174, .358), (-.134, .365), (-.14, .345), (-.54, .354)],
               .095, .099, 'Paint', .001)
    chain = [(.064, .366, -.553), (.064, .333, -.588), (.064, .307, -.556), (.064, .196, -.107),
             (.064, .208, -.056), (.064, .273, -.021), (.064, .330, -.065), (.064, .355, -.118)]
    tube(body, chain, (.0034,) * len(chain), 'Chain', 5, closed=True)
    crank = bike.mesh('Crank')
    x, y, z = front
    cylinder(crank, front, X, .109, .016, 'Chrome', fine)
    cylinder(crank, (.067, y, z), X, .010, .079, 'Chain', bike.count(38, 19, 10))
    cylinder(crank, (.071, y, z), X, .011, .051, 'Aluminium', fine)
    for side, label in ((-1, 'L'), (1, 'R')):
        pedal = bike.mesh('Pedal_' + label)
        px, py, pz = bike.pedals[label]
        tube(crank, [(side * .053, y, z), (side * .084, y, z),
                     (side * .112, y + (py-y)*.70, pz*.70 + z*.30), (side * .119, py, pz)],
             [(.012, .016), (.011, .014), (.009, .012), (.012, .013)], 'Aluminium', fine)
        cylinder(pedal, (side * .148, py, pz), X, .070, .009, 'Chrome', fine)
        if not bike.detail():
            box(pedal, (px, py, pz), (.089, .016, .060), 'BlackPlastic')
            continue
        for offset in (-.026, .026):
            box(pedal, (px, py, pz + offset), (.087, .016, .015), 'BlackPlastic', .003)
            box(pedal, (px, py, pz + offset * 1.28), (.069, .009, .006), 'Reflector', .001)
        box(pedal, (side * .188, py, pz), (.013, .016, .057), 'BlackPlastic', .003)
        box(pedal, (side * .115, py, pz), (.015, .016, .057), 'BlackPlastic', .003)


def front(bike):
    g = bike.g
    steer = bike.mesh('Steer_F')
    fork = bike.mesh('Fork_Lower')
    bar = bike.mesh('Handlebar')
    axle = g['frontAxle']
    fine = bike.count(12, 8, 6)
    head = Vector(g['headTubeBottom'])
    top = g['stemTop']
    rod(steer, head, top, .016, 'Chrome', fine)
    box(steer, head, (.113, .033, .035), 'Paint')
    for side, key in ((-1, 'gripL'), (1, 'gripR')):
        x = side * .061
        tube(fork, [(side * .040, head.y, head.z), (side * .050, .557, .419),
                    (side * .056, .478, .461), (x, .401, .519), (x, axle[1], axle[2])],
             [(.015, .021), (.014, .019), (.012, .017), (.008, .012), (.011, .014)], 'Paint', fine)
        cylinder(fork, (x, axle[1], axle[2]), X, .014, .015, 'Chrome', fine)
        grip = Vector(bike.hp[key])
        outer = grip + Vector((side * .026, .001, -.017))
        inner = grip + Vector((-side * .079, -.003, .047))
        sweep = [top, (side * .055, .964, .306), (side * .111, 1.030, .294),
                 (side * .151, 1.064, .268), (side * .175, 1.057, .255), inner, grip, outer]
        tube(bar, curve(sweep, bike.count(3, 2, 1)), .0107, 'Chrome', fine)
        tube(bar, [inner, inner.lerp(outer, .11), outer, outer.lerp(inner, -.05)],
             [.013, .017, .016, .0135], 'BlackPlastic', fine)
        if bike.detail():
            for i in range(bike.count(11, 6, 1)):
                center = inner.lerp(outer, (i + 1) / (bike.count(11, 6, 1) + 1))
                cylinder(bar, center, outer - inner, .0031, .0173, 'Rubber', fine, .0005)
            lever = (side * .197, 1.015, .238)
            tube(bar, [lever, (side * .224, 1.004, .239), (side * .267, 1.002, .216),
                       (side * .287, 1.007, .199)], [.005, .004, .003, .005], 'Aluminium', 7)
        if bike.detail(0):
            cable_start = (side * .202, 1.005, .236)
            if side < 0:
                path = [cable_start, (-.141, .971, .301), (-.085, .829, .390), (-.058, .659, .410),
                        (-.061, .548, .442), (-.062, .430, .511), (-.062, .396, .542)]
                tube(fork, curve(path, 3), .0021, 'BlackPlastic', 5)
            else:
                path = [cable_start, (.148, .966, .302), (.056, .822, .365), (.030, .650, .391)]
                tube(steer, curve(path, 3), .0021, 'BlackPlastic', 5)
    if bike.detail():
        # A compact roller brake with a torque arm fixed to the left fork blade.
        brake = (-.054, axle[1], axle[2])
        cylinder(fork, brake, X, .015, .034, 'Aluminium', bike.count(20, 12, 6))
        cylinder(fork, (-.063, axle[1], axle[2]), X, .006, .025, 'Chrome',
                 bike.count(16, 10, 6))
        tube(fork, [(-.065, .374, .555), (-.066, .400, .541), (-.060, .436, .512)],
             [(.005, .010), (.007, .009), (.005, .006)], 'Aluminium', fine, ref=X, square=.56)
    # Bell and front light.
    bell = (-.153, 1.101, .268)
    lathe(bar, bell, Y, [(-.009, .020), (0, .022), (.009, .021), (.017, .016), (.019, .003)],
          'Chrome', bike.count(20, 12, 8))
    rod(bar, (-.153, 1.072, .268), bell, .006, 'Chrome', fine)
    rod(bar, (-.164, 1.098, .259), (-.185, 1.094, .246), .004, 'BlackPlastic', fine)
    lamp = Vector(bike.hp['lampHead'])
    rod(steer, (0, .613, .438), lamp - .038 * Z, .007, 'Aluminium', fine)
    lathe(steer, lamp, Z, [(-.091, .022), (-.072, .029), (-.039, .041),
                          (-.013, .041), (-.004, .039)], 'BlackPlastic', bike.count(32, 16, 10))
    lathe(steer, lamp, Z, [(-.026, .041), (-.012, .044), (-.004, .042), (0, .039)],
          'Chrome', bike.count(32, 16, 10))
    lathe(steer, lamp, Z, [(-.003, .038), (0, .036), (.004, .030), (.006, .013)],
          lambda i: 'Lens' if i == 0 else 'Lamp_Head', bike.count(32, 16, 10))
    fender(bike, fork, axle, -117, 43)


def build(bike):
    g = bike.g
    axle_f, axle_r = g['frontAxle'], g['rearAxle']
    bike.node('Body', (0, 0, 0))
    bike.node('Steer_F', g['headTubeTop'], 'Body', up=g['steeringAxisDir'])
    bike.node('Fork_Lower', g['headTubeBottom'], 'Steer_F', up=g['steeringAxisDir'])
    bike.node('Handlebar', g['stemTop'], 'Steer_F')
    bike.node('Wheel_F', axle_f, 'Fork_Lower')
    bike.node('Tire_F', axle_f, 'Wheel_F')
    bike.node('Steer_R', axle_r, 'Body')
    bike.node('Wheel_R', axle_r, 'Steer_R')
    bike.node('Tire_R', axle_r, 'Wheel_R')
    bike.node('Crank', g['bottomBracket'], 'Body')
    # The rig's rest pose is right crank forward/down, left crank 180 degrees opposite.
    _, y, z = g['bottomBracket']
    angle = radians(28)
    length = g['crankLengthM']
    bike.pedals = {}
    for side, label in ((-1, 'L'), (1, 'R')):
        point = (side * g['pedalSpindleX'], y - side * length * sin(angle), z + side * length * cos(angle))
        bike.pedals[label] = point
        bike.node('Pedal_' + label, point, 'Crank')
        bike.node('HP_Foot_' + label, point, 'Pedal_' + label)
    bike.node('Kickstand', bike.hp['kickstandPivot'], 'Body')
    for name, key, parent in (('Seat', 'seat', 'Body'), ('Grip_L', 'gripL', 'Handlebar'),
                              ('Grip_R', 'gripR', 'Handlebar'), ('FootDown_L', 'footDownL', 'Body'),
                              ('LampHead', 'lampHead', 'Steer_F'), ('LampTail', 'lampTail', 'Body')):
        bike.hard_point('HP_' + name, key, parent)
    bike.node('HP_FrontAxle', axle_f, 'Wheel_F')
    bike.node('HP_RearAxle', axle_r, 'Wheel_R')
    for bike.lod in range(3):
        frame(bike)
        front(bike)
        wheel(bike, 'F', axle_f, g['wheelRadiusFM'])
        wheel(bike, 'R', axle_r, g['wheelRadiusRM'])
