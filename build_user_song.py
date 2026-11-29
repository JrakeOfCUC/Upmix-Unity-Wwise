"""Build a single user song SoundBank and optional portable song package."""
from __future__ import annotations

import argparse
import copy
import datetime
import json
import os
from pathlib import Path
import platform as py_platform
import re
import shutil
import signal
import subprocess
import sys
import tempfile
import uuid
import xml.etree.ElementTree as ET
import zipfile

from build_song_banks import exclusive_build
from spatial_hall_banks import configure_spatial_hall
from stem_effects import configure_effects
from stem_inspector import ROLES, has_instrumental_overlap, read_wav_info
from wwise_work_unit import guid

VALID_ID_RE = re.compile(r"^[A-Za-z][A-Za-z0-9_]{1,63}$")
SUPPORTED_PLATFORMS = ("Windows", "Mac")

_active_process: subprocess.Popen | None = None


def emit_stage(stage: str, message: str, progress: float | None = None) -> None:
    payload = {"stage": stage, "message": message}
    if progress is not None:
        payload["progress"] = round(progress, 3)
    print("@stage " + json.dumps(payload, ensure_ascii=False), flush=True)


def default_platforms() -> list[str]:
    return ["Mac"] if py_platform.system() == "Darwin" else ["Windows"]


def validate_manifest(manifest: dict) -> tuple[str, str, dict[str, Path], bool, int]:
    song_id = manifest.get("id", "")
    if not isinstance(song_id, str) or not VALID_ID_RE.match(song_id):
        raise ValueError(f"无效的歌曲 ID：{song_id!r}（仅允许 ASCII 字母开头、字母/数字/下划线）")
    title = str(manifest.get("title") or "").strip()
    if not title:
        raise ValueError("歌曲显示名不能为空。")
    raw_roles = manifest.get("roles")
    if not isinstance(raw_roles, dict) or not raw_roles:
        raise ValueError("至少需要选择一条有效分轨。")

    roles: dict[str, Path] = {}
    durations: list[int] = []
    for role, raw_path in raw_roles.items():
        if role not in ROLES:
            raise ValueError(f"未知的分轨角色：{role}")
        wav_path = Path(str(raw_path)).resolve()
        info = read_wav_info(wav_path)
        if not info.valid:
            raise ValueError(f"{role} 音轨不可用（{wav_path.name}）：{info.error}")
        roles[role] = wav_path
        durations.append(info.duration_ms)

    mute_inst = manifest.get("muteInstrumentalByDefault")
    if mute_inst is None:
        mute_inst = has_instrumental_overlap(roles.keys())
    duration_ms = max(durations)
    return song_id, title, roles, bool(mute_inst), duration_ms


def prepare_user_project(source_wproj: Path, build_dir: Path, song_id: str, roles: dict[str, Path]) -> str:
    source_wproj = Path(source_wproj).resolve()
    project_root = source_wproj.parent
    build_dir.mkdir(parents=True, exist_ok=True)
    shutil.copy2(source_wproj, build_dir / source_wproj.name)

    # Copy plugin originals (e.g. reverb IRs) without duplicating gigabytes of built-in song WAVs.
    plugins_src = project_root / "Originals" / "Plugins"
    if plugins_src.is_dir():
        shutil.copytree(plugins_src, build_dir / "Originals" / "Plugins", dirs_exist_ok=True)

    for unit in project_root.glob("*/*.wwu"):
        target = build_dir / unit.relative_to(project_root)
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(unit, target)

    units = [build_dir / category / "UpmixStems.wwu" for category in ("Containers", "Events", "SoundBanks")]
    trees = [ET.parse(unit) for unit in units]
    sounds, events, banks = [tree.find(".//WorkUnit/ChildrenList") for tree in trees]

    bank_name = "Stems_" + song_id
    suffix = "_" + song_id
    bank = copy.deepcopy(banks[0])
    bank.attrib.update(Name=bank_name, ID=guid(bank_name))
    inclusions = bank.find("ObjectInclusionList")
    inclusions.clear()

    template_ref = copy.deepcopy(banks[0].find(".//ObjectRef"))
    sound_templates = {s.get("Name"): copy.deepcopy(s) for s in sounds.findall("Sound")}
    event_templates = {e.get("Name"): copy.deepcopy(e) for e in events.findall("Event")}

    # Isolate the staging project to ONLY this user song so WwiseConsole does not require
    # built-in song WAVs or MTRX714_Check.wav.
    sounds.clear()
    events.clear()
    banks.clear()
    for category in ("Containers", "Events", "SoundBanks"):
        for other_wwu in (build_dir / category).glob("*.wwu"):
            if other_wwu.name == "UpmixStems.wwu":
                continue
            other_tree = ET.parse(other_wwu)
            other_children = other_tree.find(".//WorkUnit/ChildrenList")
            if other_children is not None:
                other_children.clear()
                other_tree.write(other_wwu, encoding="utf-8", xml_declaration=True)

    for role in ROLES:
        wav = roles.get(role)
        if wav is None:
            continue
        template_name = "Stem_" + role
        sound_template = sound_templates.get(template_name)
        event_template = event_templates.get("Play_" + template_name)
        if sound_template is None or event_template is None:
            raise ValueError(f"Wwise 模板工程缺少 {template_name} 或 Play_{template_name}")

        name = template_name + suffix
        sound = copy.deepcopy(sound_template)
        sound.attrib.update(Name=name, ID=guid(name))
        src = sound.find(".//AudioFileSource")
        src.attrib.update(Name=name, ID=guid(name + "/source"))

        rel = Path(song_id) / (role + ".wav")
        target_wav = build_dir / "Originals" / "SFX" / rel
        target_wav.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(wav, target_wav)
        src.find("AudioFile").text = str(rel)
        src.find(".//MediaID").set("ID", str(uuid.UUID(guid(name)).int % 2147483647))
        sound.find(".//ActiveSource").attrib.update(src.attrib)
        sounds.append(sound)

        event = copy.deepcopy(event_template)
        event.attrib.update(Name="Play_" + name, ID=guid("Play_" + name))
        event.find(".//Action").set("ID", guid(name + "/action"))
        event.find(".//ObjectRef").attrib.update(sound.attrib)
        events.append(event)

        ref = copy.deepcopy(template_ref)
        ref.attrib.update(event.attrib)
        inclusions.append(ref)

    banks.append(bank)
    configure_effects(build_dir, sounds, banks)
    configure_spatial_hall(build_dir, banks)

    for tree, path in zip(trees, units):
        tree.write(path, encoding="utf-8", xml_declaration=True)
    return bank_name


def _handle_terminate(signum, _frame):
    global _active_process
    proc = _active_process
    if proc is not None and proc.poll() is None:
        try:
            proc.terminate()
            proc.wait(timeout=5)
        except Exception:
            try:
                proc.kill()
            except Exception:
                pass
    sys.exit(130)


def generate_user_bank(
    build_dir: Path,
    project_name: str,
    console: Path,
    bank_name: str,
    platforms: list[str],
) -> Path:
    global _active_process
    generated = build_dir / "GeneratedSoundBanks"
    for plat in platforms:
        (generated / plat / (bank_name + ".bnk")).unlink(missing_ok=True)

    cmd = [
        str(console),
        "generate-soundbank",
        str(build_dir / project_name),
        "--platform",
        *platforms,
        "--bank",
        bank_name,
    ]
    proc = subprocess.Popen(cmd)
    _active_process = proc
    try:
        rc = proc.wait()
    finally:
        _active_process = None
    if rc not in (0, 2):
        raise RuntimeError(f"WwiseConsole 生成失败（退出码 {rc}）")

    for plat in platforms:
        bnk = generated / plat / (bank_name + ".bnk")
        if not bnk.is_file() or bnk.stat().st_size < 1024:
            raise RuntimeError(f"未生成有效的 SoundBank：{bnk}")
    return generated


def atomic_copy(src: Path, dst: Path) -> None:
    dst.parent.mkdir(parents=True, exist_ok=True)
    tmp = dst.parent / f".{dst.name}.{uuid.uuid4().hex}.tmp"
    try:
        shutil.copyfile(src, tmp)
        tmp.replace(dst)
    finally:
        tmp.unlink(missing_ok=True)


def write_song_package(
    package_out: Path,
    metadata: dict,
    generated: Path,
    bank_name: str,
    platforms: list[str],
) -> None:
    package_out = Path(package_out).resolve()
    if package_out.suffix.lower() == ".zip":
        package_out.parent.mkdir(parents=True, exist_ok=True)
        tmp_zip = package_out.parent / f".{package_out.name}.{uuid.uuid4().hex}.tmp"
        try:
            with zipfile.ZipFile(tmp_zip, "w", compression=zipfile.ZIP_STORED) as zf:
                zf.writestr("song.json", json.dumps(metadata, ensure_ascii=False, indent=2) + "\n")
                for plat in platforms:
                    zf.write(generated / plat / f"{bank_name}.bnk", f"SoundBanks/{plat}/{bank_name}.bnk")
            tmp_zip.replace(package_out)
        finally:
            tmp_zip.unlink(missing_ok=True)
        return

    package_out.mkdir(parents=True, exist_ok=True)
    for plat in platforms:
        atomic_copy(generated / plat / f"{bank_name}.bnk", package_out / "SoundBanks" / plat / f"{bank_name}.bnk")
    meta_tmp = package_out / f".song.json.{uuid.uuid4().hex}.tmp"
    try:
        meta_tmp.write_text(json.dumps(metadata, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        meta_tmp.replace(package_out / "song.json")
    finally:
        meta_tmp.unlink(missing_ok=True)


def build_user_song(
    wproj: Path,
    console: Path,
    manifest_path: Path,
    output_dir: Path,
    platforms: list[str],
    package_out: Path | None = None,
    build_dir: Path | None = None,
) -> dict:
    for plat in platforms:
        if plat not in SUPPORTED_PLATFORMS:
            raise ValueError(f"不支持的目标平台：{plat}")
    if not wproj.is_file():
        raise FileNotFoundError(f"找不到 Wwise 模板工程：{wproj}")
    if not console.is_file():
        raise FileNotFoundError(f"找不到 WwiseConsole：{console}")

    emit_stage("validate", "正在校验分轨素材与清单…", 0.1)
    manifest = json.loads(Path(manifest_path).read_text(encoding="utf-8-sig"))
    song_id, title, roles, mute_inst, duration_ms = validate_manifest(manifest)

    output_dir = Path(output_dir).resolve()
    output_dir.mkdir(parents=True, exist_ok=True)
    lock_root = output_dir / ".locks"

    with exclusive_build(lock_root):
        if build_dir is not None:
            work_dir = Path(build_dir).resolve()
            cleanup = False
        else:
            work_dir = Path(tempfile.mkdtemp(prefix=f"song-build-{song_id}-", dir=output_dir))
            cleanup = True
        try:
            emit_stage("prepare", "正在准备 Wwise 工程与分轨素材…", 0.3)
            bank_name = prepare_user_project(wproj, work_dir, song_id, roles)

            emit_stage("wwise", "正在调用 WwiseConsole 生成 SoundBank…", 0.55)
            generated = generate_user_bank(work_dir, wproj.name, console, bank_name, platforms)

            emit_stage("install", "正在校验并安装 SoundBank…", 0.85)
            for plat in platforms:
                atomic_copy(
                    generated / plat / f"{bank_name}.bnk",
                    output_dir / "SoundBanks" / plat / f"{bank_name}.bnk",
                )

            ordered_roles = [r for r in ROLES if r in roles]
            metadata = {
                "schemaVersion": 1,
                "id": song_id,
                "title": title,
                "durationMs": duration_ms,
                "bank": bank_name,
                "eventSuffix": "_" + song_id,
                "roles": ordered_roles,
                "muteInstrumentalByDefault": mute_inst,
                "platforms": list(platforms),
                "createdUtc": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
            }
            if package_out is not None:
                write_song_package(package_out, metadata, generated, bank_name, platforms)

            result_path = output_dir / "Packages" / song_id / "song.json"
            result_path.parent.mkdir(parents=True, exist_ok=True)
            tmp_meta = result_path.parent / f".song.json.{uuid.uuid4().hex}.tmp"
            try:
                tmp_meta.write_text(json.dumps(metadata, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
                tmp_meta.replace(result_path)
            finally:
                tmp_meta.unlink(missing_ok=True)

            emit_stage("done", f"SoundBank 生成完成：{bank_name}", 1.0)
            print("@result " + json.dumps(metadata, ensure_ascii=False), flush=True)
            return metadata
        finally:
            if cleanup:
                shutil.rmtree(work_dir, ignore_errors=True)


def parse_args(argv: list[str] | None = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Build a single user song Wwise SoundBank and optional song package.")
    parser.add_argument("--wproj", required=True, type=Path, help="Path to template Ambisonics.wproj")
    parser.add_argument("--wwise-console", required=True, type=Path, help="Path to WwiseConsole executable")
    parser.add_argument("--manifest", required=True, type=Path, help="Path to user song manifest JSON")
    parser.add_argument("--output-dir", required=True, type=Path, help="Destination UserSongs root directory")
    parser.add_argument("--platforms", nargs="+", default=default_platforms(), choices=SUPPORTED_PLATFORMS,
                        help="Target Wwise platforms (default: current OS platform)")
    parser.add_argument("--package-out", type=Path, default=None,
                        help="Optional directory or .zip path to export a portable song package")
    parser.add_argument("--build-dir", type=Path, default=None,
                        help="Optional persistent staging build directory (for debugging)")
    return parser.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    signal.signal(signal.SIGINT, _handle_terminate)
    if hasattr(signal, "SIGTERM"):
        signal.signal(signal.SIGTERM, _handle_terminate)
    args = parse_args(argv)
    try:
        build_user_song(
            wproj=args.wproj,
            console=args.wwise_console,
            manifest_path=args.manifest,
            output_dir=args.output_dir,
            platforms=list(args.platforms),
            package_out=args.package_out,
            build_dir=args.build_dir,
        )
        return 0
    except Exception as exc:
        emit_stage("error", str(exc))
        print(f"ERROR: {exc}", file=sys.stderr, flush=True)
        return 1


if __name__ == "__main__":
    sys.exit(main())
