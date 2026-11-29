"""WAV inspection, stem role recognition, alignment and overlap checks."""
from __future__ import annotations

from dataclasses import dataclass
from pathlib import Path
import re
import struct

ROLES = ("Vocal", "Harmony", "Bass", "Drums", "Guitar", "Piano", "Other", "Instrumental")
INSTRUMENT_SUB_ROLES = ("Bass", "Drums", "Guitar", "Piano", "Other")
ALIGNMENT_TOLERANCE_MS = 100

_GUID_PCM = bytes.fromhex("0100000000001000800000aa00389b71")
_GUID_IEEE_FLOAT = bytes.fromhex("0300000000001000800000aa00389b71")

_ROLE_PATTERNS = (
    ("Harmony", re.compile(
        r"(和声|伴唱|合声|vocals_instrumental|backing[_\-\s]?vocals?|harmony|\bbgv\b|chorus)",
        re.IGNORECASE,
    )),
    ("Vocal", re.compile(
        r"(人声|主唱|noreverb|lead[_\-\s]?vocals?|vocals?|(?<![a-z])lead(?![a-z]))",
        re.IGNORECASE,
    )),
    ("Instrumental", re.compile(
        r"(伴奏|器乐|纯音乐|instrumental|accompaniment|karaoke|no[_\-\s]?vocals|(?<![a-z])inst(?![a-z]))",
        re.IGNORECASE,
    )),
    ("Drums", re.compile(r"(drums?|打击乐|架子鼓|鼓)", re.IGNORECASE)),
    ("Bass", re.compile(r"(bass|贝斯|贝司|低音)", re.IGNORECASE)),
    ("Guitar", re.compile(r"(guitar|吉他)", re.IGNORECASE)),
    ("Piano", re.compile(r"(piano|钢琴|键盘|keyboard|(?<![a-z])keys(?![a-z]))", re.IGNORECASE)),
    ("Other", re.compile(r"(other|其他|其它|笛|弦乐|管乐|乐器)", re.IGNORECASE)),
)
_REVERB_ONLY = re.compile(r"(^|[\s_\-\(（])reverb($|[\s_\-\)）])", re.IGNORECASE)


@dataclass(frozen=True)
class WavInfo:
    path: Path
    valid: bool
    error: str | None = None
    audio_format: int = 0
    channels: int = 0
    sample_rate: int = 0
    bits_per_sample: int = 0
    num_frames: int = 0
    duration_ms: int = 0


def read_wav_info(path: Path) -> WavInfo:
    path = Path(path)
    if not path.is_file():
        return WavInfo(path, False, "文件不存在")
    try:
        file_size = path.stat().st_size
    except OSError as exc:
        return WavInfo(path, False, f"无法读取文件：{exc}")
    if file_size < 44:
        return WavInfo(path, False, "文件过小或已损坏")

    try:
        with path.open("rb") as fh:
            header = fh.read(12)
            if len(header) < 12 or header[0:4] != b"RIFF" or header[8:12] != b"WAVE":
                return WavInfo(path, False, "不是有效的 RIFF/WAVE 音频文件")

            fmt_found = False
            data_found = False
            audio_format = 0
            channels = 0
            sample_rate = 0
            block_align = 0
            bits_per_sample = 0
            data_size = 0
            data_offset = 0

            pos = 12
            while pos + 8 <= file_size:
                fh.seek(pos)
                chunk_hdr = fh.read(8)
                if len(chunk_hdr) < 8:
                    break
                chunk_id, chunk_size = struct.unpack("<4sI", chunk_hdr)
                chunk_data_pos = pos + 8
                if chunk_id == b"fmt ":
                    if chunk_size < 16 or chunk_data_pos + chunk_size > file_size:
                        return WavInfo(path, False, "WAV fmt 块不完整")
                    fmt_bytes = fh.read(min(chunk_size, 40))
                    audio_format, channels, sample_rate, _, block_align, bits_per_sample = struct.unpack(
                        "<HHIIHH", fmt_bytes[:16]
                    )
                    if audio_format == 0xFFFE:
                        if len(fmt_bytes) < 40:
                            return WavInfo(path, False, "WAVE_FORMAT_EXTENSIBLE fmt 块不完整")
                        sub_format = fmt_bytes[24:40]
                        if sub_format == _GUID_PCM:
                            audio_format = 1
                        elif sub_format == _GUID_IEEE_FLOAT:
                            audio_format = 3
                        else:
                            return WavInfo(path, False, "不支持的扩展 WAV 编码格式")
                    if audio_format not in (1, 3):
                        return WavInfo(path, False, f"不支持的 WAV 编码格式：{audio_format}")
                    fmt_found = True
                elif chunk_id == b"data":
                    data_size = chunk_size
                    data_offset = chunk_data_pos
                    data_found = True
                    if fmt_found:
                        break
                next_pos = chunk_data_pos + chunk_size + (chunk_size & 1)
                if next_pos <= pos:
                    break
                pos = next_pos
    except OSError as exc:
        return WavInfo(path, False, f"读取 WAV 失败：{exc}")

    if not fmt_found or not data_found:
        return WavInfo(path, False, "缺少 WAV fmt 或 data 数据块")
    if channels < 1 or sample_rate <= 0 or bits_per_sample not in (8, 16, 24, 32, 64) or block_align <= 0:
        return WavInfo(path, False, "WAV 声道、采样率或位深参数无效")
    available = max(0, file_size - data_offset)
    if data_size < block_align or available < block_align:
        return WavInfo(path, False, "WAV 音频数据为空")
    if available < int(data_size * 0.9):
        return WavInfo(path, False, "WAV 音频数据被截断")

    effective_bytes = min(data_size, available)
    num_frames = effective_bytes // block_align
    duration_ms = int(round(num_frames * 1000.0 / sample_rate))
    if duration_ms <= 0:
        return WavInfo(path, False, "WAV 时长为 0")
    return WavInfo(
        path=path,
        valid=True,
        audio_format=audio_format,
        channels=channels,
        sample_rate=sample_rate,
        bits_per_sample=bits_per_sample,
        num_frames=num_frames,
        duration_ms=duration_ms,
    )


def detect_role(filename: str) -> str | None:
    stem = Path(filename).stem
    if _REVERB_ONLY.search(stem) and "noreverb" not in stem.lower():
        return None
    for role, pattern in _ROLE_PATTERNS:
        if pattern.search(stem):
            return role
    return None


def check_alignment(durations_ms: list[int], tolerance_ms: int = ALIGNMENT_TOLERANCE_MS) -> tuple[bool, int]:
    if len(durations_ms) <= 1:
        return True, 0
    spread = max(durations_ms) - min(durations_ms)
    return spread <= tolerance_ms, spread


def has_instrumental_overlap(roles: set[str] | list[str]) -> bool:
    role_set = set(roles)
    return "Instrumental" in role_set and any(r in role_set for r in INSTRUMENT_SUB_ROLES)


def collect_wavs(folder: Path) -> list[Path]:
    folder = Path(folder)
    direct = sorted(p for p in folder.iterdir() if p.is_file() and p.suffix.lower() == ".wav")
    if direct:
        return direct
    nested: list[Path] = []
    for child in sorted(p for p in folder.iterdir() if p.is_dir()):
        nested.extend(sorted(p for p in child.iterdir() if p.is_file() and p.suffix.lower() == ".wav"))
    return nested


def scan_stem_folder(folder: Path) -> dict:
    folder = Path(folder)
    wavs = collect_wavs(folder)
    items = []
    role_counts: dict[str, int] = {}
    valid_durations: list[int] = []
    selected_roles: set[str] = set()
    for wav in wavs:
        info = read_wav_info(wav)
        role = detect_role(wav.name) if info.valid else None
        if role:
            role_counts[role] = role_counts.get(role, 0) + 1
            selected_roles.add(role)
            valid_durations.append(info.duration_ms)
        items.append({
            "path": str(wav),
            "name": wav.name,
            "valid": info.valid,
            "error": info.error,
            "channels": info.channels,
            "sampleRate": info.sample_rate,
            "bitsPerSample": info.bits_per_sample,
            "durationMs": info.duration_ms,
            "role": role,
        })
    duplicates = sorted(role for role, count in role_counts.items() if count > 1)
    aligned, spread_ms = check_alignment(valid_durations)
    return {
        "folder": str(folder),
        "suggestedTitle": folder.name,
        "files": items,
        "duplicateRoles": duplicates,
        "aligned": aligned,
        "durationSpreadMs": spread_ms,
        "instrumentalOverlap": has_instrumental_overlap(selected_roles),
    }
