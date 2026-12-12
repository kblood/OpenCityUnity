"""Basalt's roadster chassis, parallel twin and running gear."""
from math import asin, cos, pi, radians, sin, tau

from mathutils import Vector

from mesh import (X, Y, Z, arc_shell, box, coil, curve, cylinder, hoop, lathe,
                  outlines, rod, section, side_plate, tread, tube, tyre)


def radial(axle, x, r, angle):
    return (x, axle[1] + r * cos(angle), axle[2] + r * sin(angle))


def brake_disc(bike, mesh, axle, x, radius):
    pos = (x, axle[1], axle[2])
    if not bike.detail(0):
        hoop(mesh, pos, radius, .008, .034, 'BrushedSteel', bike.count(24, 20, 12))
        return
    sides = bike.count(48, 28, 16)
    hoop(mesh, pos, radius, .0055, .020, 'BrushedSteel', sides)
    hoop(mesh, pos, radius - .031, .0055, .011, 'BrushedSteel', sides)
    for i in range(12):
        # The scalloped gap between the rings is bridged by twelve floating rotor tabs.
        a = i * tau / 12
        box(mesh, radial(axle, x, radius - .024, a), (.0060, .020, .014), 'BrushedSteel', .001,
            (0, cos(a), sin(a)))
        if i % 2 == 0:
            rod(mesh, radial(axle, x, .042, a + .17), radial(axle, x, radius - .041, a),
                .007, 'EngineBlack', bike.count(8, 6, 4))
            cylinder(mesh, radial(axle, x, radius - .043, a), X, .009, .0045, 'Aluminium', 8, .001)


def wheels(bike, end, axle, radius, width):
    rubber = bike.mesh(f'Tire_{end}')
    rim = bike.mesh(f'Wheel_{end}')
    is_front = end == 'F'
    segments = bike.count(96, 48, 20)
    tyre(rubber, axle, radius, width, segments, 'Rubber', bike.count(14, 14, 6), touring=False)
    if bike.detail(0):
        tread(rubber, axle, radius, width, 'Rubber', 44, touring=False)
    wheel_edge = radius - width * .42
    hoop(rim, axle, wheel_edge, width * .79, .017, 'EngineBlack', bike.count(88, 36, 16))
    if bike.detail(0):
        for side in (-1, 1):
            hoop(rim, (side * width * .383, axle[1], axle[2]), wheel_edge - .005, .006, .004,
                 'Aluminium', bike.count(72, 32, 16))
    hub_radius = .050 if is_front else .064
    hub_depth = .164 if is_front else .224
    lathe(rim, axle, X, [(-hub_depth/2, .024), (-.060, hub_radius), (-.025, hub_radius*.83),
                         (.030, hub_radius*.83), (.055, hub_radius), (hub_depth/2, .024)],
          'EngineBlack', bike.count(24, 14, 8))
    # Swept cast spokes root deep at the hub, then split at the rim.
    for i in range(5):
        a = i * tau / 5
        base = radial(axle, 0, hub_radius * .80, a)
        split = radial(axle, 0, wheel_edge * .63, a + .21)
        if bike.detail():
            rod(rim, base, split, .015, 'EngineBlack', bike.count(8, 6, 4))
            for branch in (-1, 1):
                outer = radial(axle, branch * width * .18, wheel_edge - .010, a + .29 + branch * .12)
                tube(rim, [split, radial(axle, branch * width * .09, wheel_edge * .83, a + .28 + branch * .07), outer],
                     [(.018, .013), (.013, .011), (.012, .012)], 'EngineBlack',
                     bike.count(8, 6, 4), square=.60)
        else:
            rod(rim, base, radial(axle, 0, wheel_edge - .010, a + .29), .016, 'EngineBlack', 4)
    brake_disc(bike, rim, axle, -.083 if is_front else .114, .135 if is_front else .110)
    if is_front and bike.detail():
        brake_disc(bike, rim, axle, .083, .135)
    if not is_front:
        rear_sprocket(bike, rim)


def sprocket(mesh, axle, width, radius, teeth, style):
    # Four angular samples per tooth give each roller a defined landing.
    profile = (radius - .005, radius, radius, radius - .005)
    points = [[radial(axle, x, profile[i % 4], i * tau / (4 * teeth))
               for i in range(4 * teeth)] for x in (axle[0] - width/2, axle[0] + width/2)]
    mesh.surface(points, style, smooth=False)


def rear_sprocket(bike, mesh):
    axle = bike.g['rearAxle']
    pos = (-.115, axle[1], axle[2])
    if bike.detail(0):
        sprocket(mesh, pos, .009, .136, 39, 'Chain')
    else:
        cylinder(mesh, pos, X, .009, .134, 'Chain', bike.count(32, 24, 10))
    if bike.detail():
        cylinder(mesh, (pos[0] - .005, pos[1], pos[2]), X, .012, .068, 'Aluminium', bike.count(18, 12, 8))
    if bike.detail():
        for i in range(5):
            cylinder(mesh, radial(axle, pos[0] - .013, .050, i * tau / 5), X,
                     .008, .007, 'BrushedSteel', 6, .001)


TANK = [
    (-.248, .761, .045, .032), (-.208, .785, .087, .055), (-.132, .801, .127, .073),
    (-.035, .801, .158, .098), (.070, .794, .176, .126), (.171, .784, .175, .129),
    (.258, .773, .146, .117), (.323, .772, .105, .096), (.377, .782, .064, .068),
    (.398, .793, .033, .037),
]


def tank(bike, mesh):
    stations = TANK if bike.detail() else TANK[::2] + [TANK[-1]]
    outlines(mesh, stations, bike.count(32, 16, 8), 'Paint', power=.71)
    for side in (-1, 1):
        # The painted insert follows the same section shapes as the tank skin.
        bands = [(.56, .60), (.50, .64), (.46, .71), (.43, .73),
                 (.42, .69), (.42, .60), (.46, .53)]
        seam = []
        for (z, y, w, h), (lo, hi) in zip(TANK[2:9], bands):
            shape = section(w + .002, h + .002, .71)
            seam.append([(side*x, y + dy, z) for x, dy in (shape(a) for a in (lo, hi))])
        start = len(mesh.vertices)
        mesh.vertices.extend(v for ring in seam for v in ring)
        for i in range(len(seam) - 1):
            a = start + i * 2
            face = (a, a + 1, a + 3, a + 2)
            mesh.faces.append(face if side > 0 else tuple(reversed(face)))
            mesh.styles.append(('PaintAccent', True))
    if bike.detail():
        cylinder(mesh, (0, .908, .139), Y, .014, .030, 'BlackPlastic', bike.count(24, 16, 8))
        cylinder(mesh, (0, .917, .139), Y, .008, .021, 'Aluminium', bike.count(18, 12, 6))


def bench_and_tail(bike, body):
    seat_y = bike.g['seatTop'][1]
    seat = [(-.871, seat_y - .006, .076, .012), (-.833, seat_y - .003, .115, .022),
            (-.754, seat_y - .004, .130, .026), (-.637, seat_y - .008, .133, .028),
            (-.516, seat_y - .020, .128, .027), (-.347, seat_y - .031, .117, .026),
            (-.237, seat_y - .030, .103, .030), (-.128, seat_y - .028, .077, .028),
            (-.070, seat_y - .022, .060, .021)]
    outlines(body, seat, bike.count(24, 12, 8), 'Seat', power=.50)
    tail = [(-.885, .775, .047, .020), (-.866, .773, .094, .023), (-.775, .754, .130, .027),
            (-.667, .750, .127, .025), (-.503, .718, .112, .030), (-.367, .681, .085, .040),
            (-.303, .671, .060, .027)]
    outlines(body, tail, bike.count(20, 10, 8), 'Paint', power=.70)
    for side in (-1, 1):
        if bike.detail():
            piping = [(side * w*.982, y - .50*h, z) for z, y, w, h in seat]
            tube(body, curve(piping, bike.count(2, 1, 1)), .0025, 'BlackPlastic', bike.count(6, 4, 3))
        x = side * .107
        tube(body, [(side * .085, .52, -.29), (side * .097, .626, -.475),
                    (x, .718, -.630), (x, .758, -.830)], .015, 'EngineBlack', bike.count(12, 8, 6))
        if bike.detail():
            side_plate(body, [(-.760, .771), (-.657, .774), (-.517, .743), (-.490, .723), (-.652, .750)],
                       .114 * side - .004, .114 * side + .004, 'PaintAccent', .0018)
        side_plate(body, [(-.452, .747), (-.233, .743), (-.171, .655), (-.259, .561),
                          (-.373, .574), (-.413, .634)],
                   x - .012, x + .012, 'BlackPlastic', .007)
        if bike.detail():
            side_plate(body, [(-.410, .729), (-.246, .726), (-.230, .698), (-.363, .693)],
                       x + side * .013 - .0025, x + side * .013 + .0025, 'PaintAccent', .001)
    tail_lamp = Vector(bike.hp['lampTail'])
    rod(body, (0, .775, -.852), tail_lamp + .017 * Z, .016, 'BlackPlastic', 8)
    box(body, tail_lamp + .008 * Z, (.137, .042, .027), 'BlackPlastic', .008)
    box(body, tail_lamp - .006 * Z, (.119, .032, .014), 'Lamp_Tail', .005)
    tube(body, [(0, .770, -.856), (0, .745, -.925), (0, .700, -.997), (0, .653, -1.053)],
         [(.037, .014), (.065, .019), (.065, .021), (.064, .010)],
         'BlackPlastic', bike.count(12, 8, 6), ref=X, square=.48)
    # Blank metal plate on the angled rear bracket.
    box(body, (0, .653, -1.060), (.182, .095, .014), 'BrushedSteel', .003, (0, .44, .90))
    if bike.detail():
        for side in (-1, 1):
            cylinder(body, (side*.069, .679, -1.078), (0, -.44, -.90), .005,
                     .0038, 'EngineBlack', 6, .001)
    for label in ('RL', 'RR'):
        p = Vector(bike.hp['indicator' + label])
        indicator(bike, body, label, p, (p.x*.37, p.y+.013, p.z+.028), -Z)


def indicator(bike, mesh, label, p, attached, facing):
    rod(mesh, attached, p - .013 * facing, .007, 'BlackPlastic', bike.count(10, 8, 5))
    lathe(mesh, p, facing, [(-.038, .009), (-.029, .016), (-.008, .018), (0, .015)],
          'BlackPlastic', bike.count(16, 10, 8))
    # Separate lens renderers let the rig signal each side using the same URP slot.
    lens = bike.mesh('HP_Indicator_' + label)
    lathe(lens, p, facing, [(-.004, .016), (.003, .015), (.007, .010)],
          'Lamp_Indicator', bike.count(16, 10, 8))


def engine(bike, body):
    fine = bike.count(16, 10, 6)
    # A two-piece crankcase, a narrow gap between the two heads and four exposed stud columns.
    case = [(-.200, .323, .081, .070), (-.157, .308, .135, .099),
            (-.086, .294, .171, .117), (.031, .289, .185, .113),
            (.154, .304, .165, .094), (.214, .321, .111, .071), (.239, .337, .071, .048)]
    outlines(body, case, bike.count(24, 12, 8), 'EngineBlack', power=.53)
    outlines(body, [(-.127, .220, .102, .042), (.103, .212, .136, .041), (.188, .232, .101, .040)],
             bike.count(16, 10, 6), 'EngineBlack', power=.39)
    barrel_axis = Vector((0, .970, .245))
    fin_count = bike.count(8, 5, 2)
    for side in (-1, 1):
        start = Vector((side * .081, .373, .036))
        end = start + barrel_axis * .270
        tube(body, [start, start + barrel_axis * .06, end], [(.066, .078), (.065, .087), (.062, .082)],
             'EngineBlack', fine, ref=X, square=.55)
        for i in range(fin_count):
            center = start + barrel_axis * (.036 + i * .193 / (fin_count - 1))
            half = .005 if bike.detail() else .009
            w = .072 + .004 * cos(i / (fin_count - 1) * pi)
            depth = .104 - .011 * i / (fin_count - 1)
            tube(body, [center - half * barrel_axis, center + half * barrel_axis],
                 [(w, depth)] * 2, 'Aluminium' if i % 3 != 1 else 'BrushedSteel', fine, ref=X, square=.51)
        tube(body, [end - .023 * barrel_axis, end, end + .018 * barrel_axis],
             [(.076, .100), (.077, .098), (.066, .083)], 'EngineBlack', fine, ref=X, square=.42)
        casing = (side * .166, .314, .072 if side > 0 else -.009)
        lathe(body, casing, X, [(-.022, .090), (-.010, .100), (.009, .099), (.025, .080)],
              'EngineBlack', bike.count(28, 14, 8))
        cover = (side * .194, casing[1], casing[2])
        cylinder(body, cover, X, .014, .064, 'Aluminium', bike.count(24, 14, 8))
        if bike.detail():
            cylinder(body, (cover[0] + side*.010, cover[1], cover[2]), X, .014, .046,
                     'EngineBlack', bike.count(22, 12, 8))
        if bike.detail():
            for i in range(5):
                cylinder(body, radial(cover, cover[0] + side * .008, .054, i * tau / 5), X,
                         .008, .005, 'BrushedSteel', 6, .001)
            for x in (.035, .125):
                rod(body, (side*x, .442, .139), (side*x, .596, .179), .0055, 'BrushedSteel', 7)
    if bike.detail():
        box(body, (0, .522, .266), (.263, .114, .030), 'EngineBlack', .010)
        for i in range(bike.count(9, 5, 2)):
            rod(body, (-.111, .480+i*.010, .284), (.111, .480+i*.010, .284), .0018, 'BrushedSteel', 5)


def exhaust(bike, body):
    fine = bike.count(18, 10, 6)
    for side in (-1, 1):
        path = [(side * .084, .551, .146), (side * .086, .546, .208),
                (side * .090, .509, .256), (side * .094, .413, .282),
                (side * .094, .298, .265), (side * .089, .231, .199),
                (side * .063 + .058, .208, .099), (.141, .213, -.078), (.191, .237, -.244)]
        if not bike.detail():
            path = path[::2]
        tube(body, path, .018, 'Exhaust', fine, ref=X)
    path = [(.191, .237, -.244), (.214, .259, -.295), (.227, .304, -.406),
            (.232, .352, -.556), (.232, .390, -.674)]
    tube(body, path, [.023, .039, .048, .052, .045], 'Exhaust', fine)
    tail_axis = (0, .30, -.95)
    lathe(body, path[-1], tail_axis, [(-.008, .048), (.008, .047), (.022, .037), (.027, .031)],
          'BrushedSteel', fine)
    cylinder(body, (.232, .398, -.698), tail_axis, .004, .028, 'EngineBlack', fine, .0005)
    if bike.detail():
        tube(body, [(.261, .274, -.309), (.270, .314, -.424), (.273, .350, -.555)],
             [(.005, .018), (.006, .028), (.004, .017)], 'BrushedSteel', 8, ref=X, square=.54)


def chassis(bike):
    body = bike.mesh('Body')
    g, hp = bike.g, bike.hp
    fine = bike.count(12, 8, 6)
    lower, upper = Vector(g['headTubeBottom']), Vector(g['headTubeTop'])
    cylinder(body, (upper + lower)/2, upper-lower, (upper-lower).length, .047, 'EngineBlack', fine)
    # Visible twin rails are broadest at the headstock, then tuck behind the cylinder head.
    for side in (-1, 1):
        tube(body, [(side*.033, .805, .426), (side*.081, .765, .357), (side*.112, .680, .221),
                    (side*.124, .556, .083), (side*.122, .435, -.085), (side*.102, .403, -.163)],
             [(.022,.035), (.026,.044), (.022,.031), (.019,.029), (.020,.034), (.016,.023)],
             'EngineBlack', fine, ref=X, square=.64)
        if bike.detail():
            tube(body, [(side*.067, .706, .332), (side*.106, .605, .294), (side*.122, .426, .268),
                        (side*.116, .290, .205), (side*.104, .245, .065), (side*.089, .246, -.123)],
                 .015, 'EngineBlack', fine)
        foot = Vector(hp['footL' if side < 0 else 'footR'])
        tube(body, [(side*.103, .453, -.123),(side*.131, .372, -.116), foot - side*.034*X],
             [.024, .023, .015], 'Aluminium', fine)
        cylinder(body, foot + side*.014*X, X, .087, .014, 'Rubber', fine)
        if bike.detail():
            for i in range(bike.count(8, 4, 2)):
                cylinder(body, foot + side * (i*.009 - .017) * X, X, .0032, .016, 'BlackPlastic', 8, .0005)
    tank(bike, body)
    bench_and_tail(bike, body)
    engine(bike, body)
    exhaust(bike, body)
    kick = bike.mesh('Kickstand')
    pivot = hp['kickstandPivot']
    cylinder(kick, pivot, X, .029, .024, 'BrushedSteel', fine)
    tube(kick, [pivot, (-.177,.261,-.226), (-.198,.248,-.329), (-.203,.239,-.446)],
         [.013,.012,.010,.011], 'EngineBlack', fine)
    box(kick, (-.205,.239,-.451), (.035,.012,.035), 'EngineBlack', .003)
    if bike.detail():
        coil(kick, (-.166,.275,-.210), (-.185,.259,-.281), .006, .0016,
             8, bike.count(32,16,8), 'BrushedSteel', 4)


def rear(bike):
    g = bike.g
    swing, body = bike.mesh('Swingarm'), bike.mesh('Body')
    axle = g['rearAxle']
    pivot = g['swingarmPivot']
    fine = bike.count(12, 8, 5)
    cylinder(swing, pivot, X, .239, .031, 'EngineBlack', fine)
    for side in (-1, 1):
        tube(swing, [(side*.106,pivot[1],pivot[2]), (side*.117,.377,-.268),
                     (side*.129,.340,-.514),(side*.132,axle[1],axle[2])],
             [(.025,.034),(.027,.039),(.021,.029),(.022,.025)],
             'EngineBlack', fine, ref=X, square=.48)
        cylinder(swing, (side*.143,axle[1],axle[2]), X, .025,.019,'Aluminium',fine)
        bottom = Vector((side*.142,.341,-.628))
        top = Vector((side*.127,.709,-.513))
        axis = (top-bottom).normalized()
        cylinder(swing, bottom, X,.042,.024,'Aluminium',fine)
        cylinder(body, top, X,.027,.023,'BrushedSteel',fine)
        rod(body, bottom + axis*.070, top, .011, 'Chrome', fine)
        rod(swing, bottom + axis*.020, bottom + axis*.195,.020,'EngineBlack',fine)
        if bike.detail():
            coil(body,bottom+axis*.045,top-axis*.039,.026,.0048,9,
                 bike.count(60,30,12),'BrushedSteel',bike.count(8,5,4))
        else:
            rod(body,bottom+axis*.048,top-axis*.046,.028,'BrushedSteel',6)
        if bike.detail():
            cylinder(swing,bottom+axis*.041,axis,.018,.036,'EngineBlack',fine)
            cylinder(body,top-axis*.035,axis,.018,.036,'EngineBlack',fine)
    if bike.detail():
        box(swing,(0,.379,-.300),(.234,.068,.069),'EngineBlack',.010)
    caliper(bike,swing,(.117,.395,-.786),-.20)
    chain(bike, swing)


def chain(bike, swing):
    # Two equal-length tangent runs around the rear and countershaft sprockets.
    rear = Vector((-.115,*bike.g['rearAxle'][1:]))
    front = Vector((-.115,.378,-.069))
    axis = (front-rear).normalized()
    normal = Vector((0, axis.z, -axis.y))
    large, small = .135, .055
    bias = (large-small)/(front-rear).length
    angle = pi/2 - asin(bias)
    rear_count, front_count = (20, 12) if bike.detail() else (8, 6)
    path = [rear + (axis * cos(a) + normal * sin(a))*large
            for a in (angle + i*(tau-2*angle)/rear_count for i in range(rear_count+1))]
    path += [front + (axis*cos(a)+normal*sin(a))*small
             for a in (-angle+i*2*angle/front_count for i in range(front_count+1))]
    tube(swing,path,.006,'Chain',bike.count(6,5,4),ref=X,closed=True)
    cylinder(bike.mesh('Body'),front,X,.021,.054,'Chain',bike.count(20,14,8))
    if bike.detail(0):
        for start,end in zip(path,path[1:]+path[:1]):
            steps = max(1, round((end-start).length/.015))
            for i in range(steps):
                point = start.lerp(end,(i+.5)/steps)
                cylinder(swing,point,X,.014,.0038,'Aluminium',5,0)
    if bike.detail():
        tube(swing,[(-.123,.443,-.112),(-.123,.468,-.399),(-.123,.465,-.661),(-.123,.437,-.757)],
             [(.013,.009)]*4,'BlackPlastic',8,ref=X,square=.4)


def caliper(bike, mesh, center, tilt):
    axis = (0, sin(tilt), cos(tilt))
    box(mesh, center, (.039,.051,.056), 'EngineBlack',.008,axis)
    if bike.detail():
        for z in (-.016,.016):
            x = center[0] + (.021 if center[0] > 0 else -.021)
            cylinder(mesh, (x, center[1], center[2]+z), X,.006,.010,'Aluminium',8,.001)


def front(bike):
    g, hp = bike.g, bike.hp
    steer, fork, bar = (bike.mesh(name) for name in ('Steer_F', 'Fork_Lower', 'Handlebar'))
    fine = bike.count(16,10,6)
    axis = Vector(g['steeringAxisDir'])
    axle = Vector(g['frontAxle'])
    for side in (-1, 1):
        x = side*.106
        bottom = axle + x*X
        lower = bottom + axis*.309
        top = bottom + axis*.684
        lathe(fork,bottom,axis,[(0,.026),(.035,.032),(.181,.032),(.282,.030),(.314,.027)],
              'Aluminium',fine)
        cylinder(fork, lower, axis,.032,.031,'EngineBlack',fine)
        rod(steer,lower-axis*.043,top,.0215,'Chrome',fine)
        cylinder(steer,top,axis,.019,.027,'BrushedSteel',fine)
        cylinder(fork,bottom,X,.043,.027,'Aluminium',fine)
        if side < 0 or bike.detail():
            caliper(bike,fork,(side*.091,.401,.621),.34)
    for yoke in (Vector(g['topYoke']),Vector(g['headTubeBottom'])):
        center = yoke + Vector((0, .015, .035))
        tube(steer, [center-.135*X,center-.103*X,center+.103*X,center+.135*X],
             [(.012,.012),(.021,.039),(.021,.039),(.012,.012)],
             'EngineBlack', fine, ref=axis, square=.66)
    section_shape = [(-.070,.312),(-.058,.336),(-.038,.344),(0,.347),(.038,.344),
                     (.058,.336),(.070,.312),(.064,.313),(.049,.332),(0,.343),
                     (-.049,.332),(-.064,.313)]
    if not bike.detail():
        section_shape = section_shape[::2]
    arc_shell(fork,axle,list(reversed(section_shape)),radians(-63),radians(61),bike.count(36,20,5),'Paint')
    lamp = Vector(hp['lampHead'])
    for side in (-1,1):
        rod(steer,(side*.102,.849,.447),(side*.066,lamp.y,lamp.z-.051),.009,'EngineBlack',fine)
    lamp_sides = bike.count(40,22,12)
    lathe(steer,lamp,Z,[(-.123,.042),(-.103,.061),(-.077,.083),(-.038,.096),(-.014,.096),(-.006,.092)],
          'EngineBlack',lamp_sides)
    lathe(steer,lamp,Z,[(-.027,.093),(-.017,.099),(-.008,.100),(0,.096),(.005,.089)],
          'BrushedSteel',lamp_sides)
    lathe(steer,lamp,Z,[(-.003,.089),(.002,.087),(.007,.077),(.012,.039),(.013,.004)],
          lambda i:'Lens' if i<2 else 'Lamp_Head',lamp_sides)
    for label in ('FL','FR'):
        p=Vector(hp['indicator'+label])
        indicator(bike,steer,label,p,(p.x*.63,p.y,p.z-.040),Z)
    cockpit(bike,bar)


def cockpit(bike, bar):
    fine = bike.count(12,8,6)
    center = Vector(bike.g['topYoke']) + Vector((0,.042,.020))
    cylinder(bar, center, X, .112,.021,'Aluminium',fine)
    gauge = (0,1.027,.417)
    gauge_axis = (0,.84,-.54)
    if bike.detail():
        rod(bar, center + .027*Z, Vector(gauge) - .025*Vector(gauge_axis), .012, 'EngineBlack', fine)
    lathe(bar,gauge,gauge_axis,[(-.041,.039),(-.027,.053),(-.001,.053),(.007,.052)],
          'EngineBlack',bike.count(28,16,10))
    cylinder(bar,gauge,gauge_axis,.018,.053,'Aluminium',bike.count(28,16,10))
    if bike.detail():
        cylinder(bar,Vector(gauge)+.010*Vector(gauge_axis),gauge_axis,.004,.046,'Gauge',bike.count(28,16,10),.001)
    if bike.detail(0):
        # Analogue ticks and needle without lettering.
        axis = Vector(gauge_axis).normalized()
        v = axis.cross(X)
        face = Vector(gauge) + axis*.013
        for i in range(11):
            a = radians(-139+i*25)
            ray = cos(a)*v+sin(a)*X
            rod(bar,face+ray*.035,face+ray*.041,.0008,'Aluminium',5)
        rod(bar,face,face+(.66*v-.74*X)*.034,.0013,'PaintAccent',5)
    for side, key in ((-1,'gripL'),(1,'gripR')):
        grip = Vector(bike.hp[key])
        outer = grip + Vector((side*.039,-.005,-.014))
        inner = grip + Vector((-side*.080,.001,.031))
        tube(bar,[center,(side*.096,.955,.408),(side*.154,.981,.407),inner,grip,outer],.0125,
             'Aluminium',fine)
        tube(bar,[inner,inner.lerp(outer,.08),outer,outer.lerp(inner,-.04)],
             [.014,.020,.019,.014],'Rubber',fine)
        if bike.detail():
            cylinder(bar,outer,outer-inner,.014,.020,'EngineBlack',fine)
        box(bar,inner,(.035,.039,.037),'BlackPlastic',.005)
        if bike.detail():
            for i in range(bike.count(8,4,0)):
                cylinder(bar,inner.lerp(outer,(i+1)/(bike.count(8,4,0)+1)),outer-inner,
                         .003,.020,'BlackPlastic',fine,.001)
            tube(bar,[inner,(side*.283,.991,.409),(side*.331,.987,.392),(side*.368,.985,.370)],
                 [.005,.0046,.0036,.005],'Aluminium',fine)
        mirror = Vector((side*.336,1.091,.405))
        tube(bar,[inner,(side*.272,1.031,.368),mirror],
             [.008,.006,.007],'EngineBlack',fine)
        mirror_axis = Vector((-side*.18,.05,-1)).normalized()
        tube(bar,[mirror-.012*mirror_axis,mirror,mirror+.009*mirror_axis],
             [(.041,.019),(.058,.024),(.055,.023)],'BlackPlastic',fine,ref=X,square=.59)
        if bike.detail():
            tube(bar,[mirror+.008*mirror_axis,mirror+.011*mirror_axis],[(.052,.020)]*2,
                 'Glass',fine,ref=X,square=.64)


def build(bike):
    g, hp = bike.g, bike.hp
    front_axle, rear_axle = g['frontAxle'], g['rearAxle']
    bike.node('Body',(0,0,0))
    bike.node('Steer_F',g['headTubeTop'],'Body',up=g['steeringAxisDir'])
    bike.node('Fork_Lower',g['headTubeBottom'],'Steer_F',up=g['steeringAxisDir'])
    bike.node('Handlebar',g['topYoke'],'Steer_F')
    bike.node('Wheel_F',front_axle,'Fork_Lower')
    bike.node('Tire_F',front_axle,'Wheel_F')
    bike.node('Swingarm',g['swingarmPivot'],'Body')
    bike.node('Steer_R',rear_axle,'Swingarm')
    bike.node('Wheel_R',rear_axle,'Steer_R')
    bike.node('Tire_R',rear_axle,'Wheel_R')
    bike.node('Kickstand',hp['kickstandPivot'],'Body')
    for name,key,parent in (
        ('Seat','seat','Body'),('Grip_L','gripL','Handlebar'),('Grip_R','gripR','Handlebar'),
        ('Foot_L','footL','Body'),('Foot_R','footR','Body'),('FootDown_L','footDownL','Body'),
        ('LampHead','lampHead','Steer_F'),('LampTail','lampTail','Body'),
        ('Indicator_FL','indicatorFL','Steer_F'),('Indicator_FR','indicatorFR','Steer_F'),
        ('Indicator_RL','indicatorRL','Body'),('Indicator_RR','indicatorRR','Body')):
        bike.hard_point('HP_'+name,key,parent)
    bike.node('HP_FrontAxle',front_axle,'Wheel_F')
    bike.node('HP_RearAxle',rear_axle,'Wheel_R')
    for bike.lod in range(3):
        chassis(bike)
        rear(bike)
        front(bike)
        wheels(bike,'F',front_axle,g['wheelRadiusFM'],g['tyreWidthFM'])
        wheels(bike,'R',rear_axle,g['wheelRadiusRM'],g['tyreWidthRM'])
