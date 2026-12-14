# /// script
# dependencies = ["pillow", "numpy", "opencv-python-headless", "scipy"]
# ///
"""Подготовка ресурсов главного меню YOMI-Lite из утверждённых исходников.

Запуск из корня репозитория:
    uv run tools/main-menu/prepare_assets.py \
        --source-dir design-workspace/main-menu/source \
        --output-dir src/YomiLite.App/Assets/MainMenu \
        --diagnostics-dir design-workspace/main-menu/diagnostics

Исходники не изменяются. Все пути относительны к корню репозитория (или задаются аргументами CLI).
"""
import argparse
import json
from pathlib import Path

import cv2
import numpy as np
from PIL import Image
from scipy import ndimage as ndi

REPO_ROOT = Path(__file__).resolve().parent.parent.parent
SRC = REPO_ROOT / "design-workspace" / "main-menu" / "source"
DIAG = REPO_ROOT / "design-workspace" / "main-menu" / "diagnostics"
OUT = REPO_ROOT / "src" / "YomiLite.App" / "Assets" / "MainMenu"
INK = (20, 16, 14)
CANVAS = (1672, 941)  # единая система координат = эталонный пейзаж
META: dict = {"canvas": {"width": CANVAS[0], "height": CANVAS[1],
                         "note": "Все координаты в пикселях эталонного пейзажа 1672x941; нормализованные = px / размер."}}


def load(name):
    return np.asarray(Image.open(SRC / name).convert("RGBA")).astype(np.uint8)


def save(arr, path: Path):
    path.parent.mkdir(parents=True, exist_ok=True)
    Image.fromarray(arr).save(path, optimize=True)


def clean_alpha(rgba, floor=6, min_area=24, keep_near=0):
    """Убирает почти прозрачный шум и изолированные крошки, не бинаризуя край."""
    out = rgba.copy()
    a = out[..., 3]
    a[a < floor] = 0
    lab, n = ndi.label(a > 24)
    if n:
        areas = ndi.sum(np.ones_like(a), lab, range(1, n + 1))
        small = np.isin(lab, np.where(areas < min_area)[0] + 1)
        # полупрозрачная кайма вокруг удалённой крошки тоже уходит
        small = ndi.binary_dilation(small, iterations=2) & ~ndi.binary_dilation(
            np.isin(lab, np.where(areas >= min_area)[0] + 1), iterations=2)
        a[small] = 0
    out[a == 0, :3] = 0
    return out


def decontaminate(rgba, bg):
    """Снимает ореол фона: для полупрозрачных пикселей восстанавливает цвет переднего плана
    в предположении, что исходник был смешан с bg (белым или чёрным)."""
    out = rgba.astype(np.float32)
    a = out[..., 3:4] / 255.0
    bgc = np.array(bg, np.float32)
    semi = (a > 0.02) & (a < 0.98)
    fg = np.where(semi, (out[..., :3] - bgc * (1 - a)) / np.maximum(a, 1e-3), out[..., :3])
    # применяем только там, где цвет действительно сдвинут к фону
    out[..., :3] = np.clip(fg, 0, 255)
    return out.astype(np.uint8)


def crop(rgba, pad=6):
    ys, xs = np.nonzero(rgba[..., 3] > 0)
    y0, y1 = max(ys.min() - pad, 0), min(ys.max() + pad + 1, rgba.shape[0])
    x0, x1 = max(xs.min() - pad, 0), min(xs.max() + pad + 1, rgba.shape[1])
    return rgba[y0:y1, x0:x1], (int(x0), int(y0))


def ink_recolor(rgba):
    out = rgba.copy()
    out[..., 0], out[..., 1], out[..., 2] = INK
    out[out[..., 3] == 0, :3] = 0
    return out


def bands(alpha, axis, min_gap=6, thresh=8):
    """Разбиение по пустым полосам проекции альфа-канала."""
    prof = (alpha > thresh).sum(axis=axis)
    on = prof > 0
    segs, start, gap = [], None, 0
    for i, v in enumerate(on):
        if v:
            if start is None:
                start = i
            gap = 0
            end = i
        elif start is not None:
            gap += 1
            if gap >= min_gap:
                segs.append((start, end + 1)); start = None
    if start is not None:
        segs.append((start, end + 1))
    return segs


def split_n(alpha, axis, n, min_sep=60):
    """Ровно n частей: разрезы в n-1 самых глубоких впадинах сглаженной проекции альфы."""
    prof = alpha.astype(np.float32).sum(axis=axis)
    prof = np.convolve(prof, np.ones(15) / 15, "same")
    nz = np.nonzero(prof > prof.max() * 0.002)[0]
    lo, hi = nz.min(), nz.max() + 1
    cand = [i for i in range(lo + min_sep, hi - min_sep) if prof[i] <= prof[i - 1] and prof[i] <= prof[i + 1]]
    cand.sort(key=lambda i: prof[i])
    cuts = []
    for c in cand:
        if all(abs(c - k) >= min_sep for k in cuts):
            cuts.append(c)
        if len(cuts) == n - 1:
            break
    edges = [lo] + sorted(cuts) + [hi]
    return list(zip(edges[:-1], edges[1:]))


def resize(rgba, max_w):
    if rgba.shape[1] <= max_w:
        return rgba
    h = round(rgba.shape[0] * max_w / rgba.shape[1])
    im = Image.fromarray(rgba)
    # масштабирование в предумноженном виде, чтобы не тянуть цвет прозрачных пикселей
    p = np.asarray(im).astype(np.float32)
    p[..., :3] *= p[..., 3:4] / 255
    small = np.stack([np.asarray(Image.fromarray(p[..., c].astype(np.float32), "F").resize((max_w, h), Image.LANCZOS))
                      for c in range(4)], -1)
    small[..., 3] = np.clip(small[..., 3], 0, 255)
    small[..., :3] = np.where(small[..., 3:4] > 0.5, small[..., :3] * 255 / np.maximum(small[..., 3:4], 1e-3), 0)
    return np.clip(small, 0, 255).astype(np.uint8)


def checker_preview(items, path, cell=260):
    """Каждый спрайт на кремовом, тёмном и пурпурном фоне."""
    bgs = [(236, 224, 200), (24, 18, 15), (200, 60, 160)]
    rows = []
    for it in items:
        th = Image.fromarray(it); th.thumbnail((cell, cell))
        row = Image.new("RGB", (cell * 3, cell))
        for i, c in enumerate(bgs):
            tile = Image.new("RGB", (cell, cell), c)
            tile.paste(th, ((cell - th.width) // 2, (cell - th.height) // 2), th)
            row.paste(tile, (i * cell, 0))
        rows.append(row)
    sheet = Image.new("RGB", (cell * 3, cell * len(rows)))
    for i, r in enumerate(rows):
        sheet.paste(r, (0, i * cell))
    DIAG.mkdir(exist_ok=True)
    sheet.save(path)


# ---------------------------------------------------------------- фоны
def backgrounds():
    ref = load("landscape_reference_clouds_sakura.png")
    cl = load("landscape_cloudless.png")
    rs = np.asarray(Image.open(SRC / "landscape_restored_nb.jpg").convert("RGBA").resize(CANVAS, Image.LANCZOS))
    g = lambda x: cv2.GaussianBlur(cv2.cvtColor(x[..., :3], cv2.COLOR_RGB2GRAY).astype(np.float32), (5, 5), 0)
    reg = {}
    aligned = {}
    # опорная область: нижняя половина и архитектура — без неба, облаков и ветвей
    roi = np.zeros(CANVAS[::-1], np.uint8); roi[430:, 480:] = 1; roi[200:430, 1270:] = 1
    for name, img in (("cloudless", cl), ("restored", rs)):
        warp = np.eye(2, 3, dtype=np.float32)
        try:
            _, warp = cv2.findTransformECC(g(ref), g(img), warp, cv2.MOTION_AFFINE,
                                           (cv2.TERM_CRITERIA_EPS | cv2.TERM_CRITERIA_COUNT, 200, 1e-6), roi, 5)
        except cv2.error as e:
            print("ECC failed", name, e)
        al = cv2.warpAffine(img, warp, CANVAS, flags=cv2.INTER_LANCZOS4 | cv2.WARP_INVERSE_MAP,
                            borderMode=cv2.BORDER_REPLICATE)
        aligned[name] = al
        diff = np.abs(al[..., :3].astype(int) - ref[..., :3].astype(int)).mean(-1)
        reg[name] = {"affine_to_reference": warp.round(5).tolist(),
                     "mean_abs_diff_lower_half": round(float(diff[480:, 480:].mean()), 2),
                     "mean_abs_diff_sky": round(float(diff[:300, 600:1250].mean()), 2)}
        heat = cv2.applyColorMap(np.clip(diff * 3, 0, 255).astype(np.uint8), cv2.COLORMAP_INFERNO)[..., ::-1]
        Image.fromarray(np.concatenate([ref[..., :3], al[..., :3], heat], 1)).resize((1672 * 3 // 2, 941 // 2)).save(
            DIAG / f"02_align_{name}.png")
        # блинк-проверка: шахматка 8x8 из эталона и выровненного слоя
        cb = ref[..., :3].copy(); t = 110
        yy, xx = np.mgrid[:CANVAS[1], :CANVAS[0]]
        sel = ((yy // t + xx // t) % 2).astype(bool)
        cb[sel] = al[..., :3][sel]
        Image.fromarray(cb).save(DIAG / f"03_checker_{name}.png")
    META["background_registration"] = reg
    bg = OUT / "Background"
    save(ref, bg / "menu_landscape.png")
    # подготовленные слои следующего этапа, выровненные в систему эталона
    save(aligned["cloudless"], bg / "landscape_cloudless_aligned.png")
    save(aligned["restored"], bg / "landscape_restored_aligned.png")
    return ref, aligned


# ---------------------------------------------------------------- окружение
def split_bands(name, outdir, prefix, names, bg_hint, min_gap=10, axis_rows=True):
    src = load(name)
    segs = [s for s in bands(src[..., 3], axis=1, min_gap=min_gap, thresh=20) if s[1] - s[0] >= 60]
    if len(segs) != len(names):
        segs = split_n(src[..., 3], axis=1, n=len(names))
    print(name, "bands", segs)
    items, meta = [], []
    for i, (y0, y1) in enumerate(segs[:len(names)]):
        part = clean_alpha(src[y0:y1], min_area=40)
        part = decontaminate(part, bg_hint)
        part = clean_alpha(part, min_area=40)
        part, (x, y) = crop(part, pad=4)
        fn = f"{prefix}_{i + 1:02d}_{names[i]}.png"
        save(part, outdir / fn)
        items.append(part)
        meta.append({"file": fn, "source_rect": [x, y0 + y, part.shape[1], part.shape[0]]})
    return items, meta


def split_grid(name, outdir, prefix, names, bg_hint):
    src = load(name)
    rows = split_n(src[..., 3], axis=1, n=2, min_sep=200)
    items, meta, k = [], [], 0
    for (y0, y1) in rows:
        cols = split_n(src[y0:y1, :, 3], axis=0, n=3, min_sep=150)
        for (x0, x1) in cols:
            if k >= len(names):
                break
            part = decontaminate(clean_alpha(src[y0:y1, x0:x1], min_area=40), bg_hint)
            part, (x, y) = crop(part, pad=4)
            fn = f"{prefix}_{k + 1:02d}_{names[k]}.png"
            save(part, outdir / fn)
            items.append(part)
            meta.append({"file": fn, "source_rect": [x0 + x, y0 + y, part.shape[1], part.shape[0]]})
            k += 1
    print(name, "grid", rows, "->", k)
    return items, meta


def vertical_loop(rgba):
    """Бесшовная по вертикали текстура: смешение с копией, сдвинутой на половину высоты."""
    a = rgba[..., 3]
    ys, xs = np.nonzero(a > 230)
    # внутренняя часть без рваной верхней/нижней кромки
    y0, y1 = ys.min() + int(0.08 * (ys.max() - ys.min())), ys.max() - int(0.12 * (ys.max() - ys.min()))
    core = rgba[y0:y1].astype(np.float32)
    h = core.shape[0]
    w = (1 - np.abs(np.linspace(-1, 1, h)))[:, None, None]
    rolled = np.roll(core, h // 2, axis=0)
    loop = core * w + rolled * (1 - w)
    return np.clip(loop, 0, 255).astype(np.uint8)


def environment():
    env = OUT / "Environment"
    m = {}
    items, m["clouds"] = split_bands("clouds_sheet.png", env / "Clouds", "cloud",
                                     ["stratus_violet", "stratus_glow", "streak_sunset", "cumulus_group", "streak_pink", "wisps_lilac"],
                                     (0, 0, 0), min_gap=6)
    checker_preview(items, DIAG / "10_clouds.png")
    items, m["fog"] = split_bands("fog_sheet.png", env / "Fog", "fog",
                                  ["ridge_warm", "bank_soft", "ridge_cool", "ridge_sunset", "bank_heavy", "veil_low"],
                                  (255, 255, 255), min_gap=6)
    checker_preview(items, DIAG / "11_fog.png")
    wf = env / "Waterfalls"
    wf_diag = DIAG / "waterfalls"
    nb, nb_meta = split_grid("waterfalls_nb.png", wf_diag, "nb",
                             ["sheet_smooth", "sheet_streaks", "sheet_foam", "veil_dark", "glints_gold", "streams_mist"], (0, 0, 0))
    gp, gp_meta = split_grid("waterfalls_sheet.png", wf_diag, "stream",
                             ["sheet_warm", "sheet_strands", "sheet_foam", "sheet_mist", "streaks_diagonal", "sheet_fine"], (0, 0, 0))
    loop_sources = [
        (nb[1], "waterfall_soft_streaks_loop.png"),
        (nb[2], "waterfall_foam_loop.png"),
        (gp[1], "waterfall_fine_strands_loop.png"),
    ]
    loops = []
    m["waterfall_loops"] = []
    for it, fn in loop_sources:
        lp = vertical_loop(it)
        save(lp, wf / "Loops" / fn)
        m["waterfall_loops"].append("Loops/" + fn)
        loops.append(np.concatenate([lp, lp], 0))
    checker_preview(nb + gp, DIAG / "12_waterfalls.png")
    checker_preview(loops, DIAG / "13_waterfall_loops_tiled_x2.png")
    # Текстуры озера не используются в рантайме (используется искажение базового фона), сохраняем только в диагностику.
    lk_diag = DIAG / "lake"
    names = ["ripple_fine", "glints_light", "reflection_gold", "reflection_sky", "waves_cool", "rings_concentric"]
    a, _ = split_bands("lake_nb.png", lk_diag, "nb", names, (0, 0, 0), min_gap=8)
    b, _ = split_bands("lake_sheet.png", lk_diag, "ripples",
                       ["ripple_cool", "glints_soft", "reflection_gold", "reflection_sky", "waves_cool", "ripple_rings"], (0, 0, 0), min_gap=8)
    checker_preview(a + b, DIAG / "14_lake.png")
    # лепестки 4x4
    src = load("petals_sheet.png")
    H, W = src.shape[:2]
    petals, pm = [], []
    for r in range(4):
        for c in range(4):
            cell = src[r * H // 4:(r + 1) * H // 4, c * W // 4:(c + 1) * W // 4]
            cell = clean_alpha(cell, min_area=200)
            lab, n = ndi.label(cell[..., 3] > 30)
            if n > 1:  # оставляем только сам лепесток
                areas = ndi.sum(np.ones(lab.shape), lab, range(1, n + 1))
                keep = ndi.binary_dilation(lab == (np.argmax(areas) + 1), iterations=4)
                cell[~keep] = 0
            cell = decontaminate(cell, (255, 255, 255))
            part, (x, y) = crop(cell, pad=3)
            cy, cx = ndi.center_of_mass(part[..., 3].astype(float))
            fn = f"petal_{r * 4 + c + 1:02d}.png"
            save(part, env / "Sakura" / "Petals" / fn)
            petals.append(part)
            pm.append({"file": fn, "size": [part.shape[1], part.shape[0]],
                       "pivot": [round(cx / part.shape[1], 3), round(cy / part.shape[0], 3)]})
    m["petals"] = pm
    checker_preview(petals, DIAG / "15_petals.png", cell=150)
    META["environment"] = m


def sakura_layer(ref, aligned):
    # Используем альфа-канал отделённого слоя как точную маску (без расширения на облачное небо),
    # а RGB берём напрямую из эталона menu_landscape.png, чтобы сохранить оригинальную детализацию.
    src_nb = np.asarray(Image.open(SRC / "sakura_branches_nb.png").convert("RGBA").resize(CANVAS, Image.LANCZOS))
    warp = np.array(META["background_registration"]["restored"]["affine_to_reference"], np.float32)
    al_nb = cv2.warpAffine(src_nb, warp, CANVAS, flags=cv2.INTER_LANCZOS4 | cv2.WARP_INVERSE_MAP,
                           borderMode=cv2.BORDER_CONSTANT, borderValue=(0, 0, 0, 0))
    prior = al_nb[..., 3].astype(np.float32) / 255.0

    # Мягкий сдвиг порога только на самом краю (без расширения в небо и без ступеньки).
    alpha = np.clip((prior - 0.12) / 0.72, 0.0, 1.0)

    # Убираем одиночные шумовые островки.
    lab, n = ndi.label(alpha > 0.04)
    if n:
        areas = ndi.sum(np.ones_like(lab), lab, range(1, n + 1))
        good = np.isin(lab, np.where(areas >= 12)[0] + 1)
        alpha[~good] = 0.0

    # Деликатная замена полупрозрачного краевого RGB на цвет из эталона с лёгким приглушением ореола.
    ref_rgb = ref[..., :3].astype(np.float32)
    nb_rgb = al_nb[..., :3].astype(np.float32)
    core = alpha >= 0.65
    out_rgb = nb_rgb.copy()
    out_rgb[core] = ref_rgb[core]
    # В узкой переходной полосе плавно смешиваем оригинальный RGB эталона и очищенный край.
    trans = (alpha > 0.0) & ~core
    t_w = np.clip(alpha[trans] / 0.65, 0.0, 1.0)[..., None]
    out_rgb[trans] = nb_rgb[trans] * (1.0 - t_w) + ref_rgb[trans] * t_w

    al = np.zeros((CANVAS[1], CANVAS[0], 4), np.uint8)
    al[..., :3] = np.clip(out_rgb, 0, 255).astype(np.uint8)
    al[..., 3] = np.clip(alpha * 255.0, 0, 255).astype(np.uint8)

    part, (x, y) = crop(al, pad=2)
    save(part, OUT / "Environment" / "Sakura" / "branches_foreground.png")
    META["sakura_branches"] = {
        "file": "branches_foreground.png",
        "offset_px": [x, y],
        "size_px": [part.shape[1], part.shape[0]],
        "offset_normalized": [round(x / CANVAS[0], 5), round(y / CANVAS[1], 5)],
        "trunk_anchor_px": [0, 140],
        "source": "extracted_from_reference_landscape",
        "note": "Ствол у левого края (x<120) остаётся неподвижным; деформация — ветви, см. Masks/branch_deform.png"
    }

    comp = aligned["restored"].astype(np.float32)
    a = al[..., 3:4] / 255.0
    comp[..., :3] = comp[..., :3] * (1.0 - a) + al[..., :3] * a
    # Сравнение 2x кропа оригинала и выделенной сакуры поверх восстановленного фона.
    cw, ch = 960, 260
    ref_crop = ref[:ch, :cw, :3]
    comp_crop = comp[:ch, :cw, :3].astype(np.uint8)
    pair = np.concatenate([ref_crop, comp_crop], axis=0)
    Image.fromarray(pair).resize((cw * 2, ch * 4), Image.NEAREST).save(
        DIAG / "sakura_ref_vs_extracted_zoom.png")
    Image.fromarray(np.concatenate([ref[:, :, :3], comp[..., :3].astype(np.uint8)], 1)).resize((1672, 470)).save(
        DIAG / "04_branches_over_restored_vs_reference.png")
    checker_preview([part], DIAG / "16_branches.png", cell=500)
    return al


# ---------------------------------------------------------------- маски
def masks(ref, branches):
    md = OUT / "Masks"
    rgb = ref[..., :3]
    hsv = cv2.cvtColor(rgb, cv2.COLOR_RGB2HSV).astype(np.int32)
    Hh, S, V = hsv[..., 0], hsv[..., 1], hsv[..., 2]
    h, w = CANVAS[1], CANVAS[0]
    yy, xx = np.mgrid[:h, :w]
    out = {}
    branch = branches[..., 3] > 40

    # --- небо: линия горизонта как оптимальный путь (динамическое программирование) по столбцам.
    # Для каждого столбца стоимость границы y = «не-небо» выше y + «небо» ниже y;
    # вероятность неба — по цветовой модели, обученной на заведомом небе и заведомых горах/постройках.
    labc = cv2.cvtColor(cv2.GaussianBlur(rgb, (0, 0), 2), cv2.COLOR_RGB2LAB).astype(np.float32)
    def gauss(sel):
        s = labc[sel]; mu = s.mean(0); cov = np.cov(s.T) + np.eye(3) * 4
        d = labc - mu
        return np.einsum("...i,ij,...j->...", d, np.linalg.inv(cov), d)
    sure_sky = (yy < 250) & (xx > 640) & (xx < 1260) & ~ndi.binary_dilation(branch, iterations=8)
    sure_sky |= (yy > 250) & (yy < 292) & (xx > 1060) & (xx < 1185)
    # Попиксельно-точная сегментация крыши и пагоды (GrabCut в локальных ROI) вместо грубых полигонов.
    # Защищаем весь конус Фудзи (включая светлый снежный правый склон).
    fuji_poly = np.array([
        [520, 415], [645, 360], [720, 355], [820, 315], [900, 272],
        [960, 276], [1035, 326], [1120, 368], [1205, 392], [1205, 540], [520, 540]
    ], np.int32)
    fuji_mask = np.zeros((h, w), np.uint8)
    cv2.fillPoly(fuji_mask, [fuji_poly], 1)

    # Локальный GrabCut для крыши (x: 1255..1672, y: 0..310)
    roof_mask = np.zeros((h, w), np.uint8)
    rx0, ry0, rx1, ry1 = 1255, 0, w, 310
    r_rgb = np.ascontiguousarray(rgb[ry0:ry1, rx0:rx1, ::-1])
    r_hsv = hsv[ry0:ry1, rx0:rx1]
    r_gc = np.full((ry1 - ry0, rx1 - rx0), cv2.GC_PR_BGD, np.uint8)
    # Заведомо тёмные/тёпло-коричневые пиксели черепицы и балок
    r_dark = (r_hsv[..., 2] < 105) | ((r_hsv[..., 2] < 145) & (r_hsv[..., 1] < 85))
    r_gc[r_dark] = cv2.GC_PR_FGD
    r_gc[(r_hsv[..., 2] < 65)] = cv2.GC_FGD
    # Всё, что правее x=1600 и ниже y=120 — гарантированно здание
    ry, rx = np.mgrid[ry0:ry1, rx0:rx1]
    r_gc[(rx > 1605) & (ry > 100)] = cv2.GC_FGD
    # Явное закатное небо слева и сверху от крыши
    r_sky_seed = ((rx < 1340) & (ry < 110)) | ((rx < 1265) & (ry < 220)) | ((rx < 1410) & (ry < 52))
    r_sky_seed |= ((r_hsv[..., 2] > 180) & (r_hsv[..., 0] >= 100) & (r_hsv[..., 0] <= 170) & (rx < 1520) & (ry < 150))
    r_gc[r_sky_seed] = cv2.GC_BGD
    # Всё, что левее конька и выше карниза — преимущественно небо, если не тёмное
    r_gc[(rx < 1295) & (ry < 180) & (r_hsv[..., 2] > 125)] = cv2.GC_BGD
    bgm, fgm = np.zeros((1, 65), np.float64), np.zeros((1, 65), np.float64)
    cv2.grabCut(r_rgb, r_gc, None, bgm, fgm, 5, cv2.GC_INIT_WITH_MASK)
    r_fg = np.isin(r_gc, (cv2.GC_FGD, cv2.GC_PR_FGD)).astype(np.uint8)
    r_fg = ndi.binary_closing(r_fg, iterations=1).astype(np.uint8)
    r_fg = ndi.binary_fill_holes(r_fg).astype(np.uint8)
    # Отсекаем мелкие шумовые островки в небе
    rlab, rn = ndi.label(r_fg)
    if rn:
        rareas = ndi.sum(np.ones_like(rlab), rlab, range(1, rn + 1))
        r_fg = (rlab == (np.argmax(rareas) + 1)).astype(np.uint8)
    roof_mask[ry0:ry1, rx0:rx1] = r_fg
    # Вместо прямоугольника вокруг фонаря выделяем его точный силуэт (светящаяся бумага + тёмный каркас + подвес).
    roof_mask[310:540, 1598:w] = 1
    l_body = np.zeros((h, w), bool); l_body[298:384, 1524:1581] = True
    l_cap = np.zeros((h, w), bool); l_cap[282:304, 1522:1582] = True
    l_rod = np.zeros((h, w), bool); l_rod[218:292, 1548:1556] = True
    l_paper = l_body & (V > 170)
    l_frame = (l_body & (V < 145)) | (l_cap & (V < 105)) | (l_rod & (V < 95))
    lantern_silhouette = ndi.binary_fill_holes(ndi.binary_closing(l_paper | l_frame, iterations=1))
    # Оставляем только связную компоненту самого фонаря (без соседнего неба).
    llab, ln = ndi.label(lantern_silhouette)
    if ln:
        cl = int(llab[340, 1552])
        if cl > 0:
            lantern_silhouette = (llab == cl)
        roof_mask[lantern_silhouette] = 1

    # Локальный GrabCut для правой пагоды (x: 1185..1268, y: 268..410)
    pagoda_mask = np.zeros((h, w), np.uint8)
    px0, py0, px1, py1 = 1185, 268, 1268, 410
    p_rgb = np.ascontiguousarray(rgb[py0:py1, px0:px1, ::-1])
    p_hsv = hsv[py0:py1, px0:px1]
    p_gc = np.full((py1 - py0, px1 - px0), cv2.GC_PR_BGD, np.uint8)
    p_gc[p_hsv[..., 2] < 120] = cv2.GC_PR_FGD
    p_gc[p_hsv[..., 2] < 75] = cv2.GC_FGD
    p_gc[(p_hsv[..., 2] > 185) & (p_hsv[..., 1] < 110)] = cv2.GC_BGD
    # Верхние углы ROI — точно небо
    p_gc[:25, :20] = cv2.GC_BGD
    p_gc[:25, -20:] = cv2.GC_BGD
    bgm2, fgm2 = np.zeros((1, 65), np.float64), np.zeros((1, 65), np.float64)
    cv2.grabCut(p_rgb, p_gc, None, bgm2, fgm2, 5, cv2.GC_INIT_WITH_MASK)
    p_fg = np.isin(p_gc, (cv2.GC_FGD, cv2.GC_PR_FGD)).astype(np.uint8)
    # Убираем светлые карманы закатного неба под карнизами пагоды до заполнения внутренних окон.
    p_rgb_orig = rgb[py0:py1, px0:px1]
    p_sky_pocket = (p_hsv[..., 2] > 155) & (p_rgb_orig[..., 0] > 190)
    p_fg[p_sky_pocket] = 0
    p_fg = ndi.binary_fill_holes(p_fg).astype(np.uint8)
    plab, pn = ndi.label(p_fg)
    if pn:
        pareas = ndi.sum(np.ones_like(plab), plab, range(1, pn + 1))
        p_fg = (plab == (np.argmax(pareas) + 1)).astype(np.uint8)
    pagoda_mask[py0:py1, px0:px1] = p_fg

    # Ищем горизонт гор/пагоды/дальнего храма, ИГНОРИРУЯ нависающую крышу (в зоне крыши заполняем
    # sky_full ниже карниза по реальным тёпло-розовым/лавандовым пикселям неба под крышей).
    sure_ground_horizon = ((yy > 300) & (yy < 420) & (xx > 800) & (xx < 980)) \
        | ((yy > 440) & (yy < 520) & (xx > 560) & (xx < 1250)) \
        | ((fuji_mask == 1) & (yy < 410)) \
        | (pagoda_mask == 1) \
        | ((xx > 1340) & (xx < 1540) & (yy > 325) & (yy < 420))  # дальний храм и деревья под карнизом
    ds, dg = gauss(sure_sky), gauss(sure_ground_horizon)
    p_sky = 1 / (1 + np.exp(np.clip((ds - dg) / 4, -30, 30)))
    p_sky[fuji_mask == 1] = 0.0
    p_sky[pagoda_mask == 1] = 0.0
    # Небо под карнизом крыши (x=1255..1596, y=190..335) — светлое розово-оранжевое закатное небо
    under_eave_sky = (xx >= 1255) & (xx <= 1596) & (yy >= 190) & (yy <= 335) & (V > 170) & (roof_mask == 0)
    p_sky[under_eave_sky] = np.maximum(p_sky[under_eave_sky], 0.92)
    # В самой маске нависающей крыши делаем p_sky нейтральным (0.5), чтобы DP-линия не дёргалась вверх на крышу
    p_sky[(roof_mask == 1) & (yy < 310) & (xx < 1590)] = 0.5
    YMAX = 540
    # Начинаем далеко слева (x0s = 360), чтобы на границе бумаги васи не было ступеньки x=470
    x0s = 360
    cols = range(x0s, w)
    P = p_sky[:YMAX, x0s:]
    above = np.vstack([np.zeros((1, P.shape[1])), np.cumsum(1 - P, 0)])      # не-небо выше границы
    below = np.vstack([np.cumsum(P[::-1], 0)[::-1], np.zeros((1, P.shape[1]))])  # небо ниже границы
    cost = above + below  # (YMAX+1, ncols)
    J, pen = 30, 0.6
    acc = cost[:, 0].copy(); back = np.zeros(cost.shape, np.int32)
    ys_idx = np.arange(YMAX + 1)
    for c in range(1, cost.shape[1]):
        best = np.full(YMAX + 1, np.inf); arg = np.zeros(YMAX + 1, np.int32)
        for dy in range(-J, J + 1):
            src_ = np.clip(ys_idx + dy, 0, YMAX)
            v = acc[src_] + pen * abs(dy)
            m = v < best
            best[m] = v[m]; arg[m] = src_[m]
        acc = best + cost[:, c]; back[:, c] = arg
    sky_line = np.zeros(cost.shape[1], np.int32); sky_line[-1] = int(np.argmin(acc))
    for c in range(cost.shape[1] - 1, 0, -1):
        sky_line[c - 1] = back[sky_line[c], c]
    sky = np.zeros((h, w), bool)
    for i, x in enumerate(cols):
        sky[:sky_line[i], x] = True
    # Добавляем свободное небо под карнизом крыши (до самой границы крыши, без вертикальной ступеньки)
    sky |= under_eave_sky
    # Гарантированно вычитаем только точные попиксельные маски архитектуры (без искусственного среза x=1565!)
    sky &= ~branch
    sky &= (roof_mask == 0)
    sky &= (pagoda_mask == 0)
    META["skyline_px"] = {"x_start": x0s, "y_every_8px": sky_line[::8].tolist()}
    # sky.png — маска восстановления безоблачного неба с широким smoothstep 460..740
    paper_fade_sky = np.clip((xx - 460) / 280.0, 0, 1)
    paper_fade_sky = paper_fade_sky * paper_fade_sky * (3.0 - 2.0 * paper_fade_sky)
    sky_soft = cv2.GaussianBlur(sky.astype(np.float32), (0, 0), 1.0) * paper_fade_sky
    sky_soft[roof_mask == 1] = 0.0
    sky_soft[pagoda_mask == 1] = 0.0
    out["sky"] = sky_soft
    # clouds_visibility.png — отдельная маска видимости движущихся облаков:
    # точная геометрия крыши и пагоды БЕЗ избыточной 2px-каймы вокруг ярусов пагоды.
    cloud_left_fade = np.clip((xx - 620) / 320.0, 0, 1)
    cloud_left_fade = cloud_left_fade * cloud_left_fade * (3.0 - 2.0 * cloud_left_fade)
    cloud_vis = cv2.GaussianBlur(sky.astype(np.float32), (0, 0), 0.8) * cloud_left_fade
    cloud_vis[roof_mask == 1] = 0.0
    cloud_vis[pagoda_mask == 1] = 0.0
    out["clouds_visibility"] = cloud_vis
    # --- перекрытия неба: горы и архитектура в пределах небесной зоны
    sky_zone = (yy < 520) & (xx > 470)
    occ = sky_zone & ~sky & ~branch
    occ &= ndi.binary_dilation(sky, iterations=25)  # только вдоль силуэта, не вся нижняя часть
    out["sky_occluders"] = cv2.GaussianBlur(occ.astype(np.float32), (0, 0), 1.0)

    # --- водопады: светлые малонасыщенные пиксели с выраженной вертикальной штриховкой;
    # гладкая водяная дымка у подножия штриховки не имеет и в маску не попадает
    gray = cv2.cvtColor(rgb, cv2.COLOR_RGB2GRAY).astype(np.float32)
    gx = np.abs(cv2.Sobel(gray, cv2.CV_32F, 1, 0, ksize=3))
    gy = np.abs(cv2.Sobel(gray, cv2.CV_32F, 0, 1, ksize=3))
    streak = cv2.GaussianBlur(gx, (0, 0), 2.5) / (cv2.GaussianBlur(gy, (0, 0), 2.5) + 4)
    energy = cv2.GaussianBlur(gx, (0, 0), 2.5)
    water_like = (S < 72) & (V > 160) & (streak > 1.2) & (energy > 8.5)
    cascades = {
        "waterfall_1_upper_center": ((1112, 492), (1222, 598)),
        "waterfall_2_upper_right": ((1312, 480), (1462, 608)),
        "waterfall_3_lower_right": ((1228, 618), (1314, 696)),
        "waterfall_4_lower_center": ((1050, 618), (1114, 690)),
        "waterfall_5_lower_cascade": ((968, 664), (1080, 724)),
        "waterfall_6_lower_left": ((904, 662), (968, 724)),
    }
    flow = {}
    for k, ((x0, y0), (x1, y1)) in cascades.items():
        box = np.zeros((h, w), bool); box[y0:y1, x0:x1] = True
        m = water_like & box & ~branch
        m = ndi.binary_opening(m, iterations=1)
        m = ndi.binary_closing(m, iterations=3)
        m = ndi.binary_fill_holes(m)
        lab, n = ndi.label(m)
        if n:
            areas = ndi.sum(np.ones_like(lab), lab, range(1, n + 1))
            m = np.isin(lab, np.where(areas >= max(40, areas.max() * 0.08))[0] + 1)
        out[k] = cv2.GaussianBlur(m.astype(np.float32), (0, 0), 0.8)
        # направление течения: линия через центры строк -> наклон и кривизна (квадратичная аппроксимация)
        rows = [(y, np.nonzero(m[y])[0].mean()) for y in range(y0, y1) if m[y].sum() > 2]
        if len(rows) > 6:
            ys_, xs_ = np.array(rows).T
            c2, c1, c0 = np.polyfit(ys_, xs_, 2)
            ytop, ybot = ys_.min(), ys_.max()
            # граница перехода в дымку: не допускаем раннего обрыва в верхней трети каскада
            widths = np.array([m[int(y)].sum() for y in ys_])
            raw_mist_y = int(ys_[np.argmax(widths > np.median(widths) * 1.6)]) if (widths > np.median(widths) * 1.6).any() else int(ybot)
            mist_y = max(raw_mist_y, int(ytop + 0.72 * (ybot - ytop)))
            flow[k] = {"bbox": [x0, y0, x1 - x0, y1 - y0],
                       "centerline_x_of_y": [round(float(c2), 6), round(float(c1), 4), round(float(c0), 2)],
                       "top": [round(float(np.polyval([c2, c1, c0], ytop)), 1), int(ytop)],
                       "bottom": [round(float(np.polyval([c2, c1, c0], ybot)), 1), int(ybot)],
                       "tilt_deg": round(float(np.degrees(np.arctan(2 * c2 * (ytop + ybot) / 2 + c1))), 1),
                       "curvature": round(float(2 * c2), 5),
                       "mist_transition_y": mist_y}
    # --- озеро: полигон по береговой линии и отражениям, без захвата светлой бумаги васи слева
    lake_poly = np.array([[452, 728], [600, 718], [800, 718], [940, 722], [1080, 726], [1112, 760], [1100, 800],
                          [1060, 818], [985, 812], [955, 840], [975, 870], [940, 878], [880, 840], [760, 832],
                          [640, 826], [560, 815], [492, 792], [456, 760]], np.int32)
    lake = np.zeros((h, w), np.uint8); cv2.fillPoly(lake, [lake_poly], 1)
    # отсекаем тёмные камни в воде и тёплые кремовые пиксели бумаги васи
    paper_like = (rgb[..., 0].astype(np.int32) > 210) & (rgb[..., 1].astype(np.int32) > 190) & (rgb[..., 2].astype(np.int32) > 155) & (S < 75) & (xx < 640)
    lake = lake.astype(bool) & ~((S > 40) & (V < 95)) & ~paper_like
    lake = ndi.binary_opening(lake, iterations=1)
    lake_fade = np.clip((xx - 452) / 90.0, 0, 1)
    out["lake"] = cv2.GaussianBlur(lake.astype(np.float32), (0, 0), 1.5) * lake_fade
    # --- фонарь: ВСЯ светящаяся бумажная поверхность (БЕЗ дырки в белом центре пламени!)
    lbox = np.zeros((h, w), bool); lbox[296:388, 1516:1588] = True
    glow = lbox & (V > 175)
    glow = ndi.binary_closing(glow, iterations=2)
    glow = ndi.binary_fill_holes(glow)
    out["lantern_glow"] = cv2.GaussianBlur(glow.astype(np.float32), (0, 0), 1.2)
    # --- освещённая фонарём архитектура: тёплые поверхности, затухание от фонаря
    cx, cy = 1552, 340
    dist = np.hypot(xx - cx, (yy - cy) * 1.1)
    fall = np.clip(1 - dist / 260, 0, 1) ** 1.5
    arch = (xx > 1280) & (yy > 170) & (yy < 720) & (Hh < 30) & (S > 60) & ~glow
    lit = fall * arch * np.clip((V - 90) / 120.0, 0, 1)
    out["lantern_lit_architecture"] = cv2.GaussianBlur(lit.astype(np.float32), (0, 0), 3)
    # --- точная маска локального восстановления фона строго под ветвями (не трогает бумагу под логотипом)
    br_tight = ndi.binary_dilation(branches[..., 3] > 12, iterations=4).astype(np.float32)
    out["branch_composite_mask"] = cv2.GaussianBlur(br_tight, (0, 0), 2.2)
    # --- деформация ветвей: вес растёт от ствола к концам ветвей
    bmask = ndi.binary_dilation(branch, iterations=6)
    trunk_d = np.hypot(xx - 0, yy - 140)
    weight = np.clip((trunk_d - 160) / 600, 0, 1) * bmask
    out["branch_deform"] = cv2.GaussianBlur(weight.astype(np.float32), (0, 0), 4)
    # --- горная дымка: светлые малонасыщенные области средней части (без водопадов, неба и резкой левой границы)
    falls = sum(out[k] for k in cascades) > 0.1
    mist = (S < 60) & (V > 165) & (yy > 360) & (yy < 720) & (xx > 440) & (xx < 1300) & ~sky & ~falls & ~lake
    mist = ndi.binary_opening(mist, iterations=2)
    mist_left_fade = np.clip((xx - 440) / 180.0, 0, 1)
    mist_right_fade = np.clip((1300 - xx) / 120.0, 0, 1)
    mist_fade = mist_left_fade * mist_right_fade
    zones = {"mist_far_ridges": (360, 470), "mist_mid_valley": (470, 600), "mist_waterfall_base": (600, 720)}
    for k, (a0, a1) in zones.items():
        mm = mist & (yy >= a0) & (yy < a1)
        out[k] = cv2.GaussianBlur(mm.astype(np.float32), (0, 0), 7) * mist_fade

    colors = {"sky": (80, 160, 255), "sky_occluders": (255, 80, 40), "lake": (40, 220, 255),
              "lantern_glow": (255, 255, 0), "lantern_lit_architecture": (255, 140, 0), "branch_deform": (255, 0, 200),
              "mist_far_ridges": (180, 255, 180), "mist_mid_valley": (120, 255, 120), "mist_waterfall_base": (40, 200, 40)}
    pal = [(0, 255, 255), (255, 0, 0), (0, 255, 0), (255, 255, 0), (255, 0, 255), (255, 160, 40)]
    for i, k in enumerate(cascades):
        colors[k] = pal[i]
    for k, v in out.items():
        target_dir = (DIAG / "masks") if k == "sky_occluders" else md
        target_dir.mkdir(parents=True, exist_ok=True)
        save((np.clip(v, 0, 1) * 255).astype(np.uint8), target_dir / f"{k}.png")
    META["masks"] = {k: f"{k}.png" for k in out if k != "sky_occluders"}
    META["waterfall_flow"] = flow

    def overlay(keys, fn, alpha=0.55):
        base = rgb.astype(np.float32) * 0.6
        for k in keys:
            a = np.clip(out[k], 0, 1)[..., None] * alpha
            base = base * (1 - a) + np.array(colors[k], np.float32) * a
        im = Image.fromarray(base.astype(np.uint8))
        return im

    overlay(["sky", "sky_occluders"], None).save(DIAG / "20_mask_sky.png")
    # Диагностика разделения sky.png vs clouds_visibility.png и жёсткой защиты крыши
    cv_img = rgb.astype(np.float32) * 0.62
    a_cv = np.clip(out["clouds_visibility"], 0, 1)[..., None] * 0.58
    cv_img = cv_img * (1 - a_cv) + np.array([70, 200, 255], np.float32) * a_cv
    a_rf = ((roof_mask == 1) | (pagoda_mask == 1)).astype(np.float32)[..., None] * 0.45
    cv_img = cv_img * (1 - a_rf) + np.array([255, 60, 60], np.float32) * a_rf
    Image.fromarray(cv_img.astype(np.uint8)).save(DIAG / "25_mask_clouds_vs_roof.png")
    Image.fromarray(cv_img.astype(np.uint8)).crop((1150, 0, w, 430)).resize(((w - 1150) * 2, 860), Image.NEAREST).save(
        DIAG / "25_mask_clouds_vs_roof_zoom.png")
    im = overlay(list(cascades) + ["lake"], None)
    d = cv2.cvtColor(np.asarray(im), cv2.COLOR_RGB2BGR)
    for k, f in flow.items():
        c2, c1, c0 = f["centerline_x_of_y"]
        pts = np.array([[np.polyval([c2, c1, c0], y), y] for y in range(f["top"][1], f["bottom"][1])], np.int32)
        if len(pts) >= 2:
            cv2.polylines(d, [pts], False, (255, 255, 255), 1)
            cv2.arrowedLine(d, tuple(pts[max(0, len(pts) - 8)]), tuple(pts[-1]), (255, 255, 255), 1, tipLength=0.6)
        cv2.line(d, (f["bbox"][0], f["mist_transition_y"]), (f["bbox"][0] + f["bbox"][2], f["mist_transition_y"]), (0, 0, 255), 1)
    Image.fromarray(cv2.cvtColor(d, cv2.COLOR_BGR2RGB)).save(DIAG / "21_mask_waterfalls_lake.png")
    overlay(["lantern_glow", "lantern_lit_architecture", "branch_deform"], None).save(DIAG / "22_mask_lantern_branches.png")
    overlay(list(zones), None).save(DIAG / "23_mask_mist.png")
    # крупные фрагменты водопадов для проверки
    big = overlay(list(cascades), None, 0.45).crop((900, 460, 1480, 740)).resize((1160, 560), Image.NEAREST)
    big.save(DIAG / "24_mask_waterfalls_zoom.png")


# ---------------------------------------------------------------- интерфейс
def interface():
    ui = OUT / "Interface"
    logo = clean_alpha(load("logo_source.png"), min_area=60)
    logo, _ = crop(ink_recolor(logo), pad=8)
    logo = resize(logo, 1600)
    save(logo, ui / "Logo" / "yomi_lite_logo.png")
    brush = clean_alpha(load("hover_brush_source.png"), min_area=60)
    brush, _ = crop(ink_recolor(brush), pad=6)
    brush = resize(brush, 1400)
    save(brush, ui / "Brushes" / "hover_stroke.png")
    checker_preview([logo, brush], DIAG / "30_logo_brush.png", cell=420)

    src = clean_alpha(load("labels_sheet.png"), min_area=30)
    a = src[..., 3]
    # строки по плотной части (основному телу букв), затем компоненты распределяются по ближайшей строке
    prof = (a > 128).sum(1).astype(float)
    sm = np.convolve(prof, np.ones(9) / 9, "same")
    core = sm > sm.max() * 0.22
    lines = []
    lab1, n1 = ndi.label(core)
    for i in range(1, n1 + 1):
        ys = np.nonzero(lab1 == i)[0]
        if len(ys) > 15:
            lines.append((ys.min(), ys.max()))
    print("label cores", lines)
    assert len(lines) == 7, lines
    lab, n = ndi.label(a > 10, structure=np.ones((3, 3)))
    coms = ndi.center_of_mass(np.ones_like(a), lab, range(1, n + 1))
    names = ["local_match", "host_match", "join_match", "training", "how_to_play", "settings", "exit"]
    parts, info = [], []
    centers = np.array([(l0 + l1) / 2 for l0, l1 in lines])
    assign = np.array([np.argmin(np.abs(centers - c[0])) for c in coms])
    for i in range(7):
        m = np.isin(lab, np.where(assign == i)[0] + 1)
        m = ndi.binary_dilation(m, iterations=1)
        p = src.copy(); p[~m] = 0
        p, (x, y) = crop(ink_recolor(p), pad=4)
        l0, l1 = lines[i]
        # «высота тела» строчных: ядро проекции внутри собственной строки
        pp = (p[..., 3] > 128).sum(1).astype(float)
        pps = np.convolve(pp, np.ones(7) / 7, "same")
        body = np.nonzero(pps > pps.max() * 0.45)[0]
        xh = body.max() - body.min()
        base = body.max()
        info.append(dict(img=p, xh=xh, base=base))
    target = float(np.median([d["xh"] for d in info]))
    asc = max((d["base"]) * target / d["xh"] for d in info)
    desc = max((d["img"].shape[0] - d["base"]) * target / d["xh"] for d in info)
    H = int(np.ceil(asc + desc)) + 4
    base_y = int(np.ceil(asc)) + 2
    lm = []
    for i, d in enumerate(info):
        s = target / d["xh"]
        im = d["img"]
        nw, nh = round(im.shape[1] * s), round(im.shape[0] * s)
        im = np.asarray(Image.fromarray(im).resize((nw, nh), Image.LANCZOS))
        canvas = np.zeros((H, nw, 4), np.uint8)
        top = base_y - round(d["base"] * s)
        canvas[top:top + nh] = im[:H - top]
        fn = f"label_{i + 1}_{names[i]}.png"
        save(canvas, ui / "Labels" / fn)
        parts.append(canvas)
        lm.append({"file": fn, "width": nw, "height": H, "scale_applied": round(s, 4)})
    META["labels"] = {"common_height": H, "baseline_y": base_y, "x_height": round(target, 1), "items": lm}
    # проверка базовой линии: все надписи на одном холсте с линиями
    W = max(p.shape[1] for p in parts)
    sheet = np.full((H * 7, W, 4), (236, 224, 200, 255), np.uint8)
    for i, p in enumerate(parts):
        al = p[..., 3:4] / 255
        reg = sheet[i * H:(i + 1) * H, :p.shape[1]]
        reg[..., :3] = (reg[..., :3] * (1 - al) + p[..., :3] * al).astype(np.uint8)
        sheet[i * H + base_y, :, :3] = (200, 40, 40)
        sheet[i * H + base_y - int(target), :, :3] = (40, 120, 200)
    save(sheet, DIAG / "31_labels_baseline.png")
    checker_preview(parts, DIAG / "32_labels.png", cell=360)

    # --- аудит полупрозрачных краёв и фактуры сухой кисти
    audit = {}
    crops = []
    for name, arr in [("logo", logo), ("hover_stroke", brush)] + [(lm[i]["file"], parts[i]) for i in range(len(parts))]:
        al = arr[..., 3]
        nz = int((al > 0).sum())
        semi = int(((al > 0) & (al < 255)).sum())
        soft = int(((al >= 16) & (al <= 239)).sum())
        audit[name] = {
            "nonzero_px": nz,
            "semi_transparent_pct": round(100.0 * semi / max(nz, 1), 2),
            "mid_alpha_16_239_pct": round(100.0 * soft / max(nz, 1), 2),
        }
        # крупный фрагмент левого края мазка для визуальной проверки сухой кисти
        ys, xs = np.nonzero(al > 20)
        cx, cy = int(xs.min()), int(ys.mean())
        y0, y1 = max(0, cy - 45), min(arr.shape[0], cy + 45)
        x0, x1 = max(0, cx - 10), min(arr.shape[1], cx + 170)
        tile = np.full((90, 180, 3), (236, 224, 200), np.uint8)
        sub = arr[y0:y1, x0:x1]
        a_ = sub[..., 3:4] / 255.0
        tile[:sub.shape[0], :sub.shape[1]] = (
            tile[:sub.shape[0], :sub.shape[1]] * (1 - a_) + sub[..., :3] * a_
        ).astype(np.uint8)
        crops.append(np.asarray(Image.fromarray(tile).resize((360, 180), Image.NEAREST)))
    META["calligraphy_alpha_audit"] = audit
    sheet_a = np.concatenate(crops[:5], 0)
    sheet_b = np.concatenate(crops[5:] + [np.full_like(crops[0], 236)] * (5 - len(crops[5:])), 0)
    save(np.concatenate([sheet_a, sheet_b], 1), DIAG / "33_calligraphy_alpha_audit.png")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Подготовка ресурсов главного меню YOMI-Lite.")
    parser.add_argument("--source-dir", type=Path, default=SRC, help="Каталог с исходными изображениями.")
    parser.add_argument("--output-dir", type=Path, default=OUT, help="Каталог для игровых ресурсов.")
    parser.add_argument("--diagnostics-dir", type=Path, default=DIAG, help="Каталог для диагностических изображений.")
    args = parser.parse_args()
    SRC = args.source_dir.resolve()
    OUT = args.output_dir.resolve()
    DIAG = args.diagnostics_dir.resolve()

    DIAG.mkdir(parents=True, exist_ok=True)
    ref, aligned = backgrounds()
    environment()
    br = sakura_layer(ref, aligned)
    masks(ref, br)
    interface()
    (OUT / "Environment").mkdir(parents=True, exist_ok=True)
    (OUT / "mainmenu_layout.json").write_text(json.dumps(META, ensure_ascii=False, indent=1, default=lambda o: o.item() if hasattr(o, "item") else str(o)), encoding="utf-8")
    print("done")
