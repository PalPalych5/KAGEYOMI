# /// script
# requires-python = ">=3.12"
# dependencies = [
#   "pillow==12.3.0",
#   "numpy==2.3.5",
# ]
# ///
"""Сборка иконки приложения KAGEYOMI из утверждённого знака K.

Знак K не перерисовывается: берётся утверждённый KAGEYOMI-K-mark.png,
обрезается по границам чернил и размещается на плитке бумаги васи.
Фон плитки — фрагмент washi_sheet_settings.png, приведённый к цвету
бумаги главного меню (#EDE0C8). Результат — многокадровый AppIcon.ico
с размерами 16, 24, 32, 48, 64, 128 и 256 px.

Запуск из корня репозитория:
    uv run tools/branding/prepare_app_icon.py \\
        --preview-dir artifacts/branding

Исходники не изменяются. Пути к ним можно переопределить аргументами CLI.
"""

from __future__ import annotations

import argparse
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont

REPO_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_SIGN = REPO_ROOT / "design-workspace" / "branding" / "source" / "KAGEYOMI-K-mark.png"
DEFAULT_PAPER = REPO_ROOT / "src" / "YomiLite.App" / "Assets" / "Ui" / "Paper" / "washi_sheet_settings.png"
DEFAULT_OUTPUT = REPO_ROOT / "src" / "YomiLite.App" / "Assets" / "AppIcon.ico"
FONT_DIR = REPO_ROOT / "src" / "YomiLite.App" / "Assets" / "Fonts" / "Lora"

MASTER_SIZE = 256
ICON_SIZES = (16, 24, 32, 48, 64, 128, 256)
# Рабочая область листа васи без рваного края.
PAPER_CROP = (150, 160, 720, 700)
PAPER_COLOR = (237, 224, 200)
PAPER_TEXTURE = 0.75
# Скругление плитки: 44 px на холсте 256 px.
CORNER_RADIUS = 44 / 256
# Ширина чернильного знака K на плитке: 214 px исходника, без масштабирования.
K_WIDTH_FRACTION = 214 / 256


def load_sign(path: Path) -> Image.Image:
    with Image.open(path) as image:
        sign = image.convert("RGBA")
    pixels = np.asarray(sign)
    ys, xs = np.nonzero(pixels[..., 3] > 0)
    if len(xs) == 0:
        raise ValueError(f"{path}: в знаке K нет непрозрачных пикселей")
    return sign.crop((int(xs.min()), int(ys.min()), int(xs.max()) + 1, int(ys.max()) + 1))


def rounded_mask(size: int, supersample: int = 4) -> Image.Image:
    """Маска плитки с антиалиасингом: рисуется в 4x и уменьшается."""
    large = size * supersample
    mask = Image.new("L", (large, large), 0)
    ImageDraw.Draw(mask).rounded_rectangle(
        (0, 0, large - 1, large - 1),
        radius=round(large * CORNER_RADIUS),
        fill=255,
    )
    return mask.resize((size, size), Image.Resampling.LANCZOS)


def paper_tile(path: Path, size: int) -> Image.Image:
    with Image.open(path) as sheet:
        patch = sheet.convert("RGB").crop(PAPER_CROP).resize((size, size), Image.Resampling.LANCZOS)
    pixels = np.asarray(patch).astype(np.float32)
    target = np.asarray(PAPER_COLOR, np.float32)
    # Совмещаем средний цвет с бумагой меню, сохраняя фактуру листа.
    pixels = target + (pixels - pixels.mean(axis=(0, 1), keepdims=True)) * PAPER_TEXTURE
    return Image.fromarray(np.clip(np.rint(pixels), 0, 255).astype(np.uint8)).convert("RGBA")


def build_master(sign_path: Path, paper_path: Path) -> Image.Image:
    tile = paper_tile(paper_path, MASTER_SIZE)
    tile.putalpha(rounded_mask(MASTER_SIZE))
    canvas = Image.new("RGBA", (MASTER_SIZE, MASTER_SIZE), (0, 0, 0, 0))
    canvas.alpha_composite(tile)

    sign = load_sign(sign_path)
    target_width = round(MASTER_SIZE * K_WIDTH_FRACTION)
    if sign.width != target_width:
        target_height = round(sign.height * target_width / sign.width)
        sign = sign.resize((target_width, target_height), Image.Resampling.LANCZOS)
    canvas.alpha_composite(sign, ((MASTER_SIZE - sign.width) // 2, (MASTER_SIZE - sign.height) // 2))
    return canvas


def load_font(name: str, size: int) -> ImageFont.FreeTypeFont | ImageFont.ImageFont:
    try:
        return ImageFont.truetype(str(FONT_DIR / name), size)
    except OSError:
        return ImageFont.load_default(size=size)


def render_preview(master: Image.Image, path: Path, sizes: tuple[int, ...]) -> None:
    """Контактный лист: фактические размеры на светлом и тёмном фоне и увеличение x4."""
    width, height = 1240, 830
    sheet = Image.new("RGB", (width, height), (245, 242, 235))
    draw = ImageDraw.Draw(sheet)
    title_font = load_font("Lora-SemiBold.ttf", 28)
    subtitle_font = load_font("Lora-Regular.ttf", 15)
    section_font = load_font("Lora-SemiBold.ttf", 18)
    label_font = load_font("Lora-Regular.ttf", 14)
    ink = (35, 31, 23)
    muted = (101, 88, 74)

    draw.text((40, 24), "KAGEYOMI — иконка приложения", font=title_font, fill=ink, anchor="la")
    draw.text((40, 64), "Утверждённый знак K на бумаге васи · размеры 16–256 px",
              font=subtitle_font, fill=muted, anchor="la")

    draw.text((40, 374), "256 px · светлый фон", font=label_font, fill=muted, anchor="la")
    sheet.paste(master, (40, 110), master)

    draw.rounded_rectangle((32, 406, 32 + 272, 406 + 310), radius=14, fill=(30, 27, 24))
    sheet.paste(master, (40, 414), master)
    draw.text((40, 678), "256 px · тёмный фон", font=label_font, fill=(236, 227, 212), anchor="la")

    draw.text((340, 96), "Фактические размеры", font=section_font, fill=ink, anchor="la")
    columns = [16, 24, 32, 48, 64, 128]
    widths = [66, 66, 70, 78, 96, 180]
    gap = 14
    row_width = sum(widths) + gap * (len(widths) - 1)
    row_left = 330 + (880 - row_width) // 2

    def draw_size_row(background: tuple[int, int, int], top: int, text_color: tuple[int, int, int]) -> None:
        draw.rounded_rectangle((330, top, 330 + 880, top + 194), radius=12, fill=background)
        x = row_left
        for size, column in zip(columns, widths):
            if size in sizes:
                icon = master.resize((size, size), Image.Resampling.LANCZOS)
                sheet.paste(icon, (x + (column - size) // 2, top + 84 - size // 2), icon)
                draw.text((x + column // 2, top + 158), f"{size} px",
                          font=label_font, fill=text_color, anchor="ma")
            x += column + gap

    draw_size_row((250, 248, 243), 128, ink)
    draw_size_row((33, 29, 25), 340, (236, 227, 212))

    draw.text((340, 548), "Увеличение ×4", font=section_font, fill=ink, anchor="la")
    x = 340
    for size in (16, 24, 32, 48):
        enlarged = master.resize((size * 4, size * 4), Image.Resampling.NEAREST)
        sheet.paste(enlarged, (x, 594), enlarged)
        draw.text((x, 594 + size * 4 + 8), f"{size} px ×4", font=label_font, fill=muted, anchor="la")
        x += size * 4 + 32
    sheet.save(path)


def main() -> int:
    parser = argparse.ArgumentParser(description="Сборка иконки приложения KAGEYOMI")
    parser.add_argument("--sign", type=Path, default=DEFAULT_SIGN, help="Утверждённый знак K (PNG).")
    parser.add_argument("--paper", type=Path, default=DEFAULT_PAPER, help="Лист васи для фона плитки.")
    parser.add_argument("--output", type=Path, default=DEFAULT_OUTPUT, help="Выходной ICO.")
    parser.add_argument("--preview-dir", type=Path, default=None,
                        help="Каталог для контактного листа и PNG 256 px.")
    args = parser.parse_args()

    sign_path = args.sign.resolve()
    paper_path = args.paper.resolve()
    output = args.output.resolve()
    if not sign_path.is_file():
        raise FileNotFoundError(f"Не найден утверждённый знак K: {sign_path}")
    if not paper_path.is_file():
        raise FileNotFoundError(f"Не найден лист васи: {paper_path}")

    master = build_master(sign_path, paper_path)
    output.parent.mkdir(parents=True, exist_ok=True)
    master.save(output, format="ICO", sizes=[(size, size) for size in ICON_SIZES])
    print(f"Иконка: {output} ({output.stat().st_size} байт, размеры {', '.join(map(str, ICON_SIZES))} px)")

    if args.preview_dir is not None:
        preview_dir = args.preview_dir.resolve()
        preview_dir.mkdir(parents=True, exist_ok=True)
        master.save(preview_dir / "app_icon_256.png")
        render_preview(master, preview_dir / "app_icon_preview.png", ICON_SIZES)
        print(f"Превью: {preview_dir / 'app_icon_preview.png'}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
