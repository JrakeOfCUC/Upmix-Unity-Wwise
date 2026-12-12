"""Generate optional, media-free Aurelia acoustics without changing Init or song banks."""
import argparse
import copy
from pathlib import Path
import shutil
import subprocess
import struct
import tempfile
import wave
import xml.etree.ElementTree as ET

from bank_publication import PLATFORMS, publish_selected_banks
from build_song_banks import DEST, exclusive_build
from wwise_work_unit import effect_slot, guid

BANK = 'AureliaAcoustics'
MAX_DELAY_MS = 90


def configure(build):
    bus_path = build / 'Busses/Default Work Unit.wwu'
    buses = ET.parse(bus_path)
    root = buses.find(".//Bus[@Name='Main Audio Bus']")
    children = root.find('ChildrenList')
    if children is None:
        children = ET.SubElement(root, 'ChildrenList')
    bank_path = build / 'SoundBanks/UpmixStems.wwu'
    banks = ET.parse(bank_path)
    definitions = banks.find('.//WorkUnit/ChildrenList')
    definitions.clear()
    bank = ET.SubElement(definitions, 'SoundBank', Name=BANK, ID=guid(BANK))
    include = ET.SubElement(bank, 'ObjectInclusionList')

    ET.SubElement(bank, 'ObjectExclusionList')
    ET.SubElement(bank, 'GameSyncExclusionList')
    factory = ET.parse(build / 'Effects/Factory Effects.wwu')

    def add(item, unit):
        ET.SubElement(include, 'ObjectRef', Name=item.get('Name'), ID=item.get('ID'),
                      WorkUnitID=unit.getroot().get('ID'), Origin='Manual', Filter='7')

    def aux(name, props, preset, overrides):
        bus = ET.SubElement(children, 'AuxBus', Name=name, ID=guid(name))
        settings = ET.SubElement(bus, 'PropertyList')
        for key, kind, value in props:
            ET.SubElement(settings, 'Property', Name=key, Type=kind, Value=str(value))
        fx = copy.deepcopy(factory.find(f".//Effect[@Name='{preset}']"))
        if fx is None:
            raise ValueError(f'Missing Wwise factory preset: {preset}')
        fx.attrib.update(Name=name + '_FX', ID=guid(name + '/fx'))
        settings = fx.find('PropertyList')
        for key, value in overrides.items():
            old = settings.find(f"Property[@Name='{key}']")
            if old is not None:
                settings.remove(old)
            kind = 'bool' if isinstance(value, bool) else 'Real32'
            ET.SubElement(settings, 'Property', Name=key, Type=kind, Value=str(value))
        effect_slot(bus, fx, guid(name + '/slot'))
        add(bus, buses)

    # DelayTime is not RTPC-enabled in Wwise 2025.1. Interpolate adjacent sends at runtime.
    for ms in range(1, MAX_DELAY_MS + 1):
        aux(f'AureliaTap{ms}', [('BusChannelConfig', 'int32', 16641),
                               ('ListenerRelativeRouting', 'bool', True),
                               ('3DSpatialization', 'int16', 1)],
            'One_Tap_One_Second', {'DelayTime': ms / 1000, 'FeedbackEnabled': False,
                                   'WetDryMix': 100, 'OutputLevel': 0})
    aux('AureliaLate', [], 'Hall_Medium',
        {'DryLevel': -96.3, 'EnableEarlyReflections': False, 'ERLevel': -96.3,
         'ReverbLevel': 0, 'PreDelay': 64, 'DecayTime': 1.65, 'Diffusion': 96})
    buses.write(bus_path, encoding='utf-8', xml_declaration=True)
    banks.write(bank_path, encoding='utf-8', xml_declaration=True)


def add_probe(build, project):
    """Make a short synthetic impulse in a separate test bank, never shipped."""
    def template(category, tag):
        name = Path(category) / 'UpmixStems.wwu'
        tree = ET.parse(build / name)
        item = ET.parse(project.parent / name).find('.//' + tag)
        tree.find('.//WorkUnit/ChildrenList').append(item)
        return tree, item, build / name

    sounds, sound, path = template('Containers', 'Sound')
    sound.attrib.update(Name='AureliaPulse', ID=guid('pulse'))
    ET.SubElement(sound.find('PropertyList'), 'Property', Name='UseGameAuxSends', Type='bool', Value='True')
    for node in (sound.find('.//AudioFileSource'), sound.find('.//ActiveSource')):
        node.attrib.update(Name='AureliaPulse', ID=guid('pulse/source'))
    sound.find('.//AudioFile').text = 'AureliaPulse.wav'
    sound.find('.//MediaID').set('ID', '917024701')
    sounds.write(path, encoding='utf-8', xml_declaration=True)
    events, event, path = template('Events', 'Event')
    event.attrib.update(Name='Play_AureliaPulse', ID=guid('pulse/event'))
    event.find('.//Action').set('ID', guid('pulse/play'))
    event.find(".//Reference[@Name='Target']/ObjectRef").attrib.update(sound.attrib)
    events.write(path, encoding='utf-8', xml_declaration=True)
    banks, bank, path = template('SoundBanks', 'SoundBank')
    bank.attrib.update(Name='AureliaProbe', ID=guid('pulse/bank'))
    refs = bank.find('ObjectInclusionList')
    refs.clear()
    ET.SubElement(refs, 'ObjectRef', Name=event.get('Name'), ID=event.get('ID'),
                  WorkUnitID=events.getroot().get('ID'), Origin='Manual', Filter='7')
    banks.write(path, encoding='utf-8', xml_declaration=True)
    folder = build / 'Originals/SFX'
    folder.mkdir(parents=True, exist_ok=True)
    with wave.open(str(folder / 'AureliaPulse.wav'), 'wb') as source:
        source.setparams((1, 2, 48000, 0, 'NONE', ''))
        source.writeframes(bytes(9600) + b'\\x00\\x40' * 12 + bytes(96000))


def validate_bank(path):
    """Check the Wwise 2025.1 hierarchy before publishing either platform."""
    def short_id(name):
        value = 2166136261
        for byte in name.lower().encode('ascii'):
            value = ((value * 16777619) ^ byte) & 0xffffffff
        return value

    expected = {short_id(f'AureliaTap{i}') for i in range(1, MAX_DELAY_MS + 1)}
    expected.add(short_id('AureliaLate'))
    data = path.read_bytes()
    buses, effects = set(), set()
    pos = 0
    while pos < len(data):
        tag, length = struct.unpack_from('<4sI', data, pos)
        pos += 8
        end = pos + length
        if end > len(data) or tag in (b'DATA', b'DIDX'):
            raise ValueError(f'Truncated bank or unexpected media in {path}')
        if tag == b'HIRC':
            count, = struct.unpack_from('<I', data, pos)
            pos += 4
            for _ in range(count):
                kind, size, identifier = struct.unpack_from('<BII', data, pos)
                if kind == 18:
                    buses.add(identifier)
                elif kind == 17:
                    effects.add(identifier)
                pos += size + 5
            if pos != end:
                raise ValueError(f'Invalid hierarchy size in {path}')
        pos = end
    if not data.startswith(b'BKHD') or buses != expected or len(effects) != len(expected):
        raise ValueError(f'Incomplete Aurelia routes in {path}')


def build_bank(project, console, probe=False):
    scratch = DEST.parents[3] / 'Library' / 'AureliaBuild'
    with exclusive_build(scratch), tempfile.TemporaryDirectory(dir=scratch) as temp:
        build = Path(temp)
        shutil.copy2(project, build)
        for unit in project.parent.glob('*/*.wwu'):
            target = build / unit.relative_to(project.parent)
            target.parent.mkdir(exist_ok=True)
            shutil.copy2(unit, target)
            if unit.parent.name in ('SoundBanks', 'Containers', 'Events', 'Soundcaster Sessions') and target != build / 'SoundBanks/UpmixStems.wwu':
                tree = ET.parse(target)
                for items in tree.findall('.//WorkUnit/ChildrenList'):
                    items.clear()
                tree.write(target, encoding='utf-8', xml_declaration=True)
        configure(build)
        names = [BANK]
        if probe:
            add_probe(build, project)
            names.append('AureliaProbe')
        result = subprocess.run([str(console), 'generate-soundbank', str(build / project.name),
                                 '--platform', *PLATFORMS, '--bank', *names])
        if result.returncode not in (0, 2):
            raise RuntimeError(f'WwiseConsole exited with {result.returncode}')
        generated = build / 'GeneratedSoundBanks'
        for platform in PLATFORMS:
            source = generated / platform / (BANK + '.bnk')
            validate_bank(source)
            if probe:
                (scratch / platform).mkdir(exist_ok=True)
                shutil.copy2(source.with_name('AureliaProbe.bnk'), scratch / platform)
            print(platform, source.stat().st_size)
        publish_selected_banks(generated, DEST, [BANK])


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('project', type=Path)
    parser.add_argument('console', type=Path)
    parser.add_argument('--probe', action='store_true', help='also create the test-only pulse bank in Library')
    args = parser.parse_args()
    build_bank(args.project.resolve(), args.console.resolve(), args.probe)
