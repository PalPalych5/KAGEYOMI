#!/usr/bin/env -S uv run --script
# /// script
# requires-python = ">=3.12"
# dependencies = [
#   "numpy==2.5.5",
#   "scipy==1.18.1",
#   "soundfile==0.14.0",
# ]
# ///
"""Prepare KAGEYOMI runtime audio assets from licensed source recordings.

The script reads original files from --source-dir, performs deterministic
resampling, loop crossfades, trimming and loudness normalisation, writes PCM
16-bit WAV files to --output-dir and records provenance in a manifest.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import math
import os
import sys
from dataclasses import dataclass
from pathlib import Path
from typing import Any

import numpy as np
import soundfile as sf
from scipy.signal import resample_poly


OUTPUT_SAMPLE_RATE = 22050
SFX_SAMPLE_RATE = 44100


@dataclass(frozen=True)
class SourceInfo:
    source: str
    page_url: str
    title: str
    author: str
    license: str = "CC0 1.0 Universal"
    license_url: str = "https://creativecommons.org/publicdomain/zero/1.0/"


@dataclass(frozen=True)
class AssetRecipe:
    output: str
    source: str
    kind: str  # "music", "ambience", "sfx"
    notes: str
    channels: int
    sample_rate: int
    target_rms_db: float | None = None
    peak_db: float | None = -3.0
    loop_fade_s: float | None = None
    start_s: float = 0.0
    duration_s: float | None = None


KENNEY = SourceInfo(
    source="kenney_interfaceSounds/Audio/{file}",
    page_url="https://opengameart.org/content/interface-sounds",
    title="Interface Sounds (1.0)",
    author="Kenney (www.kenney.nl)",
)
SWOSHES = SourceInfo(
    source="swoshes/{file}",
    page_url="https://opengameart.org/content/swish-bamboo-stick-weapon-swhoshes",
    title="Swish - bamboo stick weapon swhoshes",
    author="qubodup",
)
HITS = SourceInfo(
    source="hits_punches/hits/{file}",
    page_url="https://opengameart.org/content/37-hitspunches",
    title="37 hits/punches",
    author="Independent.nu",
)
IMPACTS = SourceInfo(
    source="impact_blocks/{file}",
    page_url="https://opengameart.org/content/10-impactshield-blocks",
    title="10 Impact/Shield Blocks",
    author="StarNinjas",
)
SWORD_CLASH = SourceInfo(
    source="sword_clash/{file}",
    page_url="https://opengameart.org/content/20-sword-sound-effects-attacks-and-clashes",
    title="20 Sword Sound Effects (Attacks and Clashes)",
    author="StarNinjas",
)
CC0_SFX = SourceInfo(
    source="100_cc0_sfx/{file}",
    page_url="https://opengameart.org/content/100-cc0-sfx",
    title="100 CC0 SFX",
    author="rubberduck",
)
SWISHES = SourceInfo(
    source="swishes/swishes/{file}",
    page_url="https://opengameart.org/content/swishes-sound-pack",
    title="Swishes Sound Pack",
    author="artisticdude",
)
MYSTERY_STING = SourceInfo(
    source="mystery_sting.ogg",
    page_url="https://opengameart.org/content/mystery-sting",
    title="Mystery Sting",
    author="railkill",
)
HOT_SPRINGS = SourceInfo(
    source="hot_spring_town_1.ogg",
    page_url="https://opengameart.org/content/hot-springs-town",
    title="Hot Springs Town",
    author="Kistol",
)
DARK_SHRINE = SourceInfo(
    source="dark_shrine_loop.ogg",
    page_url="https://opengameart.org/content/dark-shrine-loop",
    title="Dark Shrine Loop",
    author="qubodup (remix of «Shrine» by yd)",
)
AMBIENT_BIRDS = SourceInfo(
    source="ambient_birds.ogg",
    page_url="https://opengameart.org/content/ambient-bird-sounds",
    title="Ambient Bird Sounds",
    author="isaiah658",
)
PARK_AMBIENCES = SourceInfo(
    source="park_ambience_river.wav",
    page_url="https://opengameart.org/content/park-ambiences",
    title="Park ambiences",
    author="Thimras",
)


def recipe(
    output: str,
    info: SourceInfo,
    kind: str,
    notes: str,
    *,
    channels: int = 1,
    sample_rate: int = SFX_SAMPLE_RATE,
    target_rms_db: float | None = None,
    peak_db: float | None = -3.0,
    loop_fade_s: float | None = None,
    start_s: float = 0.0,
    duration_s: float | None = None,
) -> tuple[AssetRecipe, SourceInfo]:
    source = info.source.format(file=Path(output).stem)
    return (
        AssetRecipe(
            output=output,
            source=source,
            kind=kind,
            notes=notes,
            channels=channels,
            sample_rate=sample_rate,
            target_rms_db=target_rms_db,
            peak_db=peak_db,
            loop_fade_s=loop_fade_s,
            start_s=start_s,
            duration_s=duration_s,
        ),
        info,
    )


def build_recipes() -> list[tuple[AssetRecipe, SourceInfo]]:
    def named(info: SourceInfo, file: str) -> SourceInfo:
        return SourceInfo(
            source=info.source.format(file=file) if "{file}" in info.source else info.source,
            page_url=info.page_url,
            title=info.title,
            author=info.author,
        )

    items: list[tuple[AssetRecipe, SourceInfo]] = [
        recipe(
            "Music/menu_theme.wav",
            HOT_SPRINGS,
            "music",
            "Декодирование OGG, ресемплинг 44.1→22.05 кГц, нормализация RMS −20 dBFS, "
            "2-секундный equal-power кроссфейд конца в начало для бесшовного цикла.",
            channels=2,
            sample_rate=OUTPUT_SAMPLE_RATE,
            target_rms_db=-20.0,
            loop_fade_s=2.0,
        ),
        recipe(
            "Music/battle_theme.wav",
            DARK_SHRINE,
            "music",
            "Декодирование OGG, ресемплинг 44.1→22.05 кГц, нормализация RMS −20 dBFS, "
            "1-секундный equal-power кроссфейд для бесшовного цикла.",
            channels=2,
            sample_rate=OUTPUT_SAMPLE_RATE,
            target_rms_db=-20.0,
            loop_fade_s=1.0,
        ),
        recipe(
            "Ambience/menu_garden.wav",
            AMBIENT_BIRDS,
            "ambience",
            "Декодирование OGG, ресемплинг 48→22.05 кГц, моно, нормализация RMS −26 dBFS, "
            "1.5-секундный кроссфейд цикла.",
            channels=1,
            sample_rate=OUTPUT_SAMPLE_RATE,
            target_rms_db=-26.0,
            loop_fade_s=1.5,
        ),
        recipe(
            "Ambience/battle_waterfall.wav",
            PARK_AMBIENCES,
            "ambience",
            "Фрагмент 00:30–01:10 исходной записи, ресемплинг 48→22.05 кГц, моно, "
            "нормализация RMS −26 dBFS, 3-секундный кроссфейд цикла.",
            channels=1,
            sample_rate=OUTPUT_SAMPLE_RATE,
            target_rms_db=-26.0,
            loop_fade_s=3.0,
            start_s=30.0,
            duration_s=40.0,
        ),
    ]

    # UI sounds: Kenney Interface Sounds (CC0).
    for output, file, notes in [
        ("Ui/ui_click.wav", "select_001.ogg", "Короткий щелчок выбора; моно, peak −3 dBFS."),
        ("Ui/ui_confirm.wav", "confirmation_003.ogg", "Мягкое подтверждение; моно, peak −3 dBFS."),
        ("Ui/ui_back.wav", "back_002.ogg", "Мягкий возврат/отмена; моно, peak −3 dBFS."),
        ("Ui/ui_denied.wav", "error_004.ogg", "Короткий отказ/ошибка; моно, peak −3 dBFS."),
        ("Ui/ui_adjust.wav", "toggle_004.ogg", "Тихий шаг регулировки; моно, peak −3 dBFS."),
    ]:
        items.append(recipe(output, named(KENNEY, file), "sfx", notes))

    # Combat sounds.
    items.extend(
        [
            recipe(
                "Combat/attack_light.wav",
                named(SWOSHES, "swosh-01.flac"),
                "sfx",
                "Лёгкий замах бамбуковой палкой; моно, peak −3 dBFS.",
            ),
            recipe(
                "Combat/attack_heavy.wav",
                named(SWOSHES, "swosh-13.flac"),
                "sfx",
                "Тяжёлый замах бамбуковой палкой; моно, peak −3 dBFS.",
            ),
            recipe(
                "Combat/attack_super.wav",
                named(SWOSHES, "swosh-31.flac"),
                "sfx",
                "Длинный замах для суперприёма; моно, peak −3 dBFS.",
            ),
            recipe(
                "Combat/hit_light.wav",
                named(HITS, "hit09.mp3.flac"),
                "sfx",
                "Лёгкий удар; моно, peak −3 dBFS.",
            ),
            recipe(
                "Combat/hit_heavy.wav",
                named(HITS, "hit37.mp3.flac"),
                "sfx",
                "Сильный удар; моно, peak −3 dBFS.",
            ),
            recipe(
                "Combat/block.wav",
                named(IMPACTS, "impact.10.ogg"),
                "sfx",
                "Глухой удар по блоку; моно, peak −3 dBFS.",
            ),
            recipe(
                "Combat/parry.wav",
                named(SWORD_CLASH, "sword_clash.5.ogg"),
                "sfx",
                "Короткий звон парирования; моно, peak −3 dBFS.",
            ),
            recipe(
                "Combat/clash.wav",
                named(SWORD_CLASH, "sword_clash.1.ogg"),
                "sfx",
                "Столкновение атак; моно, peak −3 dBFS.",
            ),
            recipe(
                "Combat/burst.wav",
                named(IMPACTS, "impact.4.ogg"),
                "sfx",
                "Импульс Burst; моно, peak −3 dBFS.",
            ),
            recipe(
                "Combat/knockdown.wav",
                named(CC0_SFX, "slam_03.ogg"),
                "sfx",
                "Падение/сбивание с ног; моно, peak −3 dBFS.",
            ),
            recipe(
                "Combat/cancel.wav",
                named(SWISHES, "swish-9.wav"),
                "sfx",
                "Тихий свист отмены приёма; моно, peak −3 dBFS.",
            ),
            recipe(
                "Stingers/match_start.wav",
                named(CC0_SFX, "gong_01.ogg"),
                "sfx",
                "Гонг начала матча; моно, peak −3 dBFS.",
            ),
            recipe(
                "Stingers/match_victory.wav",
                MYSTERY_STING,
                "sfx",
                "Стальной язычковый барабан, победа; моно, peak −3 dBFS.",
            ),
            recipe(
                "Stingers/match_defeat.wav",
                named(CC0_SFX, "gong_02.ogg"),
                "sfx",
                "Низкий гонг, поражение; моно, peak −3 dBFS.",
            ),
            recipe(
                "Stingers/match_draw.wav",
                named(CC0_SFX, "bell_01.ogg"),
                "sfx",
                "Колокол, ничья; моно, peak −3 dBFS.",
            ),
        ]
    )
    return items


def read_audio(path: Path) -> tuple[np.ndarray, int]:
    data, rate = sf.read(path, always_2d=True, dtype="float64")
    return data, int(rate)


def convert_channels(data: np.ndarray, channels: int) -> np.ndarray:
    source_channels = data.shape[1]
    if source_channels == channels:
        return data
    if channels == 1:
        return data.mean(axis=1, keepdims=True)
    if source_channels == 1:
        return np.repeat(data, channels, axis=1)
    if source_channels > channels:
        return data[:, :channels]
    return np.repeat(data[:, :1], channels, axis=1)


def resample(data: np.ndarray, source_rate: int, target_rate: int) -> np.ndarray:
    if source_rate == target_rate:
        return data
    divisor = math.gcd(source_rate, target_rate)
    up = target_rate // divisor
    down = source_rate // divisor
    return resample_poly(data, up, down, axis=0)


def apply_loop_crossfade(data: np.ndarray, rate: int, fade_seconds: float) -> np.ndarray:
    fade_frames = int(round(rate * fade_seconds))
    if fade_frames <= 0 or fade_frames * 2 >= len(data):
        return data
    t = np.linspace(0.0, 1.0, fade_frames, endpoint=False)[:, None]
    head = data[:fade_frames]
    tail = data[-fade_frames:]
    blended = head * np.sin(t * np.pi / 2.0) + tail * np.cos(t * np.pi / 2.0)
    result = data[:-fade_frames].copy()
    result[:fade_frames] = blended
    return result


def trim_silence(data: np.ndarray, rate: int) -> np.ndarray:
    peak = float(np.max(np.abs(data))) if data.size else 0.0
    if peak <= 0.0:
        return data
    threshold = peak * 10 ** (-60.0 / 20.0)
    loud = np.max(np.abs(data), axis=1) > threshold
    indices = np.flatnonzero(loud)
    if indices.size == 0:
        return data
    pad_start = int(rate * 0.004)
    pad_end = int(rate * 0.015)
    start = max(0, int(indices[0]) - pad_start)
    end = min(len(data), int(indices[-1]) + pad_end)
    return data[start:end]


def apply_edge_fades(data: np.ndarray, rate: int) -> np.ndarray:
    result = data.copy()
    fade_in = min(len(result), max(1, int(rate * 0.002)))
    fade_out = min(len(result), max(1, int(rate * 0.025)))
    result[:fade_in] *= np.linspace(0.0, 1.0, fade_in, endpoint=False)[:, None]
    result[-fade_out:] *= np.linspace(1.0, 0.0, fade_out, endpoint=False)[:, None]
    return result


def rms_db(data: np.ndarray) -> float:
    rms = float(np.sqrt(np.mean(np.square(data)))) if data.size else 0.0
    return 20.0 * math.log10(max(1e-12, rms))


def peak_db(data: np.ndarray) -> float:
    peak = float(np.max(np.abs(data))) if data.size else 0.0
    return 20.0 * math.log10(max(1e-12, peak))


def normalize(
    data: np.ndarray,
    *,
    target_rms_db: float | None,
    peak_target_db: float | None,
    max_peak_db: float = -1.0,
) -> np.ndarray:
    result = data
    if target_rms_db is not None:
        current = rms_db(result)
        result = result * (10.0 ** ((target_rms_db - current) / 20.0))
    if peak_target_db is not None:
        current_peak = peak_db(result)
        result = result * (10.0 ** ((peak_target_db - current_peak) / 20.0))
    current_peak = peak_db(result)
    if current_peak > max_peak_db:
        result = result * (10.0 ** ((max_peak_db - current_peak) / 20.0))
    return result


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def write_atomic(output: Path, data: np.ndarray, rate: int) -> None:
    output.parent.mkdir(parents=True, exist_ok=True)
    tmp = output.with_name(output.name + ".tmp")
    sf.write(tmp, data, rate, subtype="PCM_16", format="WAV")
    os.replace(tmp, output)


def process(
    asset: AssetRecipe,
    info: SourceInfo,
    source_dir: Path,
    output_dir: Path,
) -> dict[str, Any]:
    source_path = source_dir / asset.source
    if not source_path.is_file():
        raise FileNotFoundError(f"Missing source file: {source_path}")
    original_sha = sha256_file(source_path)
    data, rate = read_audio(source_path)

    if asset.start_s > 0.0 or asset.duration_s is not None:
        start_frame = int(round(asset.start_s * rate))
        end_frame = (
            min(len(data), int(round((asset.start_s + asset.duration_s) * rate)))
            if asset.duration_s is not None
            else len(data)
        )
        data = data[start_frame:end_frame]

    data = convert_channels(data, asset.channels)
    data = resample(data, rate, asset.sample_rate)
    rate = asset.sample_rate

    if asset.kind in ("music", "ambience"):
        if asset.loop_fade_s:
            data = apply_loop_crossfade(data, rate, asset.loop_fade_s)
        data = normalize(
            data,
            target_rms_db=asset.target_rms_db,
            peak_target_db=None,
            max_peak_db=-1.5,
        )
    else:
        data = trim_silence(data, rate)
        data = apply_edge_fades(data, rate)
        data = normalize(
            data,
            target_rms_db=asset.target_rms_db,
            peak_target_db=asset.peak_db,
            max_peak_db=-1.0,
        )

    output_path = output_dir / asset.output
    write_atomic(output_path, data, rate)
    written, written_rate = sf.read(output_path, always_2d=True, dtype="float64")

    return {
        "output": asset.output,
        "kind": asset.kind,
        "transform": asset.notes,
        "source": {
            "path": asset.source.replace("\\", "/"),
            "title": info.title,
            "author": info.author,
            "pageUrl": info.page_url,
            "license": info.license,
            "licenseUrl": info.license_url,
            "sha256": original_sha,
        },
        "runtime": {
            "bytes": output_path.stat().st_size,
            "sha256": sha256_file(output_path),
            "durationSeconds": round(len(written) / written_rate, 6),
            "sampleRate": written_rate,
            "channels": int(written.shape[1]),
            "subtype": "PCM_16",
            "rmsDb": round(rms_db(written), 2),
            "peakDb": round(peak_db(written), 2),
        },
    }


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source-dir", required=True, type=Path)
    parser.add_argument("--output-dir", required=True, type=Path)
    parser.add_argument("--manifest", type=Path)
    parser.add_argument("--check", action="store_true", help="Verify generated files against manifest")
    args = parser.parse_args(argv)

    manifest_path = args.manifest or (args.output_dir / "audio-assets.manifest.json")
    if args.check:
        if not manifest_path.is_file():
            print(f"Manifest not found: {manifest_path}", file=sys.stderr)
            return 1
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
        failed = False
        for entry in manifest["assets"]:
            output_path = args.output_dir / entry["output"]
            if not output_path.is_file():
                print(f"MISSING {entry['output']}", file=sys.stderr)
                failed = True
                continue
            expected = entry["runtime"]
            actual_bytes = output_path.stat().st_size
            actual_sha = sha256_file(output_path)
            if actual_bytes != expected["bytes"] or actual_sha != expected["sha256"]:
                print(f"MISMATCH {entry['output']}", file=sys.stderr)
                failed = True
        return 1 if failed else 0

    records = []
    recipes = build_recipes()
    outputs = [asset.output for asset, _ in recipes]
    if len(outputs) != len(set(outputs)):
        raise RuntimeError("Duplicate output asset paths in recipes")

    for asset, info in recipes:
        record = process(asset, info, args.source_dir, args.output_dir)
        records.append(record)
        print(
            f"{record['output']:38s} {record['runtime']['durationSeconds']:7.2f}s "
            f"{record['runtime']['sampleRate']} Hz ch{record['runtime']['channels']} "
            f"rms={record['runtime']['rmsDb']:6.1f} peak={record['runtime']['peakDb']:6.1f} "
            f"{record['runtime']['bytes'] / 1024 / 1024:5.2f} MiB"
        )

    manifest = {
        "schema": 1,
        "generator": "tools/audio/prepare_audio_assets.py",
        "assets": records,
    }
    manifest_path.parent.mkdir(parents=True, exist_ok=True)
    manifest_path.write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    total_bytes = sum(record["runtime"]["bytes"] for record in records)
    print(f"Total: {len(records)} assets, {total_bytes / 1024 / 1024:.2f} MiB")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
