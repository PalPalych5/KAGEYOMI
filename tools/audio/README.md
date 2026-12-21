# Подготовка аудиоресурсов KAGEYOMI

Воспроизводимый пайплайн подготовки runtime-аудио `src/Kageyomi.App/Assets/Audio/`
из исходных записей и музыки, распространяемых под CC0 1.0 Universal.

## Запуск

Требуется [uv](https://docs.astral.sh/uv/) (Python 3.12 и зависимости из PEP 723-заголовка
скрипта: `numpy==2.5.5`, `scipy==1.18.1`, `soundfile==0.14.0`).

```powershell
# Подготовить WAV-ресурсы и манифест (исходники — в отдельном локальном каталоге)
uv run tools/audio/prepare_audio_assets.py `
  --source-dir design-workspace/audio/source `
  --output-dir src/Kageyomi.App/Assets/Audio `
  --manifest tools/audio/audio-assets.manifest.json

# Проверить соответствие файлов манифесту (размеры и SHA-256)
uv run tools/audio/prepare_audio_assets.py --check `
  --source-dir design-workspace/audio/source `
  --output-dir src/Kageyomi.App/Assets/Audio `
  --manifest tools/audio/audio-assets.manifest.json
```

Исходные файлы и локальный каталог `design-workspace/` в репозиторий не входят.
Список исходников, авторов, страниц OpenGameArt, лицензий и внесённых изменений
зафиксирован в `src/Kageyomi.App/Assets/Audio/NOTICE.md` и в манифесте.

## Что делает скрипт

- декодирует исходные OGG/FLAC/MP3/WAV через `soundfile`;
- приводит музыку и окружение к 22 050 Гц, эффекты — к 44 100 Гц PCM 16-bit WAV;
- для циклов применяет equal-power кроссфейд конца в начало (бесшовный повтор);
- выравнивает громкость: музыка RMS −20 dBFS, окружение RMS −26 dBFS,
  эффекты — пик −3 dBFS;
- обрезает тишину у эффектов, добавляет микрофейды от щелчков;
- записывает SHA-256 исходников и runtime-файлов, длительность, формат и параметры
  громкости в `tools/audio/audio-assets.manifest.json`.

## Состав ресурсов

| Назначение | Runtime-файлы |
| --- | --- |
| Музыка меню и боя | `Music/menu_theme.wav`, `Music/battle_theme.wav` |
| Атмосфера меню и боя | `Ambience/menu_garden.wav`, `Ambience/battle_waterfall.wav` |
| Интерфейс | `Ui/ui_click.wav`, `ui_confirm.wav`, `ui_back.wav`, `ui_denied.wav`, `ui_adjust.wav` |
| Боевые эффекты | `Combat/attack_*.wav`, `hit_*.wav`, `block.wav`, `parry.wav`, `clash.wav`, `burst.wav`, `knockdown.wav`, `cancel.wav` |
| Стингеры матча | `Stingers/match_start.wav`, `match_victory.wav`, `match_defeat.wav`, `match_draw.wav` |

Правовая информация: [NOTICE.md](../../src/Kageyomi.App/Assets/Audio/NOTICE.md) и
[CC0-1.0.txt](../../src/Kageyomi.App/Assets/Audio/CC0-1.0.txt).
