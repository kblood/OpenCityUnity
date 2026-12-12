"""Build the two original OpenCity bikes. Run via OpenCity's gpu-run launcher.

With no flags, this exports both FBXs and a compressed Tallow source into
test-results/two-wheel-blender. Pass --render for the eight studio review images,
or --render-only to reproduce those images without rewriting the exports.
"""
import argparse
import json
from pathlib import Path
import sys
import traceback

import bpy

# A farm checkout may relocate this script. Keep all inputs/outputs relative to it.
HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.dont_write_bytecode = True

import basalt
import tallow
from mesh import Bike
from surface import write_micro_normal

ROOT = HERE.parents[2]
SPEC = ROOT / 'Assets/OpenCity/TwoWheel/Resources/TwoWheelData'
OUT = ROOT / 'test-results/two-wheel-blender'
FINISHES = {
    # sRGB base colour, metallic, perceptual roughness
    'Paint': ('#808080', .27, .33),
    'PaintAccent': ('#808080', .18, .35),
    'Chrome': ('#ADB6BA', .90, .22),
    'Aluminium': ('#A4A9A7', .76, .35),
    'BrushedSteel': ('#A2A19B', .80, .38),
    'EngineBlack': ('#353639', .56, .42),
    'Rubber': ('#252628', 0, .87),
    'BlackPlastic': ('#292B2D', 0, .54),
    'Saddle': ('#50342A', 0, .66),
    'Seat': ('#353032', 0, .69),
    'Chain': ('#3F4041', .65, .52),
    'Spokes': ('#B2B7B6', .78, .29),
    'Glass': ('#A8B9BD', .68, .15),
    'Lens': ('#A5B6B4', .28, .23),
    'Lamp_Head': ('#EBE1C5', .17, .24),
    'Lamp_Tail': ('#A72128', .14, .26),
    'Lamp_Indicator': ('#DC8524', .13, .30),
    'Reflector': ('#C78B31', .22, .39),
    'Gauge': ('#202729', .08, .31),
    'Exhaust': ('#84827B', .82, .33),
}


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.unit_settings.system = 'METRIC'
    scene.unit_settings.scale_length = 1


def export(identifier, bike, meshes):
    name = OUT / (identifier + '.fbx')
    for item in [*bike.nodes.values(), *meshes]:
        item.select_set(True)
    bpy.context.view_layer.objects.active = bike.nodes['Body']
    bpy.ops.export_scene.fbx(
        filepath=str(name), use_selection=True, object_types={'EMPTY', 'MESH'},
        axis_forward='-Z', axis_up='Y', apply_unit_scale=True, apply_scale_options='FBX_SCALE_UNITS',
        bake_space_transform=False, mesh_smooth_type='FACE', use_mesh_modifiers=False,
        use_triangles=True, use_tspace=False, bake_anim=False, path_mode='STRIP',
    )
    size = name.stat().st_size
    if size >= 5_000_000:
        raise ValueError(f'{name.name} is {size:,} bytes (must be below 5 MB)')
    print(f'[two-wheel] {name.name}: {size:,} bytes', flush=True)
    if identifier == 'tallow_city':
        for obj in meshes:
            obj.select_set(False)
            obj.hide_set(not obj.name.endswith('_LOD0'))
        for obj in bike.nodes.values():
            obj.select_set(obj == bike.nodes['Body'])
        bpy.context.preferences.filepaths.save_version = 0
        bpy.ops.wm.save_as_mainfile(filepath=str(OUT / 'tallow_city.blend'), compress=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--bike', choices=('tallow_city', 'basalt_roadster'))
    parser.add_argument('--render', action='store_true')
    parser.add_argument('--render-only', action='store_true')
    args = parser.parse_args(sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else [])
    OUT.mkdir(parents=True, exist_ok=True)
    if not args.render_only:
        write_micro_normal(OUT / 'micro-normal.png')
    for identifier, builder in (('tallow_city', tallow), ('basalt_roadster', basalt)):
        if args.bike and identifier != args.bike:
            continue
        reset()
        bike = Bike(json.loads((SPEC / (identifier + '.json')).read_text(encoding='utf-8')), FINISHES)
        builder.build(bike)
        meshes, counts = bike.finish()
        print(f'[two-wheel] {identifier} triangles LOD0/1/2: {counts}', flush=True)
        if not args.render_only:
            export(identifier, bike, meshes)
        if args.render or args.render_only:
            from studio import review
            review(identifier, bike, meshes, OUT)


if __name__ == '__main__':
    try:
        main()
    except Exception:
        traceback.print_exc()
        sys.exit(1)
