# Подготовка графических ресурсов главного меню KAGEYOMI

Воспроизводимый пайплайн обработки утверждённых художественных материалов направления **Japanese Ink & Washi Minimalism** в игровые ресурсы `src/YomiLite.App/Assets/MainMenu/`.

## Требования

- [uv](https://docs.astral.sh/uv/) (автоматически ставит изолированное окружение Python 3.12+ и зависимости из заголовка скрипта).
- Зависимости PEP 723, объявленные в `prepare_assets.py`:
  - `pillow`
  - `numpy`
  - `opencv-python-headless`
  - `scipy`

## Запуск

Из корня репозитория:

```bash
uv run tools/main-menu/prepare_assets.py \
  --source-dir design-workspace/main-menu/source \
  --output-dir src/YomiLite.App/Assets/MainMenu \
  --diagnostics-dir design-workspace/main-menu/diagnostics
```

Все пути относительны к корню репозитория; при необходимости их можно переопределить любыми директориями через аргументы `--source-dir`, `--output-dir`, `--diagnostics-dir`.

## Единая система координат

Все фоны, слой ветвей сакуры, маски и метаданные в `mainmenu_layout.json` приведены к координатной системе эталонного пейзажа **`1672 × 941`** (нормализованные координаты = `px / размер`).

## Соответствие исходных файлов и выходных ресурсов

Исходные файлы не хранятся в основном репозитории (размещаются локально в `design-workspace/main-menu/source/`):

| Назначение | Выходные файлы в `Assets/MainMenu/` |
|---|---|
| Эталонный пейзаж с облаками и сакурой | `Background/menu_landscape.png` |
| Безоблачный закатный пейзаж | `Background/landscape_cloudless_aligned.png` |
| Восстановленный фон без ветвей и облаков | `Background/landscape_restored_aligned.png` |
| Облачные спрайты | `Environment/Clouds/cloud_01..06_*.png` |
| Зацикленные текстуры струй водопадов | `Environment/Waterfalls/Loops/waterfall_soft_streaks_loop.png`, `waterfall_foam_loop.png`, `waterfall_fine_strands_loop.png` |
| Отдельный слой ветвей сакуры | `Environment/Sakura/branches_foreground.png` |
| Набор лепестков сакуры | `Environment/Sakura/Petals/petal_01..16.png` |
| Каллиграфический логотип (утверждённый `KAGEYOMI-logo.png`) | `Interface/Logo/kageyomi_logo.png` |
| Мазок наведения | `Interface/Brushes/hover_stroke.png` |

Промежуточные листы текстур водопадов и озера, а также диагностические превью сохраняются только в `--diagnostics-dir` и не встраиваются в сборку приложения.

Утверждённый логотип `KAGEYOMI-logo.png` копируется в `Interface/Logo/kageyomi_logo.png` без изменения пикселей: скрипт не перерисовывает, не перекрашивает и не масштабирует его. Старый `yomi_lite_logo.png` при запуске удаляется.

## Маски

Скрипт генерирует рабочие маски в `Assets/MainMenu/Masks/`:
- `sky.png`, `clouds_visibility.png`
- `waterfall_1_upper_center.png` .. `waterfall_6_lower_left.png`
- `lake.png`
- `branch_composite_mask.png`

Диагностические превью, контактные листы, аудит альфа-каналов сухой кисти (`33_calligraphy_alpha_audit.png`) и вспомогательная маска `sky_occluders.png` сохраняются только в `--diagnostics-dir`.
