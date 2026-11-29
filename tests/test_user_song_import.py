"""Unit tests for WAV inspection, role recognition, and single-song bank building."""
from __future__ import annotations

import json
from pathlib import Path
import struct
import tempfile
import unittest
from unittest.mock import patch
import xml.etree.ElementTree as ET
import zipfile

import build_user_song as user_builder
from stem_inspector import (
    ROLES,
    check_alignment,
    detect_role,
    has_instrumental_overlap,
    read_wav_info,
    scan_stem_folder,
)


def write_pcm_wav(path: Path, sample_rate: int = 44100, channels: int = 2,
                  bits: int = 16, frames: int = 44100) -> None:
    block_align = channels * (bits // 8)
    byte_rate = sample_rate * block_align
    data_size = frames * block_align
    riff_size = 36 + data_size
    header = struct.pack(
        "<4sI4s4sIHHIIHH4sI",
        b"RIFF", riff_size, b"WAVE",
        b"fmt ", 16, 1, channels, sample_rate, byte_rate, block_align, bits,
        b"data", data_size,
    )
    path.write_bytes(header + b"\x00" * data_size)


def write_float_wav(path: Path, sample_rate: int = 48000, channels: int = 2,
                    frames: int = 24000) -> None:
    bits = 32
    block_align = channels * 4
    byte_rate = sample_rate * block_align
    data_size = frames * block_align
    riff_size = 36 + data_size
    header = struct.pack(
        "<4sI4s4sIHHIIHH4sI",
        b"RIFF", riff_size, b"WAVE",
        b"fmt ", 16, 3, channels, sample_rate, byte_rate, block_align, bits,
        b"data", data_size,
    )
    path.write_bytes(header + b"\x00" * data_size)


class StemInspectorTests(unittest.TestCase):
    def test_reads_pcm_and_float_wavs(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            pcm = root / "测试_vocals.wav"
            flt = root / "测试_bass.wav"
            write_pcm_wav(pcm, sample_rate=44100, channels=2, bits=16, frames=44100)
            write_float_wav(flt, sample_rate=48000, channels=2, frames=24000)

            pcm_info = read_wav_info(pcm)
            self.assertTrue(pcm_info.valid)
            self.assertEqual((pcm_info.channels, pcm_info.sample_rate, pcm_info.bits_per_sample, pcm_info.duration_ms),
                             (2, 44100, 16, 1000))

            flt_info = read_wav_info(flt)
            self.assertTrue(flt_info.valid)
            self.assertEqual((flt_info.channels, flt_info.sample_rate, flt_info.bits_per_sample, flt_info.duration_ms),
                             (2, 48000, 32, 500))

    def test_rejects_corrupted_empty_and_truncated_wavs(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            empty = root / "empty.wav"
            empty.write_bytes(b"")
            self.assertFalse(read_wav_info(empty).valid)

            garbage = root / "garbage.wav"
            garbage.write_bytes(b"NOT_A_RIFF_FILE_AT_ALL" * 10)
            self.assertFalse(read_wav_info(garbage).valid)

            trunc = root / "truncated.wav"
            write_pcm_wav(trunc, frames=44100)
            trunc.write_bytes(trunc.read_bytes()[:100])
            self.assertFalse(read_wav_info(trunc).valid)

    def test_role_detection_matches_chinese_english_and_msst_samples(self):
        cases = {
            "孙燕姿 - 我不难过（人声）.wav": "Vocal",
            "孙燕姿 - 我不难过 （和声）.wav": "Harmony",
            "孙燕姿 - 我不难过 （伴奏）.wav": "Instrumental",
            "孙燕姿 - 我不难过_instrumental.wav": "Instrumental",
            "Beyond - 光辉岁月_instrumental_20261123_222211.wav": "Instrumental",
            "Wiz Khalifa,Charlie Puth - See You Again_vocals_Vocals_instrumental（和声）.wav": "Harmony",
            "Wiz Khalifa,Charlie Puth - See You Again_vocals_Vocals_noreverb（人声）.wav": "Vocal",
            "instrumenta（和声）l.wav": "Harmony",
            "兰听雪 - 香山射鼓_vocals.wav": "Vocal",
            "song_bass.wav": "Bass",
            "song_drums.wav": "Drums",
            "song_guitar.wav": "Guitar",
            "song_piano.wav": "Piano",
            "song_other.wav": "Other",
            "笛2_已合并.wav": "Other",
            "noreverb.wav": "Vocal",
            "reverb.wav": None,
            "mic1男1_008.wav": None,
        }
        for filename, expected in cases.items():
            self.assertEqual(detect_role(filename), expected, filename)

    def test_alignment_and_instrumental_overlap(self):
        self.assertEqual(check_alignment([1000, 1050]), (True, 50))
        self.assertEqual(check_alignment([1000, 1500]), (False, 500))
        self.assertTrue(has_instrumental_overlap(["Vocal", "Instrumental", "Drums"]))
        self.assertFalse(has_instrumental_overlap(["Vocal", "Instrumental"]))
        self.assertFalse(has_instrumental_overlap(["Vocal", "Drums", "Bass"]))

    def test_scan_folder_flags_duplicates_and_overlap(self):
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp) / "中文歌名 空格"
            folder.mkdir()
            write_float_wav(folder / "歌_vocals.wav", frames=48000)
            write_float_wav(folder / "歌_drums.wav", frames=48000)
            write_float_wav(folder / "歌_instrumental.wav", frames=48000)
            write_float_wav(folder / "歌_（伴奏）.wav", frames=48000)
            report = scan_stem_folder(folder)
            self.assertEqual(report["suggestedTitle"], "中文歌名 空格")
            self.assertEqual(report["duplicateRoles"], ["Instrumental"])
            self.assertTrue(report["instrumentalOverlap"])
            self.assertTrue(report["aligned"])


class UserSongBuilderTests(unittest.TestCase):
    def _create_template_wproj(self, root: Path) -> Path:
        root.mkdir(parents=True, exist_ok=True)
        wproj = root / "Ambisonics.wproj"
        wproj.write_text("<WwiseDocument/>", encoding="utf-8")
        (root / "Busses").mkdir()
        (root / "Busses/Default Work Unit.wwu").write_text(
            '<Root ID="{BUS}"><Bus Name="Main Audio Bus"/></Root>', encoding="utf-8"
        )
        (root / "Game Parameters").mkdir()
        (root / "Game Parameters/Default Work Unit.wwu").write_text(
            '<Root><WorkUnit ID="{PARAM}"/></Root>', encoding="utf-8"
        )
        (root / "Effects").mkdir()
        (root / "Effects/Factory Effects.wwu").write_text(
            '<Root><Effect PluginName="Wwise Delay"/>'
            '<Effect PluginName="Wwise RoomVerb" Name="Hall_Medium"><PropertyList><Property Name="DryLevel" Value="0"/></PropertyList></Effect>'
            '<Effect PluginName="Wwise RoomVerb" Name="Room_Small"><PropertyList/></Effect></Root>',
            encoding="utf-8",
        )
        for cat in ("Containers", "Events", "SoundBanks"):
            (root / cat).mkdir()

        sounds_xml = "".join(
            f'<Sound Name="Stem_{role}" ID="{{S_{role}}}"><PropertyList/>'
            f'<ChildrenList><AudioFileSource Name="Stem_{role}" ID="{{SRC_{role}}}">'
            f'<AudioFile>orig.wav</AudioFile><MediaIDList><MediaID ID="1"/></MediaIDList>'
            f'</AudioFileSource></ChildrenList>'
            f'<ActiveSourceList><ActiveSource Name="Stem_{role}" ID="{{SRC_{role}}}"/></ActiveSourceList></Sound>'
            for role in ROLES
        )
        (root / "Containers/UpmixStems.wwu").write_text(
            f'<WwiseDocument><AudioObjects><WorkUnit Name="UpmixStems" ID="{{CU}}"><ChildrenList>{sounds_xml}</ChildrenList></WorkUnit></AudioObjects></WwiseDocument>',
            encoding="utf-8",
        )
        (root / "Containers/Default Work Unit.wwu").write_text(
            '<WwiseDocument><AudioObjects><WorkUnit Name="Default"><ChildrenList><Sound Name="OldSong"/></ChildrenList></WorkUnit></AudioObjects></WwiseDocument>',
            encoding="utf-8",
        )
        events_xml = "".join(
            f'<Event Name="Play_Stem_{role}" ID="{{E_{role}}}"><ChildrenList>'
            f'<Action Name="" ID="{{A_{role}}}"><ReferenceList><Reference Name="Target">'
            f'<ObjectRef Name="Stem_{role}" ID="{{S_{role}}}"/></Reference></ReferenceList></Action>'
            f'</ChildrenList></Event>'
            for role in ROLES
        )
        (root / "Events/UpmixStems.wwu").write_text(
            f'<WwiseDocument><Events><WorkUnit Name="UpmixStems" ID="{{EU}}"><ChildrenList>{events_xml}</ChildrenList></WorkUnit></Events></WwiseDocument>',
            encoding="utf-8",
        )
        (root / "SoundBanks/UpmixStems.wwu").write_text(
            '<WwiseDocument><SoundBanks><WorkUnit Name="UpmixStems" ID="{BU}"><ChildrenList>'
            '<SoundBank Name="UpmixStems" ID="{B0}"><ObjectInclusionList>'
            '<ObjectRef Name="Play_Stem_Vocal" ID="{E_Vocal}" WorkUnitID="{EU}" Origin="Manual" Filter="7"/>'
            '</ObjectInclusionList></SoundBank></ChildrenList></WorkUnit></SoundBanks></WwiseDocument>',
            encoding="utf-8",
        )
        (root / "SoundBanks/MTRX714_Check.wwu").write_text(
            '<WwiseDocument><SoundBanks><WorkUnit Name="MTRX"><ChildrenList><SoundBank Name="MTRX714_Check"/></ChildrenList></WorkUnit></SoundBanks></WwiseDocument>',
            encoding="utf-8",
        )
        return wproj

    def test_prepare_user_project_only_includes_selected_partial_roles(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            wproj = self._create_template_wproj(root / "template")
            wav_dir = root / "stems"
            wav_dir.mkdir()
            v = wav_dir / "v.wav"
            d = wav_dir / "d.wav"
            write_float_wav(v, frames=48000)
            write_float_wav(d, frames=48000)

            build = root / "build"
            bank_name = user_builder.prepare_user_project(wproj, build, "usr_test01", {"Vocal": v, "Drums": d})
            self.assertEqual(bank_name, "Stems_usr_test01")

            sounds = ET.parse(build / "Containers/UpmixStems.wwu").findall(".//Sound")
            self.assertEqual([s.get("Name") for s in sounds], ["Stem_Vocal_usr_test01", "Stem_Drums_usr_test01"])
            events = ET.parse(build / "Events/UpmixStems.wwu").findall(".//Event")
            self.assertEqual([e.get("Name") for e in events], ["Play_Stem_Vocal_usr_test01", "Play_Stem_Drums_usr_test01"])
            other_sounds = ET.parse(build / "Containers/Default Work Unit.wwu").findall(".//Sound")
            self.assertEqual(other_sounds, [])
            other_banks = ET.parse(build / "SoundBanks/MTRX714_Check.wwu").findall(".//SoundBank")
            self.assertEqual(other_banks, [])

    def test_build_user_song_creates_installed_bank_and_zip_package(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            wproj = self._create_template_wproj(root / "template")
            console = root / "WwiseConsole.exe"
            console.write_bytes(b"fake")
            wav = root / "v.wav"
            write_pcm_wav(wav, frames=44100)
            manifest = root / "manifest.json"
            manifest.write_text(json.dumps({
                "id": "usr_pkg01",
                "title": "测试歌曲 01",
                "roles": {"Vocal": str(wav)},
            }), encoding="utf-8")
            out_dir = root / "UserSongs"
            pkg_zip = root / "out" / "pkg.upmixsong.zip"

            def fake_generate(build_dir, project_name, _console, bank_name, platforms):
                gen = build_dir / "GeneratedSoundBanks"
                for plat in platforms:
                    (gen / plat).mkdir(parents=True, exist_ok=True)
                    (gen / plat / f"{bank_name}.bnk").write_bytes(b"B" * 2048)
                return gen

            with patch.object(user_builder, "generate_user_bank", side_effect=fake_generate):
                meta = user_builder.build_user_song(
                    wproj, console, manifest, out_dir, ["Windows", "Mac"], package_out=pkg_zip
                )

            self.assertEqual(meta["id"], "usr_pkg01")
            self.assertEqual(meta["roles"], ["Vocal"])
            self.assertTrue((out_dir / "SoundBanks/Windows/Stems_usr_pkg01.bnk").is_file())
            self.assertTrue((out_dir / "SoundBanks/Mac/Stems_usr_pkg01.bnk").is_file())
            with zipfile.ZipFile(pkg_zip) as zf:
                names = set(zf.namelist())
                self.assertIn("song.json", names)
                self.assertIn("SoundBanks/Windows/Stems_usr_pkg01.bnk", names)
                self.assertIn("SoundBanks/Mac/Stems_usr_pkg01.bnk", names)
