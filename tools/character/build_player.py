# build_player.py: player GLB (mesh + baked clips) -> FBX for the Unity importer, plus check renders (lane U7a).
#
#   blender --factory-startup -b --python tools/character/build_player.py -- \
#       --glb .cache/character/player-anim.glb --out Assets/OpenCity/Characters/Player \
#       [--renders .cache/character/render]
#
# Vehicle clips (lane U5e): the takes of .cache/character/player-vehicles.glb (tools/character/bake-vehicle-clips.mjs) go
# to the armature-only files its sidecar names (each clip's `fbx`, Player@Vehicle_<car>_<letter>.fbx); Player.fbx,
# Player@Locomotion.fbx and Player@Idle.fbx are not written:
#   blender --factory-startup -b --python tools/character/build_player.py -- \
#       --glb .cache/character/player-vehicles.glb --out Assets/OpenCity/Characters/Player \
#       --sidecar Assets/OpenCity/Characters/Player/Resources/player-vehicles.json --no-mesh
#
# Run it through OpenCity's scripts/gpu-run.mjs (Blender is a GPU job on this project). Units are metres; the FBX uses
# Blender's default FBX axes (-Z forward, Y up), so a glTF character facing +Z faces +Z in Unity too. Writes Player.fbx
# (skinned meshes + armature, no takes) and one armature-only FBX per clip group (Player@Locomotion.fbx, Player@Idle.fbx;
# split so each file stays under the repo's 5 MB hook). Every glTF animation becomes one FBX take with the same name, keyed at 60 fps with no curve simplification (the foot IK and the
# planted-foot drift metric need the exact keys). Materials keep their glTF names; textures are not embedded (the Unity
# importer builds URP materials from player-materials.json, written by tools/character/extract-textures.mjs).
import argparse
import json
import os
import sys

import bpy

FPS = 60
GROUPS = {'Locomotion': ['walk_slow', 'walk', 'jog', 'sprint', 'fall'], 'Idle': ['idle']}


def args():
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    p = argparse.ArgumentParser()
    p.add_argument('--glb', required=True)
    p.add_argument('--out', required=True)
    p.add_argument('--renders', default='')
    p.add_argument('--name', default='Player', help='FBX base name (Player, or Cast<n> for a crowd cast)')
    p.add_argument('--mesh-only', action='store_true', help='only <name>.fbx (a crowd cast: it plays the player clips through its Humanoid avatar)')
    p.add_argument('--sidecar', default='', help='player-vehicles.json: export the FBX groups its clips name (`fbx`) instead of the locomotion groups')
    p.add_argument('--no-mesh', action='store_true', help='do not write <name>.fbx (required with --sidecar, so Player.fbx is never rewritten)')
    a = p.parse_args(argv)
    if a.sidecar and not a.no_mesh:
        p.error('--sidecar needs --no-mesh (a vehicle run must not rewrite Player.fbx)')
    if a.mesh_only and a.no_mesh:
        p.error('--mesh-only and --no-mesh exclude each other')
    return a


def sidecar_groups(path, name):
    """{group: [take, ...]} from a player-vehicles.json: each clip's `fbx` is <name>@<group>.fbx (clip order kept)."""
    with open(path, encoding='utf-8') as f:
        doc = json.load(f)
    if doc.get('schema') != 'opencity-unity.player-vehicles.v1':
        raise SystemExit(f'{path}: not an opencity-unity.player-vehicles.v1 sidecar')
    groups = {}
    prefix = f'{name}@'
    for clip in doc['clips']:
        fbx = clip['fbx']
        if not fbx.startswith(prefix) or not fbx.endswith('.fbx'):
            raise SystemExit(f'clip {clip["name"]}: fbx {fbx} is not {prefix}<group>.fbx')
        group = fbx[len(prefix):-len('.fbx')]
        if group in GROUPS:
            raise SystemExit(f'clip {clip["name"]}: the sidecar may not name {fbx}')
        groups.setdefault(group, []).append(clip['name'])
    return groups


def log(msg):
    print(f'[build_player] {msg}', flush=True)


def main():
    a = args()
    glb, out = os.path.abspath(a.glb), os.path.abspath(a.out)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.render.fps = FPS
    scene.render.fps_base = 1
    bpy.ops.import_scene.gltf(filepath=glb, bone_heuristic='TEMPERANCE', guess_original_bind_pose=False)
    arm = next(o for o in scene.objects if o.type == 'ARMATURE')
    meshes = [o for o in scene.objects if o.type == 'MESH']
    actions = sorted(bpy.data.actions, key=lambda x: x.name)
    log(f'armature {arm.name} bones {len(arm.data.bones)} meshes {len(meshes)} actions {[x.name for x in actions]}')
    for o in meshes:
        if o.data.shape_keys:
            raise SystemExit(f'{o.name} has shape keys; the player export has none')

    # Name each action as its clip (the importer may suffix the armature name).
    clip_names = []
    for act in actions:
        base = act.name.split('_Armature')[0]
        act.name = base
        act.use_fake_user = True
        clip_names.append(base)
        lo, hi = act.frame_range
        if abs(hi - round(hi)) > 1e-3:
            raise SystemExit(f'action {base} ends between frames ({hi}); bake-clips keys whole frames')
        log(f'action {base}: frames {lo:.1f}..{hi:.1f} ({(hi - lo) / FPS:.3f} s)')

    os.makedirs(out, exist_ok=True)
    common = dict(use_selection=True, apply_unit_scale=True, apply_scale_options='FBX_SCALE_UNITS',
                  bake_space_transform=False, axis_forward='-Z', axis_up='Y', add_leaf_bones=False, primary_bone_axis='Y',
                  secondary_bone_axis='X', use_armature_deform_only=False, armature_nodetype='NULL', path_mode='STRIP',
                  embed_textures=False)

    def select(objs):
        bpy.ops.object.select_all(action='DESELECT')
        for o in objs:
            o.select_set(True)
        bpy.context.view_layer.objects.active = objs[0]

    arm.animation_data_create()
    arm.animation_data.action = None
    for t in list(arm.animation_data.nla_tracks):
        arm.animation_data.nla_tracks.remove(t)
    if not a.no_mesh:
        select([arm] + meshes)
        path = os.path.join(out, f'{a.name}.fbx')
        bpy.ops.export_scene.fbx(filepath=path, object_types={'ARMATURE', 'MESH'}, use_mesh_modifiers=False,
                                 mesh_smooth_type='FACE', use_tspace=False, bake_anim=False, **common)
        log(f'wrote {path} ({os.path.getsize(path) / 1048576:.2f} MB)')

    groups = sidecar_groups(os.path.abspath(a.sidecar), a.name) if a.sidecar else ({} if a.mesh_only else GROUPS)
    if a.sidecar:
        extra = sorted(set(clip_names) - {n for names in groups.values() for n in names})
        if extra:
            raise SystemExit(f'GLB takes the sidecar does not name (stale bake?): {extra}')
        log(f'groups from {a.sidecar}: {groups}')
    for group, names in groups.items():
        missing = [n for n in names if n not in clip_names]
        if missing:
            raise SystemExit(f'clips missing from the GLB: {missing}')
        for t in list(arm.animation_data.nla_tracks):
            arm.animation_data.nla_tracks.remove(t)
        for n in names:
            act = bpy.data.actions[n]
            track = arm.animation_data.nla_tracks.new()
            track.name = n
            strip = track.strips.new(n, 0, act)
            strip.name = n
            if hasattr(strip, 'action_slot') and act.slots:
                strip.action_slot = act.slots[0]
        select([arm])
        path = os.path.join(out, f'{a.name}@{group}.fbx')
        bpy.ops.export_scene.fbx(filepath=path, object_types={'ARMATURE'}, bake_anim=True, bake_anim_use_all_bones=True,
                                 bake_anim_use_nla_strips=True, bake_anim_use_all_actions=False,
                                 bake_anim_force_startend_keying=True, bake_anim_step=1.0, bake_anim_simplify_factor=0.0,
                                 **common)
        log(f'wrote {path} ({os.path.getsize(path) / 1048576:.2f} MB) takes {names}')
    for t in list(arm.animation_data.nla_tracks):
        arm.animation_data.nla_tracks.remove(t)

    if a.renders and not a.mesh_only and not a.sidecar:
        render_checks(os.path.abspath(a.renders), arm, meshes)


def render_checks(out, arm, meshes):
    """Workbench side and front views of the walk and sprint cycles at quarter phases, to compare with the browser."""
    from mathutils import Vector
    os.makedirs(out, exist_ok=True)
    scene = bpy.context.scene
    scene.render.engine = 'BLENDER_WORKBENCH'
    scene.display.shading.light = 'STUDIO'
    scene.display.shading.color_type = 'TEXTURE'
    scene.render.resolution_x, scene.render.resolution_y = 640, 800
    scene.render.film_transparent = False
    world = bpy.data.worlds.new('w')
    scene.world = world
    bpy.ops.mesh.primitive_plane_add(size=6, location=(0, 0, 0))
    cam_data = bpy.data.cameras.new('cam')
    cam_data.type = 'ORTHO'
    cam_data.ortho_scale = 2.2
    cam = bpy.data.objects.new('cam', cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    arm.animation_data_create()
    views = {'side': (Vector((4.0, 0, 0.95)), (1.5708, 0, 1.5708)), 'front': (Vector((0, -4.0, 0.95)), (1.5708, 0, 0))}
    for clip in ('idle', 'walk', 'jog', 'sprint'):
        act = bpy.data.actions.get(clip)
        if not act:
            continue
        arm.animation_data.action = act
        if hasattr(arm.animation_data, 'action_slot') and act.slots:
            arm.animation_data.action_slot = act.slots[0]
        lo, hi = act.frame_range
        for q in (0, 1, 2, 3) if clip != 'idle' else (0,):
            f = lo + (hi - lo) * q / 4
            scene.frame_set(int(round(f)))
            for name, (loc, rot) in views.items():
                if clip != 'idle' and name == 'front':
                    continue
                cam.location, cam.rotation_euler = loc, rot
                scene.render.filepath = os.path.join(out, f'{clip}-{name}-q{q}.png')
                bpy.ops.render.render(write_still=True)
    log(f'renders in {out}')


if __name__ == '__main__':
    try:
        main()
    except SystemExit:
        raise
    except Exception as e:  # noqa: BLE001 - print and exit non-zero so gpu-run reports the job failed
        import traceback
        traceback.print_exc()
        log(f'FAIL {e}')
        sys.exit(1)
