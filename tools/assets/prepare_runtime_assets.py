# /// script
# requires-python = ">=3.12"
# dependencies = [
#   "pillow==12.3.0",
#   "numpy==2.3.5",
# ]
# ///
"""Подготовка runtime-ресурсов KAGEYOMI: правайзинг и lossless-оптимизация растров.

Правила подготовки, проверки и восстановления оригиналов описаны в README.md.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import shutil
import subprocess
import sys
import tempfile
import time
from concurrent.futures import ThreadPoolExecutor
from contextlib import contextmanager
from dataclasses import dataclass
from pathlib import Path

import numpy as np
from PIL import Image, PngImagePlugin

REPO_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_ASSETS = REPO_ROOT / "src" / "YomiLite.App" / "Assets"
DEFAULT_BACKUP = REPO_ROOT / "design-workspace" / "asset-source"
DEFAULT_MANIFEST = REPO_ROOT / "tools" / "assets" / "runtime-assets.manifest.json"

MANIFEST_VERSION = 2
PILLOW_VERSION = "12.3.0"
# Ancillary-чанки, влияющие на отображение или интерпретацию пикселей. Копируются как есть.
PRESERVED_CHUNKS = {b"sRGB", b"gAMA", b"cHRM", b"iCCP", b"pHYs", b"sBIT"}

# Порог, ниже которого lossless-перепаковка не стоит бинарного diff.
# 10 КиБ отсекает мелкие файлы: 18 файлов дают ~1.81 МиБ экономии вместо 2.02 МиБ
# у 52 файлов, но не создают ~2.8 МиБ лишних blob'ов в истории git.
LOSSLESS_MIN_SAVING_BYTES = 10240
LOSSLESS_MIN_SAVING_RATIO = 0.02
# Файлы, которые нельзя правайзить: у них есть вторичное использование с большим
# размером отрисовки. Для них скрипт возвращает оригинал из резервного каталога.
KEEP_ORIGINAL = {
    "Deck/selected.png": "фон ToolTip до 310x80 логических px (UniformToFill); "
                         "в плитке действия используется уменьшенная копия, но один файл обслуживает оба места",
}


class PipelineError(RuntimeError):
    pass


@dataclass(frozen=True)
class ResizeRule:
    path: str
    category: str
    width: int | None
    height: int | None
    basis: str
    # "premultiplied" — корректная фильтрация полупрозрачных краёв; "straight" —
    # исторический профиль, использующий штатную фильтрацию RGBA в Pillow.
    resample: str = "premultiplied"


def _r(path: str, category: str, width: int | None, height: int | None, basis: str) -> ResizeRule:
    return ResizeRule(path, category, width, height, basis, "premultiplied")


def _legacy(path: str, category: str, width: int | None, height: int | None, basis: str) -> ResizeRule:
    return ResizeRule(path, category, width, height, basis, "straight")


# --- Слои боевой арены -------------------------------------------------------------
ARENA_RULES = [
    _legacy("Arenas/Sakura/02_fuji.png", "arena", 2560, 853, "средний план, лимит 2560 px"),
    _legacy("Arenas/Sakura/03_hills.png", "arena", 2560, 853, "средний план, лимит 2560 px"),
    _legacy("Arenas/Sakura/04_cliffs_temples.png", "arena", 2560, 853, "средний план, лимит 2560 px"),
    _legacy("Arenas/Sakura/05_lake.png", "arena", 2560, 853, "средний план, лимит 2560 px"),
    # 01_sky.jpg (3456 px) и 06_foreground.png (3840 px) сохраняют нативное разрешение:
    # небо и передний план уже работают на пределе при максимальном зуме.
]

# --- Меню: логотип, подписи, мазок, водопады, облака, лепестки ------------------
# Исторические цели (2x от логического размера отрисовки). Не менять без повторной
# визуальной приёмки: эти файлы уже прошли первую оптимизацию.
MENU_LEGACY_RULES = [
    _legacy("MainMenu/Interface/Logo/kageyomi_logo.png", "calligraphy", 1320, 390,
            "утверждённый логотип KAGEYOMI 660x195, без апскейла"),
    _legacy("MainMenu/Environment/Waterfalls/Loops/waterfall_foam_loop.png", "waterfalls", 256, 358, "петля водопада"),
    _legacy("MainMenu/Environment/Waterfalls/Loops/waterfall_soft_streaks_loop.png", "waterfalls", 256, 388, "петля водопада"),
    _legacy("MainMenu/Environment/Waterfalls/Loops/waterfall_fine_strands_loop.png", "waterfalls", 256, 416, "петля водопада"),
    _legacy("MainMenu/Interface/Brushes/hover_stroke.png", "icons", 1212, 211, "мазок 606x92 -> 2x"),
    _legacy("MainMenu/Environment/Clouds/cloud_01_stratus_violet.png", "clouds", 1194, 257, "облако"),
    _legacy("MainMenu/Environment/Clouds/cloud_02_stratus_glow.png", "clouds", 1185, 278, "облако"),
    _legacy("MainMenu/Environment/Clouds/cloud_04_cumulus_group.png", "clouds", 880, 112, "облако"),
    _legacy("MainMenu/Environment/Clouds/cloud_05_streak_pink.png", "clouds", 1080, 102, "облако"),
    _legacy("MainMenu/Environment/Clouds/cloud_06_wisps_lilac.png", "clouds", 1040, 151, "облако"),
]

# Лепестки: 2x от максимального размера частицы (24 px).
PETAL_RULES = [
    _legacy(f"MainMenu/Environment/Sakura/Petals/petal_{i:02}.png", "petals", None, 48, "лепесток 24 px -> 2x")
    for i in range(1, 17)
]

# --- HUD (ShadowInk/Hud/Washi) -----------------------------------------------------
HUD_RULES = [
    _r("ShadowInk/Hud/Washi/hb_empty.png", "hud", 630, None, "health bar 315x28 -> 2x"),
    _r("ShadowInk/Hud/Washi/hb_blue.png", "hud", 630, None, "health bar 315x28 -> 2x"),
    _r("ShadowInk/Hud/Washi/hb_red.png", "hud", 630, None, "health bar 315x28 -> 2x"),
    _r("ShadowInk/Hud/Washi/hb_outline.png", "hud", 630, None, "health bar 315x28 -> 2x"),
    _r("ShadowInk/Hud/Washi/super_matte_empty.png", "hud", 164, None, "super meter 82x12 -> 2x"),
    _r("ShadowInk/Hud/Washi/super_matte_blue.png", "hud", 164, None, "super meter 82x12 -> 2x"),
    _r("ShadowInk/Hud/Washi/super_matte_red.png", "hud", 164, None, "super meter 82x12 -> 2x"),
    _r("ShadowInk/Hud/Washi/enso_classic.png", "hud", 196, 196, "таймер-энсо 98x98 -> 2x"),
    _r("ShadowInk/Hud/Washi/btn_enso_clean.png", "hud", 84, 84, "кнопка HUD 42x42 -> 2x"),
    _r("ShadowInk/Hud/Washi/ribbon_slim_blue.png", "hud", 496, None, "лента 248x42 -> 2x"),
    _r("ShadowInk/Hud/Washi/ribbon_slim_red.png", "hud", 496, None, "лента 248x42 -> 2x"),
    # washi_center_* уже работают на пределе: 1400/1000 px против island до 1176 логических px.
]

# --- Deck и боевые элементы управления --------------------------------------------
DECK_RULES = [
    # selected.png также используется в ToolTip и остаётся в KEEP_ORIGINAL.
    _legacy("Deck/normal.png", "deck", 133, 200, "плитка действия 66x74, сохранение пропорций"),
    _legacy("Deck/disabled.png", "deck", 133, 200, "плитка действия 66x74, сохранение пропорций"),
    _legacy("Deck/hover.png", "deck", 133, 200, "плитка действия 66x74, сохранение пропорций"),
    _r("Deck/paper.png", "deck", 368, 108, "кнопка подтверждения 184x54 -> 2x"),
    _r("Deck/paper-hover.png", "deck", 368, 108, "кнопка подтверждения 184x54 -> 2x"),
    _r("Deck/paper-disabled.png", "deck", 368, 108, "кнопка подтверждения 184x54 -> 2x"),
    _r("Deck/attack-paper.png", "deck", 252, 64, "бумага категории 126x32 -> 2x"),
    _r("Deck/defense-paper.png", "deck", 244, 64, "бумага категории 122x32 -> 2x"),
    _r("Deck/move-paper.png", "deck", 316, 64, "бумага категории 158x32 -> 2x"),
    _r("Deck/super-paper.png", "deck", 152, 64, "бумага категории 76x32 -> 2x"),
    _r("Deck/Ink/camera.png", "icons", None, 36, "иконка 18 px -> 2x"),
    _r("Deck/Ink/pause.png", "icons", None, 36, "иконка 18 px -> 2x"),
    _r("Deck/Ink/continue.png", "icons", None, 36, "иконка 16 px -> 2x"),
    _r("Deck/Ink/cancel.png", "icons", None, 36, "иконка 18 px -> 2x"),
    _r("Deck/Controls/compass.png", "icons", 128, 128, "компас 64x64 -> 2x"),
    _r("Deck/Controls/arc.png", "icons", 150, 75, "дуга 75x37 -> 2x"),
    _r("Deck/Controls/line.png", "icons", 632, None, "линия/разделитель до 316 px -> 2x"),
    _r("Deck/Controls/dot.png", "icons", 26, 26, "точка 13 px -> 2x"),
    _r("Deck/Controls/switch.png", "icons", 84, 38, "переключатель 42x19 -> 2x"),
    _r("Deck/Controls/paper.png", "icons", 70, 64, "фон сегмента 35x32 -> 2x"),
    _r("Deck/Controls/neutral.png", "icons", 34, 34, "маркер 17 px -> 2x"),
    _r("Deck/Controls/distance-1.png", "icons", None, 44, "стрелка 13x22 -> 2x"),
    _r("Deck/Controls/distance-2.png", "icons", None, 34, "маркер 17 px -> 2x"),
    _r("Deck/Controls/distance-3.png", "icons", None, 34, "маркер 17 px -> 2x"),
]

RULES: list[ResizeRule] = (
    ARENA_RULES + MENU_LEGACY_RULES + PETAL_RULES + HUD_RULES + DECK_RULES
)


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for block in iter(lambda: handle.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def png_chunks(path: Path) -> dict[bytes, bytes]:
    """Возвращает ancillary-чанки PNG, влияющие на отображение."""
    data = path.read_bytes()
    if data[:8] != b"\x89PNG\r\n\x1a\n":
        return {}
    chunks: dict[bytes, bytes] = {}
    pos = 8
    while pos + 8 <= len(data):
        length = int.from_bytes(data[pos:pos + 4], "big")
        kind = data[pos + 4:pos + 8]
        payload = data[pos + 8:pos + 8 + length]
        pos += 12 + length
        if kind in PRESERVED_CHUNKS:
            chunks[kind] = payload
        if kind == b"IEND":
            break
    return chunks


def target_size(rule: ResizeRule, size: tuple[int, int]) -> tuple[int, int] | None:
    """Целевой размер или None, если уменьшение не требуется (апскейл запрещён)."""
    src_w, src_h = size
    if rule.width is not None and rule.height is not None:
        if rule.width >= src_w and rule.height >= src_h:
            return None
        if rule.width > src_w or rule.height > src_h:
            raise PipelineError(
                f"{rule.path}: правило требует апскейла {src_w}x{src_h} -> {rule.width}x{rule.height}")
        return rule.width, rule.height
    if rule.width is not None:
        if src_w <= rule.width:
            return None
        return rule.width, max(1, round(src_h * rule.width / src_w))
    if rule.height is not None:
        if src_h <= rule.height:
            return None
        return max(1, round(src_w * rule.height / src_h)), rule.height
    return None


def resize_image(image: Image.Image, target: tuple[int, int], resample: str) -> Image.Image:
    """Ресемплинг с корректной обработкой полупрозрачных краёв (premultiplied)."""
    has_alpha = image.mode in ("RGBA", "LA", "PA") or (image.mode == "P" and "transparency" in image.info)
    if not has_alpha:
        return image.resize(target, Image.Resampling.LANCZOS)

    rgba = image.convert("RGBA")
    if resample == "straight":
        # Исторический профиль использует стандартный Image.resize для RGBA.
        return rgba.resize(target, Image.Resampling.LANCZOS)

    pixels = np.asarray(rgba).astype(np.float32)
    alpha = pixels[:, :, 3]
    premultiplied = pixels[:, :, :3] * (alpha[:, :, None] / 255.0)
    channels = []
    for index in range(4):
        source = premultiplied[:, :, index] if index < 3 else alpha
        resized = Image.fromarray(source, mode="F").resize(target, Image.Resampling.LANCZOS)
        channels.append(np.asarray(resized))
    combined = np.stack(channels, axis=-1)
    out_alpha = np.clip(combined[:, :, 3], 0.0, 255.0)
    out = np.zeros_like(combined)
    np.divide(combined[:, :, :3] * 255.0, out_alpha[:, :, None], out=out[:, :, :3],
              where=out_alpha[:, :, None] > 0)
    out[:, :, 3] = out_alpha
    return Image.fromarray(np.clip(np.rint(out), 0, 255).astype(np.uint8), "RGBA")


def save_png(image: Image.Image, dst: Path, preserved: dict[bytes, bytes]) -> None:
    info = PngImagePlugin.PngInfo()
    for kind, payload in preserved.items():
        info.add(kind, payload)
    options: dict[str, object] = {"optimize": True}
    if len(info.chunks) > 0:
        options["pnginfo"] = info
    image.save(dst, "PNG", **options)
    if png_chunks(dst) != preserved:
        raise PipelineError(f"{dst}: изменились метаданные PNG при ресемплинге")


def alpha_bbox_pixels(image: Image.Image, threshold: int = 16) -> tuple[int, int, int, int] | None:
    """Границы заметной непрозрачности. Порог игнорирует слабые «звонкие» пиксели LANCZOS."""
    if image.mode not in ("RGBA", "LA", "PA") and not (image.mode == "P" and "transparency" in image.info):
        return None
    alpha = np.asarray(image.convert("RGBA"))[:, :, 3]
    ys, xs = np.nonzero(alpha >= threshold)
    if len(xs) == 0:
        return None
    return int(xs.min()), int(ys.min()), int(xs.max()) + 1, int(ys.max()) + 1


def verify_resized(before: Image.Image, after_path: Path, target: tuple[int, int],
                   resample: str) -> Image.Image:
    """Проверяет, что файл декодируется в те же пиксели, что и ресемплированный эталон."""
    with Image.open(after_path) as opened:
        opened.load()
        if opened.size != target:
            raise PipelineError(f"{after_path}: размер {opened.size} != {target}")
        after = opened.copy()

    expected = resize_image(before, target, resample)
    if after.mode != expected.mode:
        raise PipelineError(f"{after_path}: режим {after.mode} != {expected.mode}")
    if not np.array_equal(np.asarray(after), np.asarray(expected)):
        raise PipelineError(f"{after_path}: пиксели после сохранения отличаются от ресемплированного эталона")

    source_bbox = alpha_bbox_pixels(before)
    output_bbox = alpha_bbox_pixels(after)
    if source_bbox is not None:
        if output_bbox is None:
            raise PipelineError(f"{after_path}: потерян альфа-канал")
        scale_x = target[0] / before.width
        scale_y = target[1] / before.height
        expected_bbox = (
            round(source_bbox[0] * scale_x), round(source_bbox[1] * scale_y),
            round(source_bbox[2] * scale_x), round(source_bbox[3] * scale_y),
        )
        tolerance_x = max(2, round(target[0] * 0.03))
        tolerance_y = max(2, round(target[1] * 0.03))
        tolerances = (tolerance_x, tolerance_y, tolerance_x, tolerance_y)
        for expected_value, actual_value, tolerance in zip(expected_bbox, output_bbox, tolerances):
            if abs(expected_value - actual_value) > tolerance:
                raise PipelineError(
                    f"{after_path}: граница непрозрачной области сместилась ({expected_bbox} -> {output_bbox})")
    return after


def load_manifest(path: Path) -> dict:
    if not path.is_file():
        return {"version": MANIFEST_VERSION, "files": {}}
    data = json.loads(path.read_text(encoding="utf-8"))
    if data.get("version") != MANIFEST_VERSION:
        raise PipelineError(f"{path}: неподдерживаемая версия манифеста {data.get('version')}")
    data.setdefault("files", {})
    return data


def write_json_atomic(path: Path, data: dict) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    handle, temp_name = tempfile.mkstemp(prefix=path.name + ".", suffix=".tmp", dir=path.parent)
    try:
        with os.fdopen(handle, "w", encoding="utf-8") as stream:
            json.dump(data, stream, ensure_ascii=False, indent=2, sort_keys=True)
            stream.write("\n")
        os.replace(temp_name, path)
    except BaseException:
        Path(temp_name).unlink(missing_ok=True)
        raise


@contextmanager
def temporary_output(path: Path):
    # oxipng ожидает ещё не созданный файл. Соседний каталог сохраняет атомарность replace.
    with tempfile.TemporaryDirectory(dir=path.parent) as directory:
        yield Path(directory) / path.name


def copy_atomic(source: Path, destination: Path) -> None:
    destination.parent.mkdir(parents=True, exist_ok=True)
    with temporary_output(destination) as temp:
        shutil.copy2(source, temp)
        os.replace(temp, destination)


def backup_original(rel: str, assets: Path, backup: Path) -> None:
    destination = backup / rel
    if not destination.exists():
        copy_atomic(assets / rel, destination)


def image_info(path: Path) -> dict:
    with Image.open(path) as image:
        return {"width": image.width, "height": image.height,
                "bytes": path.stat().st_size, "sha256": sha256_file(path)}


def record_images(entry: dict, path: Path, original: Path) -> None:
    entry["runtime"] = image_info(path)
    if original.is_file():
        entry["original"] = image_info(original)


def validate_sources(args: argparse.Namespace, entries: dict) -> None:
    # Проверяем весь набор до первой записи, включая исключения и уже подходящие размеры.
    for rel, entry in entries.items():
        path, source = args.assets_dir / rel, args.backup_dir / rel
        original = entry.get("original", {}).get("sha256")
        runtime = entry["runtime"]["sha256"]
        if source.is_file() and sha256_file(source) != (original or runtime):
            raise PipelineError(f"{rel}: резервная копия не соответствует манифесту")
        if args.restore and original and not source.is_file():
            raise PipelineError(f"{rel}: нет оригинала в резервном каталоге")
        if path.is_file():
            current = sha256_file(path)
            if current != runtime:
                if current != original and not args.force:
                    raise PipelineError(f"{rel}: файл изменён вне пайплайна. Сохраните новый оригинал отдельно.")
                entry.pop("lossless", None)
                # После --restore исходный PNG может не проходить через ресемплинг
                # и остаться без перепаковки, если oxipng недоступен.
                if current == original:
                    entry["runtime"] = entry["original"].copy()
        if not path.is_file() and not args.restore:
            raise PipelineError(f"{rel}: файл не найден")


def restore(args: argparse.Namespace, manifest: dict) -> int:
    entries = [rel for rel, entry in manifest["files"].items() if entry.get("original")]
    if not entries:
        raise PipelineError("Для восстановления нужен манифест с хэшами оригиналов")
    if args.dry_run:
        for rel in entries:
            print(f"  будет восстановлен: {rel}")
        return 0

    for rel in entries:
        source, destination = args.backup_dir / rel, args.assets_dir / rel
        copy_atomic(source, destination)
    print(f"Восстановлено файлов: {len(entries)} из {args.backup_dir}")
    return 0


def check(args: argparse.Namespace, manifest: dict) -> int:
    assets = args.assets_dir
    problems: list[str] = []
    checked = 0

    for rule in RULES:
        path = assets / rule.path
        if not path.is_file():
            problems.append(f"нет файла правила: {rule.path}")
            continue
        with Image.open(path) as image:
            current = image.size
        target = target_size(rule, current)
        if target is not None:
            problems.append(f"{rule.path}: требуется правайзинг {current} -> {target}")
        if rule.path not in manifest["files"]:
            problems.append(f"{rule.path}: нет записи в манифесте")

    for rel in KEEP_ORIGINAL:
        if rel not in manifest["files"]:
            problems.append(f"{rel}: нет записи в манифесте (исключение из правайзинга)")

    for rel, entry in sorted(manifest["files"].items()):
        path = assets / rel
        if not path.is_file():
            problems.append(f"нет файла из манифеста: {rel}")
            continue
        checked += 1
        runtime = entry.get("runtime", {})
        actual_sha = sha256_file(path)
        actual_bytes = path.stat().st_size
        if runtime.get("sha256") != actual_sha or runtime.get("bytes") != actual_bytes:
            problems.append(f"{rel}: файл изменён вне пайплайна (ожидался sha {runtime.get('sha256', '')[:12]})")
            continue
        with Image.open(path) as image:
            actual_size = [image.width, image.height]
        if runtime.get("width") != actual_size[0] or runtime.get("height") != actual_size[1]:
            problems.append(f"{rel}: размер {actual_size} != манифест {runtime.get('width')}x{runtime.get('height')}")

    for problem in problems:
        print(f"ОШИБКА: {problem}", file=sys.stderr)
    print(f"Проверено записей манифеста: {checked}; правил: {len(RULES)}; проблем: {len(problems)}")
    return 1 if problems else 0


def _gaussian_kernel_1d(sigma: float) -> np.ndarray:
    radius = max(1, int(round(3.0 * sigma)))
    offsets = np.arange(-radius, radius + 1, dtype=np.float32)
    kernel = np.exp(-0.5 * (offsets / sigma) ** 2)
    return kernel / kernel.sum()


def _convolve_1d_reflect(field: np.ndarray, kernel: np.ndarray, axis: int) -> np.ndarray:
    radius = len(kernel) // 2
    pad_spec = [(0, 0)] * field.ndim
    pad_spec[axis] = (radius, radius)
    padded = np.pad(field, pad_spec, mode="reflect")
    result = np.zeros_like(field, dtype=np.float32)
    for idx, weight in enumerate(kernel):
        sl = [slice(None)] * field.ndim
        sl[axis] = slice(idx, idx + field.shape[axis])
        result += padded[tuple(sl)] * weight
    return result


def _gaussian_blur_2d(field: np.ndarray, sigma_y: float, sigma_x: float) -> np.ndarray:
    out = field.astype(np.float32, copy=False)
    if sigma_y > 0:
        out = _convolve_1d_reflect(out, _gaussian_kernel_1d(sigma_y), axis=0)
    if sigma_x > 0:
        out = _convolve_1d_reflect(out, _gaussian_kernel_1d(sigma_x), axis=1)
    return out


def _repair_source_image(rel: str, image: Image.Image) -> Image.Image:
    """Устраняет предсуществовавший прямоугольный вырез в альфе 02_fuji.png (3456x1152)."""
    if rel != "Arenas/Sakura/02_fuji.png" or image.size != (3456, 1152):
        return image

    arr = np.array(image.convert("RGBA"), dtype=np.float32)
    x0, x1 = 1148, 1370
    y_top, y_end = 556, 638
    src_top = 510

    out = arr.copy()
    h_fill = y_end - y_top
    w_fill = x1 - x0

    src_band = arr[src_top:y_top, x0:x1].copy()
    for dy in range(src_band.shape[0]):
        row = src_band[dy]
        valid = row[:, 3] > 200
        if valid.any() and (~valid).any():
            vx = np.where(valid)[0]
            all_x = np.arange(row.shape[0])
            for c in range(4):
                row[:, c] = np.interp(all_x, vx, row[vx, c])

    rev = src_band[::-1]
    fill_rgb = np.array([rev[i % rev.shape[0], :, :3] for i in range(h_fill)], dtype=np.float32)
    for c in range(3):
        fill_rgb[:, :, c] = _gaussian_blur_2d(fill_rgb[:, :, c], 3.5, 3.0)

    right_ref = arr[y_top:y_end, 1344:1366, :3].mean(axis=1, keepdims=True)
    right_ref = _gaussian_blur_2d(right_ref, 4.0, 0.0)
    xs = np.arange(x0, x1, dtype=np.float32)
    w_right_col = np.clip((xs - 1302.0) / (1344.0 - 1302.0), 0.0, 1.0)
    w_right_col = w_right_col * w_right_col * (3.0 - 2.0 * w_right_col)
    for i in range(h_fill):
        ra = float(arr[y_top + i, 1344:1362, 3].mean()) / 255.0
        if ra > 0.2:
            fill_rgb[i] = fill_rgb[i] * (1.0 - w_right_col[:, None] * ra) + right_ref[i] * (w_right_col[:, None] * ra)

    def smoothstep(t: np.ndarray) -> np.ndarray:
        t = np.clip(t, 0.0, 1.0)
        return t * t * (3.0 - 2.0 * t)

    ys = np.arange(y_top, y_end, dtype=np.float32)
    env_x = smoothstep((xs - 1152.0) / 24.0) * smoothstep((1362.0 - xs) / 24.0)
    env_bottom = smoothstep((632.0 - ys) / 39.0)
    target_a = _gaussian_blur_2d(255.0 * (env_bottom[:, None] * env_x[None, :]), 4.7, 4.7)

    for i, y in enumerate(range(y_top, y_end)):
        for j, x in enumerate(range(x0, x1)):
            orig_a = arr[y, x, 3]
            orig_rgb = arr[y, x, :3]
            if 558 <= y <= 562 and 1172 <= x <= 1342:
                out[y, x, :3] = fill_rgb[i, j]
                out[y, x, 3] = max(orig_a, 250.0)
                continue
            new_a = max(orig_a, target_a[i, j])
            if orig_a >= 245 or new_a <= orig_a + 0.5:
                continue
            rgb_mix = 1.0 if orig_a < 20 else (new_a - orig_a) / max(new_a, 1e-4)
            out[y, x, :3] = orig_rgb * (1.0 - rgb_mix) + fill_rgb[i, j] * rgb_mix
            out[y, x, 3] = new_a

    return Image.fromarray(np.clip(np.round(out), 0, 255).astype(np.uint8), "RGBA")


def run(args: argparse.Namespace, manifest: dict) -> int:
    assets, backup = args.assets_dir, args.backup_dir
    started = time.perf_counter()
    entries: dict = manifest.setdefault("files", {})
    changed: list[dict] = []
    restored: list[tuple[str, str]] = []
    skipped: list[tuple[str, str]] = []
    failed: list[str] = []

    # 0. Исключения: возвращаем оригинал, если он был ранее уменьшен.
    for rel, reason in KEEP_ORIGINAL.items():
        path = assets / rel
        backup_path = backup / rel
        if not path.is_file():
            failed.append(f"{rel}: файл не найден")
            continue
        with Image.open(path) as image:
            current_size = (image.width, image.height)
        backup_size = None
        if backup_path.is_file():
            with Image.open(backup_path) as image:
                backup_size = (image.width, image.height)
        if backup_size and rel not in entries and sha256_file(path) != sha256_file(backup_path) and not args.force:
            raise PipelineError(f"{rel}: неизвестная версия файла при наличии резервной копии")
        # Сравниваем размеры, а не хэши: lossless-перепаковка тоже меняет хэш, но не пиксели.
        if backup_size is not None and current_size != backup_size:
            if not args.dry_run:
                copy_atomic(backup_path, path)
            restored.append((rel, reason))
        if not args.dry_run:
            entry = entries.setdefault(rel, {})
            entry.update({
                "category": "deck",
                "resample": None,
                "basis": reason,
            })
            record_images(entry, path, backup_path)

    # 1. Правайзинг.
    if not args.only_lossless:
        for rule in RULES:
            path = assets / rule.path
            if not path.is_file():
                failed.append(f"{rule.path}: файл не найден")
                continue

            with Image.open(path) as opened:
                current_size = opened.size
            target = target_size(rule, current_size)

            if target is None:
                if current_size[0] <= (rule.width or current_size[0]) and current_size[1] <= (rule.height or current_size[1]):
                    skipped.append((rule.path, f"{current_size[0]}x{current_size[1]} — уже не больше целевого"))
                if not args.dry_run:
                    # Фиксируем в манифесте уже оптимизированные файлы (в т.ч. унаследованные
                    # от предыдущих запусков), чтобы --check и --restore видели весь набор.
                    entry = entries.setdefault(rule.path, {})
                    entry.setdefault("category", rule.category)
                    entry.setdefault("resample", rule.resample)
                    record_images(entry, path, backup / rule.path)
                continue

            backup_path = backup / rule.path
            current_sha = sha256_file(path)
            expected_runtime = (entries.get(rule.path) or {}).get("runtime", {}).get("sha256")
            backup_sha = sha256_file(backup_path) if backup_path.exists() else None
            original_sha = entries.get(rule.path, {}).get("original", {}).get("sha256")
            if not backup_sha and original_sha and current_sha != original_sha:
                raise PipelineError(f"{rule.path}: для ресемплинга требуется оригинал в резервном каталоге")
            if backup_path.exists() and current_sha != backup_sha and current_sha != expected_runtime and not args.force:
                raise PipelineError(
                    f"{rule.path}: файл изменён вне пайплайна (не совпадает ни с оригиналом в резервной копии, "
                    f"ни с записью манифеста). Сохраните новый оригинал и выполните --restore или --force.")

            if backup_path.exists():
                # Повторный запуск после смены правил: источник — сохранённый оригинал,
                # поэтому повторная деградация (двойной ресемплинг) невозможна.
                source_path = backup_path
            else:
                source_path = path

            with Image.open(source_path) as raw_source_image:
                raw_source_image.load()
                preserved = png_chunks(source_path)
                source_image = _repair_source_image(rule.path, raw_source_image)
                resized = resize_image(source_image, target, rule.resample)
                with temporary_output(path) as temp_path:
                    save_png(resized, temp_path, preserved)
                    verify_resized(source_image, temp_path, target, rule.resample)
                    before_bytes = path.stat().st_size
                    after_bytes = temp_path.stat().st_size
                    if not args.dry_run:
                        backup_original(rule.path, assets, backup)
                        os.replace(temp_path, path)

            changed.append({
                "path": rule.path,
                "category": rule.category,
                "fromSize": list(current_size),
                "toSize": list(target),
                "beforeBytes": before_bytes,
                "afterBytes": after_bytes,
            })
            if not args.dry_run:
                entry = entries.setdefault(rule.path, {})
                entry.update({
                    "category": rule.category,
                    "resample": rule.resample,
                    "basis": rule.basis,
                })
                record_images(entry, path, backup_path)

    # 2. Lossless-перепаковка PNG (oxipng), если он доступен.
    lossless_summary = lossless_pass(args, entries, failed)

    if not args.dry_run:
        write_json_atomic(args.manifest, {
            "version": MANIFEST_VERSION,
            "pillow": PILLOW_VERSION,
            "files": entries,
        })

    # 3. Отчёт.
    elapsed = time.perf_counter() - started
    print_report(changed, restored, skipped, failed, lossless_summary, elapsed, args)
    return 1 if failed else 0


def find_oxipng(explicit: str | None) -> tuple[str, str] | None:
    candidates = [explicit] if explicit else []
    candidates += [shutil.which("oxipng"), shutil.which("oxipng.exe")]
    for candidate in candidates:
        if not candidate:
            continue
        try:
            output = subprocess.run([candidate, "--version"], capture_output=True, text=True, timeout=10)
        except (OSError, subprocess.TimeoutExpired):
            continue
        if output.returncode == 0:
            version = (output.stdout or output.stderr).strip().splitlines()[0]
            return candidate, version
    return None


def lossless_pass(args: argparse.Namespace, entries: dict, failed: list[str]) -> dict:
    summary = {"available": False, "tool": "", "changed": [], "skipped": [], "saved": 0, "files": 0}
    if args.no_lossless:
        summary["skipped"].append("lossless отключён (--no-lossless)")
        return summary

    tool = find_oxipng(args.oxipng)
    if tool is None:
        summary["skipped"].append("oxipng не найден: lossless-перепаковка пропущена (runtime-зависимостью не является)")
        if args.require_lossless:
            failed.append("oxipng не найден, а указан --require-lossless")
        return summary

    oxipng, version = tool
    summary["available"] = True
    summary["tool"] = version
    assets, backup = args.assets_dir, args.backup_dir

    candidates: list[Path] = []
    for path in sorted(assets.rglob("*.png")):
        rel = str(path.relative_to(assets)).replace("\\", "/")
        entry = entries.get(rel, {})
        if entry.get("lossless", {}).get("tool") == version and entry.get("runtime", {}).get("sha256") == sha256_file(path):
            continue
        candidates.append(path)

    def optimize(path: Path) -> dict:
        rel = str(path.relative_to(assets)).replace("\\", "/")
        before_bytes = path.stat().st_size
        current_sha = sha256_file(path)
        backup_path = backup / rel
        expected_runtime = (entries.get(rel) or {}).get("runtime", {}).get("sha256")
        original_sha = entries.get(rel, {}).get("original", {}).get("sha256")
        if not backup_path.is_file() and original_sha and current_sha != original_sha:
            return {"path": rel, "rejected": "нет резервной копии оригинала"}
        if backup_path.is_file() and current_sha != sha256_file(backup_path) and \
                current_sha != expected_runtime and not args.force:
            return {"path": rel, "rejected": "изменён вне пайплайна; выполните --restore или --force"}
        before_chunks = png_chunks(path)
        try:
            with temporary_output(path) as temp_path:
                return compress(path, temp_path, rel, before_bytes, before_chunks)
        except (OSError, subprocess.TimeoutExpired) as error:
            return {"path": rel, "error": str(error)[:300]}

    def compress(path: Path, temp_path: Path, rel: str, before_bytes: int, before_chunks: dict) -> dict:
        result = subprocess.run([oxipng, "-o", "max", "--quiet", "--out", str(temp_path), str(path)],
                                capture_output=True, text=True, timeout=600)
        if result.returncode != 0 or not temp_path.is_file():
            return {"path": rel, "error": (result.stderr or "oxipng failed").strip()[:300]}
        after_bytes = temp_path.stat().st_size
        if after_bytes >= before_bytes:
            return {"path": rel, "rejected": "нет выигрыша"}
        if after_bytes > before_bytes * (1.0 - LOSSLESS_MIN_SAVING_RATIO) or \
                before_bytes - after_bytes < LOSSLESS_MIN_SAVING_BYTES:
            return {"path": rel, "rejected": f"выигрыш {before_bytes - after_bytes} B ниже порога"}
        with Image.open(path) as before_image, Image.open(temp_path) as after_image:
            before_image.load()
            after_image.load()
            if before_image.size != after_image.size:
                return {"path": rel, "rejected": "изменился размер"}
            # oxipng может убрать неиспользуемый альфа-канал (RGBA -> RGB у непрозрачных
            # изображений): сравниваем именно декодированные RGBA-пиксели.
            if not np.array_equal(np.asarray(before_image.convert("RGBA")), np.asarray(after_image.convert("RGBA"))):
                return {"path": rel, "rejected": "пиксели не идентичны"}
        if png_chunks(temp_path) != before_chunks:
            return {"path": rel, "rejected": "изменились метаданные PNG"}
        if args.dry_run:
            return {"path": rel, "dryRunBytes": before_bytes - after_bytes}
        backup_original(rel, assets, backup)
        os.replace(temp_path, path)
        return {"path": rel, "beforeBytes": before_bytes, "afterBytes": after_bytes}

    workers = max(1, args.jobs)
    with ThreadPoolExecutor(max_workers=workers) as pool:
        results = list(pool.map(optimize, candidates))

    summary["files"] = len(candidates)
    for result in results:
        rel = result["path"]
        if "error" in result:
            failed.append(f"{rel}: lossless: {result['error']}")
            continue
        if "rejected" in result:
            summary["skipped"].append(f"{rel}: {result['rejected']}")
            continue
        if "dryRunBytes" in result:
            summary["saved"] += result["dryRunBytes"]
            summary["changed"].append({"path": rel, "beforeBytes": 0, "afterBytes": 0,
                                       "savedBytes": result["dryRunBytes"], "dryRun": True})
            continue
        saved = result["beforeBytes"] - result["afterBytes"]
        summary["saved"] += saved
        summary["changed"].append({"path": rel, "beforeBytes": result["beforeBytes"],
                                   "afterBytes": result["afterBytes"], "savedBytes": saved})
        entry = entries.setdefault(rel, {})
        entry["lossless"] = {"tool": version, "savedBytes": saved}
        record_images(entry, assets / rel, backup / rel)
    return summary


def print_report(changed: list[dict], restored: list[tuple[str, str]], skipped: list[tuple[str, str]], failed: list[str],
                 lossless: dict, elapsed: float, args: argparse.Namespace) -> None:
    print()
    if restored:
        print("Возвращены оригиналы (файл используется в нескольких местах):")
        for rel, reason in restored:
            print(f"  {rel}: {reason}")
    if changed:
        print("Правайзинг:")
        for item in changed:
            print(f"  {item['path']:<58} {item['fromSize'][0]}x{item['fromSize'][1]} -> "
                  f"{item['toSize'][0]}x{item['toSize'][1]}  "
                  f"{item['beforeBytes'] / 1024:.0f} -> {item['afterBytes'] / 1024:.0f} КиБ  [{item['category']}]")
    if skipped:
        print(f"Без изменений: {len(skipped)}")
        if args.verbose:
            for path, reason in skipped:
                print(f"  {path}: {reason}")
    if lossless.get("available"):
        print(f"Lossless oxipng ({lossless['tool']}): проверено {lossless['files']} PNG, "
              f"изменено {len(lossless['changed'])}, сэкономлено {lossless['saved'] / 1024:.0f} КиБ")
        if args.verbose:
            for item in lossless["changed"]:
                print(f"  {item['path']}: -{item['savedBytes'] / 1024:.1f} КиБ")
            for item in lossless["skipped"]:
                print(f"  пропущено: {item}")
    else:
        for reason in lossless.get("skipped", []):
            print(reason)

    resize_before = sum(item["beforeBytes"] for item in changed)
    resize_after = sum(item["afterBytes"] for item in changed)
    print()
    print(f"Правайзинг: файлов {len(changed)}, на диске {resize_before / 1048576:.2f} -> {resize_after / 1048576:.2f} МиБ "
          f"(−{(resize_before - resize_after) / 1048576:.2f} МиБ)")
    print(f"Lossless: −{lossless.get('saved', 0) / 1048576:.2f} МиБ")
    print(f"Время: {elapsed:.1f} с")
    if failed:
        print("Ошибки:", file=sys.stderr)
        for item in failed:
            print(f"  {item}", file=sys.stderr)
    if args.dry_run:
        print("Режим проверки: файлы не изменялись.")


def main() -> int:
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    if hasattr(sys.stderr, "reconfigure"):
        sys.stderr.reconfigure(encoding="utf-8", errors="replace")
    parser = argparse.ArgumentParser(description="Правайзинг и lossless-оптимизация runtime-ресурсов KAGEYOMI")
    parser.add_argument("--assets-dir", type=Path, default=DEFAULT_ASSETS)
    parser.add_argument("--backup-dir", type=Path, default=DEFAULT_BACKUP)
    parser.add_argument("--manifest", type=Path, default=DEFAULT_MANIFEST)
    parser.add_argument("--dry-run", action="store_true", help="показать план, ничего не менять")
    parser.add_argument("--restore", action="store_true", help="вернуть оригиналы из резервного каталога")
    parser.add_argument("--check", action="store_true", help="проверить соответствие манифесту и правилам")
    parser.add_argument("--only-lossless", action="store_true", help="пропустить правайзинг, только lossless")
    parser.add_argument("--no-lossless", action="store_true", help="не запускать oxipng")
    parser.add_argument("--oxipng", default=None, help="путь к oxipng (по умолчанию — поиск в PATH)")
    parser.add_argument("--require-lossless", action="store_true", help="ошибка, если oxipng не найден")
    parser.add_argument("--jobs", type=int, default=min(4, os.cpu_count() or 1), help="потоков для oxipng")
    parser.add_argument("--force", action="store_true",
                        help="разрешить работу с файлами, изменёнными вне пайплайна (без перезаписи оригинала)")
    parser.add_argument("--verbose", action="store_true")
    args = parser.parse_args()

    if not args.assets_dir.is_dir():
        print(f"Каталог ресурсов не найден: {args.assets_dir}", file=sys.stderr)
        return 1

    try:
        manifest = load_manifest(args.manifest)
        for rel in set(manifest["files"]) | set(KEEP_ORIGINAL) | {rule.path for rule in RULES}:
            for root in (args.assets_dir, args.backup_dir):
                if Path(rel).anchor or not (root / rel).resolve().is_relative_to(root.resolve()):
                    raise PipelineError(f"Недопустимый путь ресурса: {rel}")
        if args.check:
            return check(args, manifest)
        validate_sources(args, manifest["files"])
        if args.restore:
            return restore(args, manifest)
        return run(args, manifest)
    except PipelineError as error:
        print(f"ОШИБКА: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
