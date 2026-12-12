import tempfile
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path

from bank_publication import PLATFORMS, publish_selected_banks
from build_aurelia_bank import BANK, MAX_DELAY_MS, configure, validate_bank


class AureliaBankTests(unittest.TestCase):
    def test_delay_grid_and_wet_only_tail(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            units = {
                'Busses/Default Work Unit': '<Bus Name="Main Audio Bus"/>',
                'Effects/Factory Effects': '<Effect Name="One_Tap_One_Second"><PropertyList>'
                    '<Property Name="DelayTime" Value="1"/></PropertyList></Effect>'
                    '<Effect Name="Hall_Medium"><PropertyList/></Effect>',
                'SoundBanks/UpmixStems': '<SoundBank Name="OldSong"/>',
            }
            for unit, content in units.items():
                path = root / (unit + '.wwu')
                path.parent.mkdir()
                path.write_text(f'<Doc ID="unit"><WorkUnit><ChildrenList>{content}</ChildrenList></WorkUnit></Doc>')
            configure(root)
            banks = ET.parse(root / 'SoundBanks/UpmixStems.wwu')
            buses = ET.parse(root / 'Busses/Default Work Unit.wwu').findall('.//AuxBus')
            self.assertEqual([bank.get('Name') for bank in banks.findall('.//SoundBank')], [BANK])
            self.assertEqual(len(buses), MAX_DELAY_MS + 1)
            self.assertEqual([bus.get('ID') for bus in buses],
                             [ref.get('ID') for ref in banks.findall('.//ObjectRef')])
            for i, bus in enumerate(buses, 1):
                props = bus.findall('.//Effect/PropertyList/Property')
                values = {prop.get('Name'): prop.get('Value') for prop in props}
                self.assertEqual(len(values), len(props))
                if i <= MAX_DELAY_MS:
                    self.assertEqual(bus.get('Name'), f'AureliaTap{i}')
                    self.assertAlmostEqual(float(values['DelayTime']), i / 1000)
                    self.assertEqual(values['FeedbackEnabled'], 'False')
                    self.assertEqual(values['WetDryMix'], '100')
                else:
                    self.assertEqual(bus.get('Name'), 'AureliaLate')
                    self.assertEqual(values['EnableEarlyReflections'], 'False')
                    self.assertLess(float(values['DryLevel']), -96)

    def test_publish_does_not_replace_init_or_ship_probe(self):
        with tempfile.TemporaryDirectory() as temp:
            src, dst = Path(temp) / 'src', Path(temp) / 'dst'
            for platform in PLATFORMS:
                (src / platform).mkdir(parents=True)
                (dst / platform).mkdir(parents=True)
                (dst / platform / 'Init.bnk').write_bytes(b'original')
                for name in (BANK, 'Init', 'AureliaProbe'):
                    (src / platform / (name + '.bnk')).write_bytes(b'new')
            publish_selected_banks(src, dst, [BANK])
            for platform in PLATFORMS:
                folder = dst / platform
                self.assertEqual((folder / 'Init.bnk').read_bytes(), b'original')
                self.assertFalse((folder / 'AureliaProbe.bnk').exists())
                self.assertTrue((folder / (BANK + '.bnk.meta')).exists())
                with self.assertRaises(ValueError):
                    (folder / (BANK + '.bnk')).write_bytes(b'BKHD' + bytes(124))
                    validate_bank(folder / (BANK + '.bnk'))
