# Аудиоресурсы KAGEYOMI

Runtime-аудио для `src/Kageyomi.App/Assets/Audio/` делится на две группы.

## Устройство воспроизведения

Вывод Windows использует WinMM, Linux — системную libpulse-simple.so.0. Для проверки с обязательным устройством задайте KAGEYOMI_REQUIRE_AUDIO_DEVICE=1 в окружении Linux и выполните тесты. Подробности см. в [описании вывода и диагностики](../../docs/CROSS_PLATFORM_SUPPORT.md). Используйте физические файлы WAV в рабочей копии. Проверка размера символьной ссылки может вернуть длину пути вместо длины содержимого.

## Две группы ресурсов

- **CC0 1.0 Universal** (20 файлов) — хранятся в Git. Офлайн-инструменты подготовки вынесены из основного репозитория во внешнее рабочее пространство; происхождение и SHA-256 фиксируются в `audio-assets.manifest.json`.
- **Локально подключаемые ресурсы с ограниченной лицензией** (3 файла: `Music/menu_theme.wav`, `Music/battle_theme.wav`, `Stingers/match_victory.wav`) — исходные треки Mahoroba Stock и WAFU Vol.63 **нельзя распространять через публичный репозиторий**. В Git хранятся только утилита `tools/Kageyomi.AudioTool` (.NET 11 / C# 15) и единый манифест `tools/audio/restricted-audio.manifest.json`.

Python и `uv` **не требуются** для сборки, тестирования, CI/CD и публикации игры.

## Получение ограниченных ресурсов (`tools/Kageyomi.AudioTool`)

Утилита `tools/Kageyomi.AudioTool` — автономный консольный проект на .NET 11 (`NLayer` для MP3, `NVorbis` для OGG Vorbis, детерминированный Kaiser-windowed sinc ресемплер на IEEE-754 `double`). Он не зависит от `Kageyomi.App`, `Kageyomi.Rendering` и `Kageyomi.Core`.

```powershell
# Скачать/проверить источники и подготовить локальные WAV
dotnet run --project tools/Kageyomi.AudioTool -c Release

# Проверить только готовые WAV по манифесту (без сети)
dotnet run --project tools/Kageyomi.AudioTool -c Release -- --check

# Пересчитать runtime-метрики и SHA-256 в манифесте (только при намеренном обновлении)
dotnet run --project tools/Kageyomi.AudioTool -c Release -- --write-manifest

# Модульные тесты утилиты
dotnet test tests/Kageyomi.AudioTool.Tests -c Release
```

### Проверки GitHub Actions

При push и pull request в `main` и `develop` обычный CI собирает и тестирует игру без трёх ограниченных WAV на Ubuntu и Windows. Итоговая проверка `Build and Test` требует успеха обеих платформ. CI также проверяет отказ публикации с ошибкой `KGY001`.

Workflow `.github/workflows/strict-audio.yml` доступен для [ручного запуска через GitHub Actions](https://docs.github.com/en/actions/how-tos/manage-workflow-runs/manually-run-a-workflow): выберите **Actions → Strict Audio Verification → Run workflow**. Эта проверка на обеих ОС не обязательна для слияния в `develop`.

Автоматический выпуск через `release.yml` по-прежнему зависит от доступности сторонних музыкальных сайтов. Подготовка и строгая проверка аудио обязательны при каждом выпуске. Если вместо файла пришёл HTML даже при HTTP 200, сайт мог заблокировать автоматическую загрузку. Проверьте источник и повторите запуск позднее.

### Поведение, кэш и проверка целостности

- Исходники кэшируются в `design-workspace/audio/restricted-source/` (`mahoroba_morning_mist.mp3`, `mahoroba_yinyang_confrontation.mp3`, `wafu_vol63_ogg.zip`). При повторном запуске валидный кэш используется без сетевых запросов; повреждённый кэш автоматически перекачивается.
- Загрузка устойчива к временным сбоям: до 3 попыток с экспоненциальной задержкой (1 с, 2 с) при сетевых ошибках, HTTP 408/425/429/5xx, несовпадении `Content-Length`, некорректном MP3/ZIP/OGG или несовпадении SHA-256.
- Для Mahoroba после исчерпания попыток на `downloadUrl` используются официальные прямые URL из `fallbackUrls`. Для itch.io проверяется allowlist доверенных хостов (`*.itch.io`, `*.itch.zone`, `itchio-mirror.<id>.r2.cloudflarestorage.com`).
- Файлы скачиваются во временный `*.<guid>.tmp` и атомарно перемещаются после полной проверки; неудачная попытка не портит существующий кэш. Чувствительные query-параметры в логах скрываются (`?<redacted>`).
- Готовые WAV пишутся в игнорируемые Git пути `src/Kageyomi.App/Assets/Audio/...`. Единым источником эталонных SHA-256 является `tools/audio/restricted-audio.manifest.json` — `Kageyomi.App.csproj` читает ожидаемые хеши напрямую из него при проверке `KGY002` (без дублирования хешей в `.csproj`).
- Обычная сборка (`dotnet build` / запуск из IDE) не запускает `AudioTool` и выдаёт информационное сообщение `KGY001`, если 3 ограниченных файла отсутствуют. Строгая сборка (`-p:RequireRestrictedAudio=true`) и **любая** публикация (`dotnet publish`) завершаются ошибкой `KGY001` (отсутствие файлов) или `KGY002` (несовпадение SHA-256).

## Проверка и подготовка CC0 / собственных аудиоресурсов

Утилита `tools/Kageyomi.AudioTool` полностью заменяет бывший Python-скрипт `prepare_audio_assets.py` и поддерживает декодирование `.wav` (PCM 16/24/32-bit, float32), `.mp3` (`NLayer`) и `.ogg` (`NVorbis`):

```powershell
# Проверить все 20 встроенных CC0 WAV по манифесту (без сети)
dotnet run --project tools/Kageyomi.AudioTool -c Release -- check-cc0

# Подготовить новый звуковой эффект (SFX: моно, 44.1 кГц, peak -3 dBFS, обрезка тишины и фейды)
dotnet run --project tools/Kageyomi.AudioTool -c Release -- prepare `
  --input path/to/source.wav `
  --output src/Kageyomi.App/Assets/Audio/Combat/my_sfx.wav `
  --kind sfx

# Подготовить зацикленный эмбиенс (моно, 22.05 кГц, RMS -28 dBFS, кроссфейд цикла 1.5 с)
dotnet run --project tools/Kageyomi.AudioTool -c Release -- prepare `
  --input path/to/garden.wav `
  --output src/Kageyomi.App/Assets/Audio/Ambience/my_ambience.wav `
  --kind ambience --loop-fade-s 1.5
```

## Лицензии и состав ресурсов

| Назначение | Runtime-файлы | Группа |
| --- | --- | --- |
| Музыка меню и боя | `Music/menu_theme.wav`, `Music/battle_theme.wav` | Mahoroba Stock (локально) |
| Атмосфера меню и боя | `Ambience/menu_garden.wav`, `Ambience/battle_waterfall.wav` | CC0 |
| Интерфейс | `Ui/ui_click.wav`, `ui_confirm.wav`, `ui_back.wav`, `ui_denied.wav` | CC0 |
| Боевые эффекты | `Combat/attack_*.wav`, `hit_*.wav`, `block.wav`, `parry.wav`, `clash.wav`, `burst.wav`, `knockdown.wav`, `cancel.wav` | CC0 |
| Стингеры | `Stingers/match_start.wav`, `match_defeat.wav`, `match_draw.wav` | CC0 |
| Стингер победы | `Stingers/match_victory.wav` | WAFU Sound Works (локально) |

Происхождение и лицензии: [NOTICE.md](../../src/Kageyomi.App/Assets/Audio/NOTICE.md), [THIRD_PARTY_NOTICES.md](../../THIRD_PARTY_NOTICES.md), [CC0-1.0.txt](../../src/Kageyomi.App/Assets/Audio/CC0-1.0.txt).
