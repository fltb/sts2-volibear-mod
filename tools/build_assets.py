#!/usr/bin/env python3
"""Build the production Volibear PCK with Godot 4.5.1, without building C# or deploying.

python tools/build_assets.py --godot /path/to/Godot_4.5.1_mono
All generated inputs, imports, logs and output remain beneath ignored .local/.
Approved exports are copied byte-for-byte; no art exporter is invoked.
"""
import argparse
import hashlib
import json
import math
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import time
import tempfile

try:
    from tools import audio_profiles, toolchain, asset_pack_cache
except ModuleNotFoundError:
    import audio_profiles, toolchain, asset_pack_cache

ROOT = Path(__file__).resolve().parents[1]
PRESENTATION = ROOT / 'src/Volibear/Presentation'
ANIMATIONS = ROOT / 'assets/animation/animations/clean'
COMBAT_ANIMATIONS = ANIMATIONS.parent / 'combat'
COMBAT_TIMING = COMBAT_ANIMATIONS / 'timing.json'
# Authored additions have their own manifest; the accepted 26 / 940 base is immutable.
COMBAT_FRAME_COUNTS = {
    'backhand': 18, 'double_claw': 24, 'claw_flurry': 26, 'sweep': 24,
    'uppercut': 22, 'lunge': 20, 'ground_slam': 28, 'stomp_chain': 30,
    'bite_rend': 26, 'thunder_call': 28, 'chain_channel': 28,
    'storm_channel': 32, 'iron_guard': 24, 'primal_charge': 28,
}
CAMP = ANIMATIONS.parent / 'camp'
CAMP_OPTIONS = ('heal', 'smith', 'mend', 'cook', 'dig', 'lift', 'clone', 'hatch', 'evolve', 'kindle', 'restore')
LOCALIZATION = ROOT / 'assets/localization'
EPOCH_DIR = ROOT / 'assets/epochs/volibear'
EPOCH_ART = ('01-first-thunder', '02-broken-rune-armor', '03-today-you-are-free',
             '04-roar-from-the-heart', '05-bones-beneath-the-ice', '06-i-am-the-storm')
CARDS = ROOT / 'assets/cards'
UI = ROOT / 'assets/animation/ui'
VFX = ROOT / 'assets/animation/vfx'
AUDIO = ROOT / 'assets/animation/audio'
ICON_EXPORTS = {
    'relics/lightning_heart.png': ('relics/lightning_heart.png', 64),
    'relics/big/lightning_heart.png': ('relics/big/lightning_heart.png', 256),
    'relics/outline/lightning_heart.png': ('relics/outline/lightning_heart.png', 64),
    'relics/storm_crown.png': ('relics/storm_crown.png', 64),
    'relics/big/storm_crown.png': ('relics/big/storm_crown.png', 256),
    'relics/outline/storm_crown.png': ('relics/outline/storm_crown.png', 64),
    'powers/thunder_force.png': ('powers/thunder_force.png', 64),
    'powers/big/thunder_force.png': ('powers/big/thunder_force.png', 256),
    'powers/battle_scars.png': ('powers/battle_scars.png', 64),
    'powers/big/battle_scars.png': ('powers/big/battle_scars.png', 256),
    'powers/battle_body.png': ('powers/battle_body.png', 64),
    'powers/big/battle_body.png': ('powers/big/battle_body.png', 256),
    'powers/thunder_pool.png': ('powers/thunder_pool.png', 64),
    'powers/big/thunder_pool.png': ('powers/big/thunder_pool.png', 256),
    'powers/domain.png': ('powers/domain.png', 64),
    'powers/big/domain.png': ('powers/big/domain.png', 256),
    'powers/bear_spirit.png': ('powers/bear_spirit.png', 64),
    'powers/big/bear_spirit.png': ('powers/big/bear_spirit.png', 256),
    'powers/wilderness.png': ('powers/wilderness.png', 64),
    'powers/big/wilderness.png': ('powers/big/wilderness.png', 256),
}
NATIVE_RESOURCES = (
    'volibear_icon.tscn', 'volibear_energy.tscn', 'volibear_rest.tscn',
    'volibear_merchant.tscn', 'volibear_trail.tscn',
    'volibear_transition.tres', 'volibear_transition.gdshader',
    'volibear_effects.tscn', 'effects.gd', 'combat_vfx.gd', 'energy.gd', 'audio_profile.gd',
)
PACK = ROOT / '.local/packs/Volibear.pck'
ALIASES = {
    'idle': 'idle_loop', 'Idle': 'idle_loop', 'IdleLoop': 'idle_loop',
    'Attack': 'attack', 'Cast': 'cast', 'Hit': 'hurt', 'hit': 'hurt', 'Hurt': 'hurt',
    'Die': 'die', 'Dead': 'die', 'dead': 'die', 'Death': 'die', 'death': 'die',
    'Relaxed': 'relaxed_loop', 'relaxed': 'relaxed_loop', 'revive': 'idle_loop',
}


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def safe_source(root, relative):
    # Asset manifests are shared by Windows and POSIX builders. Normalize authored
    # backslashes before resolving, while keeping traversal rejection on the final path.
    normalized = str(relative).replace('\\', '/')
    path = (root / normalized).resolve()
    if not path.is_relative_to(root.resolve()) or not path.is_file():
        raise ValueError(f'Invalid asset path: {relative}')
    return path


def read_inputs():
    manifest = json.loads((ANIMATIONS / 'manifest.json').read_text(encoding='utf-8'))
    clips = manifest['clips'] + manifest.get('variants', [])
    if (not manifest['render_complete'] or len(clips) != 26
            or sum(c['frame_count'] for c in clips) != 940):
        raise ValueError('Expected the approved complete 26-sequence / 940-frame clean atlas set')
    for clip in clips:
        if len(clip['frames']) != clip['frame_count'] or clip['fps'] <= 0:
            raise ValueError(f'Invalid animation frames: {clip["name"]}')
        for key, digest in [('image', 'atlas_sha256'), ('json', 'atlas_json_sha256')]:
            if sha(safe_source(ANIMATIONS, clip['atlas'][key])) != clip[digest]:
                raise ValueError(f'Approved atlas hash mismatch: {clip["name"]} {key}')
    cards = json.loads((CARDS / 'data/asset_manifest.json').read_text(encoding='utf-8'))['cards']
    if len(cards) != 89:
        raise ValueError('Expected 89 approved card portraits')
    portraits = []
    for card in cards.values():
        exports = [e for e in card['exports'] if e['profile'] in ('sts2_small', 'sts2_big')]
        if {e['profile'] for e in exports} != {'sts2_small', 'sts2_big'} or len(exports) != 2:
            raise ValueError(f'Missing small/big portrait: {card["id"]}')
        for export in exports:
            source = safe_source(CARDS, export['path'])
            if sha(source) != export['sha256']:
                raise ValueError(f'Approved portrait hash mismatch: {source}')
            portraits.append(export)
    return manifest, clips, portraits


def read_ui_inputs():
    rows = json.loads((UI / 'manifest.json').read_text(encoding='utf-8'))['assets']
    for row in rows:
        if sha(safe_source(UI, row['file'])) != row['sha256']:
            raise ValueError(f'Approved UI hash mismatch: {row["id"]}')
    return rows


def retime_combat_frames(row, spans):
    """Redistribute dwell within each contact interval without replacing its poses."""
    frames = row['frames']
    weights = []
    for end, weight in spans:
        if (type(end) is not int or not len(weights) < end <= len(frames)
                or type(weight) not in (float, int) or not math.isfinite(weight) or weight <= 0):
            raise ValueError('Invalid combat timing span: ' + row['name'])
        weights.extend([weight] * (end - len(weights)))
    if len(weights) != len(frames):
        raise ValueError('Combat timing does not cover all frames: ' + row['name'])

    result = []
    anchors = [0, *(frame for frame in row['contact_frames'] if frame > 0), len(frames)]
    for start, end in zip(anchors, anchors[1:]):
        interval = frames[start:end]
        durations = [frame['duration_ms'] * weight for frame, weight in zip(interval, weights[start:end])]
        scale = sum(frame['duration_ms'] for frame in interval) / sum(durations)
        elapsed = interval[0]['time_seconds'] * 1000
        for frame, dwell in zip(interval, durations):
            duration = dwell * scale
            result.append({**frame, 'time_seconds': elapsed / 1000, 'duration_ms': duration})
            elapsed += duration
    return result


def read_combat_inputs():
    """Verify the independent bone-authored additions without rewriting base assets."""
    manifest = json.loads((COMBAT_ANIMATIONS / 'manifest.json').read_text(encoding='utf-8'))
    rows = manifest['clips']
    if (not manifest.get('render_complete')
            or {row['name']: row['frame_count'] for row in rows} != COMBAT_FRAME_COUNTS
            or len(rows) != len(COMBAT_FRAME_COUNTS)
            or manifest.get('pivot_px') != [250, 442]
            or manifest.get('contains_baked_effects') is not False):
        raise ValueError('Incomplete bone-authored combat animation set')
    for relative, expected in manifest['source_integrity'].items():
        if sha(safe_source(ANIMATIONS.parent, relative)) != expected:
            raise ValueError('Combat animation authoring input changed; rerender: ' + relative)
    timing = json.loads(COMBAT_TIMING.read_text(encoding='utf-8'))
    if timing.keys() - COMBAT_FRAME_COUNTS.keys():
        raise ValueError('Combat timing refers to an unknown animation')
    result = []
    for row in rows:
        contacts = row['contact_frames']
        if (row['loop'] or row['fps'] != 24 or len(row['frames']) != row['frame_count']
                or not contacts or contacts != sorted(set(contacts))
                or contacts[0] < 0 or contacts[-1] >= row['frame_count']):
            raise ValueError('Invalid combat action frames: ' + row['name'])
        for key, expected in [('image', 'atlas_sha256'), ('json', 'atlas_json_sha256')]:
            if sha(safe_source(COMBAT_ANIMATIONS, row['atlas'][key])) != row[expected]:
                raise ValueError('Combat animation atlas hash mismatch: ' + row['name'])
        if row['name'] in timing:
            row = {**row, 'frames': retime_combat_frames(row, timing[row['name']])}
        result.append({**row, 'atlas': {**row['atlas'],
                       **{key: 'combat/' + row['atlas'][key] for key in ('image', 'json')}}})
    return result


def animation_source(relative):
    if relative.startswith('combat/'):
        return safe_source(COMBAT_ANIMATIONS, relative.removeprefix('combat/'))
    return safe_source(ANIMATIONS, relative)


def stage_combat_animations(art, clips):
    for clip in clips:
        for key in ('image', 'json'):
            relative = clip['atlas'][key]
            destination = art / 'animations' / relative
            destination.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(animation_source(relative), destination)
    manifest_path = art / 'animations/combat/manifest.json'
    manifest_path.parent.mkdir(parents=True, exist_ok=True)
    authored = json.loads((COMBAT_ANIMATIONS / 'manifest.json').read_text(encoding='utf-8'))
    frames = {clip['name']: clip['frames'] for clip in clips}
    for clip in authored['clips']:
        clip['frames'] = frames[clip['name']]
    manifest_path.write_text(json.dumps(authored, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    # Runtime manifest describes everything exposed by the native SpriteFrames.
    staged = art / 'animations/manifest.json'
    manifest = json.loads(staged.read_text(encoding='utf-8'))
    manifest['combat_clips'] = [{key: value for key, value in clip.items() if key != 'frames'}
                              for clip in clips]
    staged.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')


def resource_marker(clips, portraits):
    return (f'VOLIBEAR_RESOURCE_PASS clips={len(clips)} '
            f'frames={sum(clip["frame_count"] for clip in clips)} portraits={len(portraits)}')


def read_effect_inputs():
    visual = json.loads((VFX / 'manifest.json').read_text(encoding='utf-8'))
    audio = json.loads((AUDIO / 'manifest.json').read_text(encoding='utf-8'))
    effects = visual['effects']
    if len(effects) != 40 or len(audio['cues']) != 142 or len(audio['assets']) != 47:
        raise ValueError('Expected approved 40 VFX / 142 cues / 47 sound assets')
    for effect in effects:
        if sha(safe_source(VFX, effect['atlas']['image'])) != effect['atlas']['sha256']:
            raise ValueError(f'Approved VFX hash mismatch: {effect["id"]}')
        if len(effect['frames']) != effect['frame_count'] or effect['fps'] <= 0:
            raise ValueError('Invalid VFX frame metadata')
    sounds = {row['file']: row for row in audio['assets']}
    for row in sounds.values():
        if sha(safe_source(AUDIO, row['file'])) != row['ogg_sha256']:
            raise ValueError(f'Approved audio hash mismatch: {row["id"]}')
    cue_ids = {cue['id'] for cue in audio['cues']}
    if len(cue_ids) != 142 or len(sounds) != 47:
        raise ValueError('Duplicate sound or cue identity')
    for cue in audio['cues']:
        if cue['file'] not in sounds or cue['max_voices'] < 1:
            raise ValueError('Invalid audio cue target/polyphony')
    for effect in effects:
        if effect['audio_cue'] not in cue_ids:
            raise ValueError('VFX references unknown audio cue')
    return effects, audio


def effect_clips(effects):
    return [{**e, 'name': e['id'],
             'frames': [{**f, 'duration_ms': 1000 / e['fps']} for f in e['frames']]}
            for e in effects]


def stage_icons(art):
    for path, (source, size) in ICON_EXPORTS.items():
        source_path = safe_source(PRESENTATION / 'icons', source)
        destination = art / 'icons' / path
        destination.parent.mkdir(parents=True, exist_ok=True)
        if source_path.suffix == '.png':
            # Checked-in game-sized RGBA exports for painted relic and status icons.
            # Decode/dimension/alpha checks also run in the real Godot pack verifier.
            import struct
            header = source_path.read_bytes()[:29]
            if (header[:8] != b'\x89PNG\r\n\x1a\n' or header[12:16] != b'IHDR'
                    or struct.unpack('>II', header[16:24]) != (size, size)
                    or header[25] != 6):
                raise ValueError('Painted icon export must be correctly sized RGBA PNG: ' + source)
            shutil.copyfile(source_path, destination)
            continue
        svg = source_path.read_text(encoding='utf-8')
        if 'width="256" height="256"' not in svg:
            raise ValueError('Original rune master must be 256px square')
        svg = svg.replace('width="256" height="256"', f'width="{size}" height="{size}"', 1)
        destination.write_text(svg, encoding='utf-8')


def output_path(path):
    path = Path(path).resolve()
    if not path.is_relative_to((ROOT / '.local').resolve()) or path.suffix != '.pck':
        raise ValueError('Resource output must be a .pck beneath ignored .local/')
    return path


def sprite_frames(clips, aliases=None, texture_root='res://VolibearArt/animations'):
    """Use manifest rectangles, not guessed atlas grid positions or cropped/re-encoded art."""
    lines = ['[gd_resource type="SpriteFrames" format=3]', '']
    for i, clip in enumerate(clips):
        lines.append(f'[ext_resource type="Texture2D" path="{texture_root}/{clip["atlas"]["image"]}" id="atlas_{i}"]')
    entries = {}
    for i, clip in enumerate(clips):
        frames = []
        for j, frame in enumerate(clip['frames']):
            ident = f'frame_{i}_{j}'
            rect = ', '.join(str(n) for n in frame['rect'])
            lines += ['', f'[sub_resource type="AtlasTexture" id="{ident}"]',
                      f'atlas = ExtResource("atlas_{i}")', f'region = Rect2({rect})',
                      'filter_clip = true']
            duration = frame['duration_ms'] * clip['fps'] / 1000
            frames.append(f'{{"duration": {duration:.9f}, "texture": SubResource("{ident}")}}')
        entries[clip['name']] = (clip, frames)
    for alias, source in (ALIASES if aliases is None else aliases).items():
        entries[alias] = entries[source]
    animations = []
    for name, (clip, frames) in entries.items():
        animations.append('{"frames": [' + ', '.join(frames) + '], "loop": '
                          + str(clip['loop']).lower() + ', "name": &"' + name
                          + '", "speed": ' + str(clip['fps']) + '}')
    lines += ['', '[resource]', 'animations = [' + ',\n'.join(animations) + ']', '']
    return '\n'.join(lines)


def combat_scene(pivot):
    return f'''[gd_scene load_steps=3 format=3]
[ext_resource type="SpriteFrames" path="res://VolibearArt/scenes/volibear_frames.tres" id="frames"]
[ext_resource type="Script" path="res://VolibearArt/scenes/actor.gd" id="actor"]
[node name="Volibear" type="Node2D"]
[node name="Visuals" type="Node2D" parent="."]
unique_name_in_owner = true
[node name="AnimatedSprite2D" type="AnimatedSprite2D" parent="Visuals"]
position = Vector2({-pivot[0]}, {-pivot[1]})
centered = false
sprite_frames = ExtResource("frames")
animation = &"idle_loop"
autoplay = "idle_loop"
script = ExtResource("actor")
[node name="PhobiaModeVisuals" type="Node2D" parent="."]
unique_name_in_owner = true
visible = false
[node name="Bounds" type="Control" parent="."]
unique_name_in_owner = true
offset_left = -150.0
offset_top = -370.0
offset_right = 160.0
mouse_filter = 2
[node name="CenterPos" type="Marker2D" parent="."]
unique_name_in_owner = true
position = Vector2(0, -185)
[node name="IntentPos" type="Marker2D" parent="."]
unique_name_in_owner = true
position = Vector2(0, -440)
[node name="TalkPos" type="Marker2D" parent="."]
unique_name_in_owner = true
position = Vector2(110, -350)
[node name="OrbPos" type="Marker2D" parent="."]
unique_name_in_owner = true
position = Vector2(-170, -240)
[node name="FormVfx" type="Control" parent="."]
unique_name_in_owner = true
mouse_filter = 2
'''


SELECTION_SCENE = '''[gd_scene load_steps=3 format=3]
[ext_resource type="SpriteFrames" path="res://VolibearArt/scenes/volibear_frames.tres" id="frames"]
[ext_resource type="Script" path="res://VolibearArt/scenes/actor.gd" id="actor"]
[node name="VolibearSelection" type="Control"]
layout_mode = 3
anchors_preset = 15
anchor_right = 1.0
anchor_bottom = 1.0
grow_horizontal = 2
grow_vertical = 2
mouse_filter = 2
[node name="ActorAnchor" type="Control" parent="."]
layout_mode = 0
anchor_left = 0.69
anchor_right = 0.69
anchor_top = 0.86
anchor_bottom = 0.86
mouse_filter = 2
[node name="AnimatedSprite2D" type="AnimatedSprite2D" parent="ActorAnchor"]
position = Vector2(-375, -663)
scale = Vector2(1.5, 1.5)
centered = false
sprite_frames = ExtResource("frames")
animation = &"relaxed_loop"
autoplay = "relaxed_loop"
script = ExtResource("actor")
return_animation = &"relaxed_loop"
'''


def run(godot_args, work, label, env):
    log = work / (label + '.log')
    with log.open('w', encoding='utf-8') as stream:
        result = subprocess.run([str(x) for x in godot_args], cwd=ROOT, env=env,
                                stdout=stream, stderr=subprocess.STDOUT, timeout=600)
    text = log.read_text(encoding='utf-8', errors='replace')
    if result.returncode or 'SCRIPT ERROR:' in text or 'ERROR:' in text:
        raise RuntimeError(f'{label} failed ({result.returncode}); {log}\n{text[-6000:]}')
    print(f'{label}: OK ({log})', flush=True)
    return text


def source_export_preset(preset, resources):
    preset, count = re.subn(r'^export_filter="all_resources"$',
                           'export_filter="resources"\nexport_files=PackedStringArray('
                           + ', '.join(json.dumps(p) for p in resources) + ')', preset, flags=re.MULTILINE)
    if count != 1:
        raise ValueError('Expected exactly one resource-export preset')
    preset, count = re.subn(r'^include_filter="([^"]*)"$',
                            lambda m: 'include_filter="' + m.group(1)
                            + ',VolibearArt/audio/fmod/*.bank,VolibearArt/audio/fmod/*.txt"',
                            preset, flags=re.MULTILINE)
    if count != 1:
        raise ValueError('Expected exactly one non-resource include filter')
    preset, count = re.subn(r'^script_export_mode=\d+$', 'script_export_mode=0', preset, flags=re.MULTILINE)
    if count != 1:
        raise ValueError('Expected exactly one GDScript export mode')
    return preset


def pack_input_paths(clips, portraits, ui, effects, audio, audio_profile):
    """Mirror every source read by staging/export/verification, including optional inputs."""
    paths = [Path(__file__), Path(asset_pack_cache.__file__), Path(audio_profiles.__file__),
             Path(toolchain.__file__), ROOT / 'tools/godot_pack_compat.gd', ROOT / 'global.json',
             ROOT / 'assets/animation/integration_sts2_v5/stage_assets.py',
             ROOT / 'assets/animation/integration_sts2_v5/export_presets.cfg',
             ANIMATIONS / 'manifest.json', CARDS / 'data/asset_manifest.json',
             UI / 'manifest.json', VFX / 'manifest.json', AUDIO / 'manifest.json',
             audio_profiles.PROFILES / (audio_profile + '.json'),
             PRESENTATION / 'actor.gd',
             *(PRESENTATION / name for name in NATIVE_RESOURCES),
             *(PRESENTATION / name for name in ('verify_pack.gd', 'verify_effects.gd', 'verify_audio_profile.gd'))]
    paths.extend(animation_source(row['atlas'][kind]) for row in clips for kind in ('image', 'json'))
    if any(row['atlas']['image'].startswith('combat/') for row in clips):
        paths.extend((COMBAT_ANIMATIONS / 'manifest.json', COMBAT_TIMING))
    paths.extend(safe_source(VFX, row['atlas'][kind]) for row in effects for kind in ('image', 'json'))
    paths.extend(sorted(LOCALIZATION.glob('*/*.json')))
    paths.extend(EPOCH_DIR / (name + '.png') for name in EPOCH_ART)
    paths.extend(CAMP / (name + '.png') for name in CAMP_OPTIONS)
    paths.extend(safe_source(CARDS, row['path']) for row in portraits)
    paths.extend(safe_source(UI, row['file']) for row in ui)
    paths.extend(safe_source(AUDIO, row['file']) for row in audio['assets'])
    paths.extend(safe_source(PRESENTATION / 'icons', source) for source, _ in ICON_EXPORTS.values())
    for path in (AUDIO / 'action_cues.json', VFX / 'card_vfx_bindings.json', VFX / 'icons/manifest.json'):
        if path.is_file():
            paths.append(path)
    icon_manifest = VFX / 'icons/manifest.json'
    if icon_manifest.is_file():
        for row in json.loads(icon_manifest.read_text(encoding='utf-8'))['icons']:
            paths.extend(safe_source(VFX, version['path']) for version in row['files'].values())
            if row.get('editable_svg'):
                paths.append(safe_source(VFX, row['editable_svg']))
    if audio_profile == 'riot_en':
        data = audio_profiles.profile_data(audio_profile)
        paths.extend(audio_profiles.original_path(row) for row in data['sources'])
        prepared = audio_profiles.WORK / 'prepared/riot_en'
        paths.extend((prepared / 'build.json', prepared / 'runtime.json'))
        paths.extend(prepared / (row['id'] + '.ogg') for row in data['sources'])
    return paths


def validation_markers(audio_profile, clips=None, portraits=None):
    count = sum(name.endswith('.gd') for name in ('actor.gd', *NATIVE_RESOURCES))
    return {
        'verify-pack-compat': [f'VOLIBEAR_PACK_COMPAT_PASS source_scripts={count} '],
        'verify': [resource_marker(clips, portraits) if clips is not None else 'VOLIBEAR_RESOURCE_PASS clips=26 frames=940 portraits=178',
                   'VOLIBEAR_UI_RESOURCE_PASS scenes=5 transition=1'],
        'verify-effects': ['VOLIBEAR_EFFECTS_PASS vfx=40 audio=47 cues=142 icons=10 lifecycle=PASS'],
        'verify-audio-profile': [f'VOLIBEAR_AUDIO_PROFILE_PASS profile={audio_profile} '],
    }


def build(godot, output=PACK, *, audio_profile='open', dotnet=None, reuse=True):
    base = ROOT / '.local/asset-build'
    base.mkdir(parents=True, exist_ok=True)
    # ignore_cleanup_errors: Godot's exporter briefly holds a handle to .godot/editor on
    # Windows after exit; the cleanup crash used to fail whole releases after the pack
    # and all verifications had already succeeded. Stale build-* dirs stay behind instead.
    with tempfile.TemporaryDirectory(dir=base, prefix='build-', ignore_cleanup_errors=True) as directory:
        return _build(godot, output, audio_profile, dotnet, reuse, Path(directory))


def _build(godot, output, audio_profile, dotnet, reuse, work):
    started = time.monotonic()
    output = output_path(output)
    godot = godot.resolve()
    if not godot.is_file():
        raise ValueError('Godot executable does not exist')
    manifest, clips, portraits = read_inputs()
    combat_clips = read_combat_inputs()
    clips = clips + combat_clips
    ui = read_ui_inputs()
    effects, audio = read_effect_inputs()
    audio_profiles.profile_data(audio_profile)
    profile_expected = {'profile': 'open', 'overrides': []}
    if audio_profile == 'riot_en':
        # Fixed source/processed hashes are checked here; the actual packed streams are
        # decoded and played by Godot below. A private source overlay containing both
        # pinned originals and prepared clips needs no FFmpeg install.
        runtime_profile = audio_profiles.verify_prepared(full_decode=False)
        profile_expected = {'profile': 'riot_en', 'overrides': runtime_profile['overrides']}
    snapshots = {p: sha(p) for p in [ANIMATIONS / 'manifest.json', COMBAT_ANIMATIONS / 'manifest.json', COMBAT_TIMING, CARDS / 'data/asset_manifest.json',
                                    UI / 'manifest.json', VFX / 'manifest.json', AUDIO / 'manifest.json',
                                    PRESENTATION / 'actor.gd',
                                    *(PRESENTATION / name for name in NATIVE_RESOURCES)]}
    project = work / 'project'
    art = project / 'VolibearArt'
    project.mkdir(parents=True)
    env = dict(os.environ, PYTHONUTF8='1')
    # The Mono editor needs hostfxr even though this pack contains no C# scripts.
    # Prefer the repository's pinned SDK; do not replace any system installation.
    config_path = ROOT / '.local/config.json'
    config = json.loads(config_path.read_text(encoding='utf-8-sig')) if config_path.is_file() else {}
    dotnet = toolchain.executable(dotnet or os.environ.get('VOLIBEAR_DOTNET') or config.get('dotnet')
                                 or shutil.which('dotnet'), '.NET')
    env = toolchain.dotnet_environment(dotnet, env)
    for variable in ['APPDATA', 'LOCALAPPDATA', 'HOME', 'XDG_DATA_HOME', 'XDG_CONFIG_HOME', 'XDG_CACHE_HOME']:
        folder = work / 'profile' / variable
        folder.mkdir(parents=True)
        env[variable] = str(folder)
    version = run([godot, '--version'], work, 'version', env).strip()
    if not version.startswith('4.5.1.stable.mono.'):
        raise ValueError(f'Requires Godot 4.5.1 stable mono; found {version}')
    dotnet_version = run([dotnet, '--version'], work, 'dotnet-version', env).strip()
    identity = {'godot_version': version, 'dotnet_version': dotnet_version,
                'python_version': sys.version, 'platform': sys.platform, 'audio_profile': audio_profile}
    def current_key():
        return asset_pack_cache.fingerprint(
            [*pack_input_paths(clips, portraits, ui, effects, audio, audio_profile),
             godot, dotnet, Path(sys.executable)], identity)
    key = current_key()
    markers = validation_markers(audio_profile, clips, portraits)
    cached = asset_pack_cache.lookup(output, key, markers, ROOT / '.local/asset-build') if reuse else None
    if cached is not None:
        try:
            toolchain.validate_pack_header(output)
        except (OSError, ValueError):
            cached = None
    if cached is not None:
        print(f'RESOURCE BUILD cached: {output}; audio_profile={audio_profile}; '
              f'elapsed_seconds={time.monotonic() - started:.3f}; '
              f'original_cold_seconds={cached["cold_seconds"]:.3f}; '
              'content and original validation receipts verified; no game acceptance or deployment', flush=True)
        return output
    print('RESOURCE BUILD executed: no valid reusable evidence; complete cold build required', flush=True)
    # Reuse the existing runtime-only asset selection, never the legacy build output.
    run([sys.executable, ROOT / 'assets/animation/integration_sts2_v5/stage_assets.py',
         '--output', art], work, 'stage', env)
    stage_combat_animations(art, combat_clips)
    audio_profiles.stage_profile(audio_profile, art / 'audio')
    fmod_source = AUDIO / 'fmod'
    if fmod_source.is_dir():
        shutil.copytree(fmod_source, art / 'audio/fmod', dirs_exist_ok=True)
    shutil.copytree(LOCALIZATION, project / 'Volibear/localization')
    # EpochModel resolves the inspect illustration and the slot thumbnail separately.
    illustrations = project / 'images/timeline/epoch_portraits'
    thumbnails = project / 'images/atlases/epoch_atlas.sprites'
    illustrations.mkdir(parents=True)
    thumbnails.mkdir(parents=True)
    epoch_resources = []
    for chapter, name in enumerate(EPOCH_ART, 1):
        stem = f'volibear_character{chapter}_epoch'
        portrait = illustrations / (stem + '.png')
        thumbnail = thumbnails / (stem + '.tres')
        shutil.copyfile(EPOCH_DIR / (name + '.png'), portrait)
        portrait_path = 'res://' + portrait.relative_to(project).as_posix()
        thumbnail.write_text('[gd_resource type="AtlasTexture" load_steps=2 format=3]\n'
                             f'[ext_resource type="Texture2D" path="{portrait_path}" id="art"]\n'
                             '[resource]\natlas = ExtResource("art")\nregion = Rect2(0, 0, 810, 500)\n',
                             encoding='utf-8')
        epoch_resources.extend((portrait_path, 'res://' + thumbnail.relative_to(project).as_posix()))
    for export in portraits:
        destination = art / 'cards' / export['path']
        destination.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(CARDS / export['path'], destination)
        if sha(destination) != export['sha256']:
            raise ValueError(f'Portrait changed during copy: {destination}')
    scenes = art / 'scenes'
    scenes.mkdir()
    (scenes / 'volibear_frames.tres').write_text(sprite_frames(clips), encoding='utf-8')
    (scenes / 'volibear_combat.tscn').write_text(combat_scene(manifest['pivot_px']), encoding='utf-8')
    (scenes / 'volibear_selection.tscn').write_text(SELECTION_SCENE, encoding='utf-8')
    social_aliases = {**ALIASES, 'idle': 'relaxed_loop', 'Idle': 'relaxed_loop', 'IdleLoop': 'relaxed_loop'}
    (scenes / 'volibear_social_frames.tres').write_text(sprite_frames(clips, social_aliases), encoding='utf-8')
    camp_dir = art / 'animations/camp'
    camp_dir.mkdir()
    camp_clips = [next(clip for clip in clips if clip['name'] == 'relaxed_loop')]
    for name in CAMP_OPTIONS:
        filename = name + '.png'
        shutil.copyfile(CAMP / filename, camp_dir / filename)
        camp_clips.append({'name': 'camp_' + name, 'atlas': {'image': 'camp/' + filename},
                           'loop': False, 'fps': 16,
                           'frames': [{'rect': [(i % 6) * 512, (i // 6) * 512, 512, 512],
                                       'duration_ms': 62.5} for i in range(24)]})
    (scenes / 'volibear_camp_frames.tres').write_text(sprite_frames(camp_clips, {}), encoding='utf-8')
    shutil.copyfile(PRESENTATION / 'actor.gd', scenes / 'actor.gd')
    for name in NATIVE_RESOURCES:
        shutil.copyfile(PRESENTATION / name, scenes / name)
    (scenes / 'volibear_effect_frames.tres').write_text(
        sprite_frames(effect_clips(effects), {}, 'res://VolibearArt/vfx'), encoding='utf-8')
    stage_icons(art)
    project_text = ('config_version=5\n[application]\nconfig/name="Volibear asset build"\n'
                    '[rendering]\nrenderer/rendering_method="gl_compatibility"\n')
    verify_project_text = project_text
    # Confined Windows hosts may not expose the system certificate store. This build never
    # uses networking; an explicit CA bundle avoids that host dependency without waiving errors.
    # The CA bundle is outside VolibearArt and never enters the exported resource list.
    if os.name == 'nt':
        try:
            from pip._vendor import certifi
        except ImportError as error:
            raise ValueError('Windows isolated Godot build requires pip bundled certifi') from error
        ca = work / 'build-ca.pem'
        shutil.copyfile(certifi.where(), ca)
        verify_project_text += '[network]\ntls/certificate_bundle_override=' + json.dumps(ca.as_posix()) + '\n'
        editor_config = Path(env['APPDATA']) / 'Godot/editor_settings-4.5.tres'
        editor_config.parent.mkdir(parents=True, exist_ok=True)
        editor_config.write_text('[gd_resource type="EditorSettings" format=3]\n[resource]\n'
                                 'network/tls/editor_tls_certificates=' + json.dumps(ca.as_posix()) + '\n',
                                 encoding='utf-8')
    (project / 'project.godot').write_text(project_text, encoding='utf-8')
    resources = sorted('res://' + p.relative_to(project).as_posix() for p in art.rglob('*')
                       if p.suffix in {'.png', '.ogg', '.svg', '.tscn', '.tres', '.gd', '.gdshader'})
    preset = (ROOT / 'assets/animation/integration_sts2_v5/export_presets.cfg').read_text(encoding='utf-8')
    # The installed game runs its own engine. Source GDScript avoids compiler-bytecode
    # coupling to this ordinary Godot editor; verify the exported bytes independently below.
    preset = source_export_preset(preset, sorted(resources + epoch_resources))
    (project / 'export_presets.cfg').write_text(preset, encoding='utf-8')
    run([godot, '--headless', '--editor', '--path', project, '--import'], work, 'import', env)
    temporary_pack = work / 'Volibear.pck'
    run([godot, '--headless', '--path', project, '--export-pack', 'AssetPack', temporary_pack], work, 'export', env)
    toolchain.validate_pack_header(temporary_pack)
    verify = work / 'verify'
    verify.mkdir()
    (verify / 'project.godot').write_text(verify_project_text, encoding='utf-8')
    shutil.copyfile(PRESENTATION / 'verify_pack.gd', verify / 'verify_pack.gd')
    shutil.copyfile(PRESENTATION / 'verify_effects.gd', verify / 'verify_effects.gd')
    shutil.copyfile(PRESENTATION / 'verify_audio_profile.gd', verify / 'verify_audio_profile.gd')
    shutil.copyfile(ROOT / 'tools/godot_pack_compat.gd', verify / 'godot_pack_compat.gd')
    source_expectations = {'res://VolibearArt/scenes/' + name: sha(PRESENTATION / name)
                           for name in ('actor.gd', *NATIVE_RESOURCES) if name.endswith('.gd')}
    sources_path = work / 'expected-source-scripts.json'
    sources_path.write_text(json.dumps(source_expectations), encoding='utf-8')
    compatibility = run([godot, '--headless', '--path', verify, '--script', 'godot_pack_compat.gd', '--',
                         temporary_pack, sources_path], work, 'verify-pack-compat', env)
    if f'VOLIBEAR_PACK_COMPAT_PASS source_scripts={len(source_expectations)} ' not in compatibility:
        raise RuntimeError('Missing packed source-script compatibility sentinel')
    # Independent expectations travel outside the pack, so a missing resource cannot erase its test.
    expected = {'clips': {c['name']: {'frames': c['frame_count'], 'loop': c['loop']} for c in clips},
                'portraits': ['res://VolibearArt/cards/' + e['path'] for e in portraits],
                'effects': {e['id']: {'frames': e['frame_count'], 'loop': e['loop'], 'tile': e['atlas']['tile_size']}
                            for e in effects},
                'audio': [{'path': 'res://VolibearArt/audio/' + str(row['file']).replace('\\', '/'), 'seconds': row['duration_seconds']}
                          for row in audio['assets']],
                'icons': {'res://VolibearArt/icons/' + path: size for path, (_, size) in ICON_EXPORTS.items()}}
    expected['epochs'] = epoch_resources
    expected_path = work / 'expected.json'
    expected_path.write_text(json.dumps(expected), encoding='utf-8')
    result = run([godot, '--headless', '--path', verify, '--script', 'verify_pack.gd', '--',
                  temporary_pack, expected_path], work, 'verify', env)
    if (resource_marker(clips, portraits) not in result
            or 'VOLIBEAR_UI_RESOURCE_PASS scenes=5 transition=1' not in result):
        raise RuntimeError('Missing resource verification completion sentinel')
    effect_result = run([godot, '--headless', '--path', verify, '--script', 'verify_effects.gd', '--',
                         temporary_pack, expected_path], work, 'verify-effects', env)
    if 'VOLIBEAR_EFFECTS_PASS vfx=40 audio=47 cues=142 icons=10 lifecycle=PASS' not in effect_result:
        raise RuntimeError('Missing production effects lifecycle verification completion sentinel')
    profile_expected_path = work / 'expected-audio-profile.json'
    profile_expected_path.write_text(json.dumps(profile_expected), encoding='utf-8')
    profile_result = run([godot, '--headless', '--audio-driver', 'Dummy', '--path', verify,
                          '--script', 'verify_audio_profile.gd', '--', temporary_pack,
                          profile_expected_path], work, 'verify-audio-profile', env)
    if f'VOLIBEAR_AUDIO_PROFILE_PASS profile={audio_profile} ' not in profile_result:
        raise RuntimeError('Missing packed audio profile playback verification completion sentinel')
    for source, digest in snapshots.items():
        if sha(source) != digest:
            raise ValueError(f'Production input changed during build: {source}')
    # Recheck approved source and staged atlas hashes before publishing the candidate pack.
    read_inputs()
    read_combat_inputs()
    for clip in clips:
        if sha(art / 'animations' / clip['atlas']['image']) != clip['atlas_sha256']:
            raise ValueError('Staged atlas changed during build')
    read_ui_inputs()
    for row in ui:
        if sha(art / 'ui' / row['file']) != row['sha256']:
            raise ValueError('Staged approved UI bytes changed during build')
    read_effect_inputs()
    for effect in effects:
        if sha(art / 'vfx' / effect['atlas']['image']) != effect['atlas']['sha256']:
            raise ValueError('Staged approved VFX bytes changed during build')
    for row in audio['assets']:
        if sha(safe_source(art / 'audio', row['file'])) != row['ogg_sha256']:
            raise ValueError('Staged approved audio bytes changed during build')
    if current_key() != key:
        raise ValueError('Pack inputs/toolchain changed during build; refusing cache evidence')
    output.parent.mkdir(parents=True, exist_ok=True)
    os.replace(temporary_pack, output)
    cold_seconds = time.monotonic() - started
    # Cache validation needs only these small logs. Keep one set per output pack.
    receipts = work.parent / hashlib.sha256(str(output.resolve()).encode()).hexdigest()
    receipts.mkdir(exist_ok=True)
    for label in markers:
        os.replace(work / (label + '.log'), receipts / (label + '.log'))
    asset_pack_cache.publish(output, key, markers, receipts, cold_seconds)
    print(f'RESOURCE BUILD ONLY executed: {output} ({output.stat().st_size} bytes); '
          f'audio_profile={audio_profile}; cold_seconds={cold_seconds:.3f}; '
          'no game acceptance or deployment')
    return output


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--godot', type=Path, required=True)
    parser.add_argument('--dotnet', type=Path, help='Pinned SDK executable; otherwise config, VOLIBEAR_DOTNET or PATH')
    parser.add_argument('--output', type=Path, default=PACK,
                        help='Candidate .pck beneath .local; defaults to .local/packs/Volibear.pck')
    parser.add_argument('--audio-profile', choices=('open', 'riot_en'), default='open',
                        help='Open sounds by default; riot_en requires locally prepared private recordings')
    parser.add_argument('--force-cold', action='store_true', help='Run all build/verification stages without cache reuse')
    args = parser.parse_args()
    build(args.godot, args.output, audio_profile=args.audio_profile, dotnet=args.dotnet, reuse=not args.force_cold)


if __name__ == '__main__':
    main()
