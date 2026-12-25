# Аудиоресурсы KAGEYOMI

Скрипты готовят runtime-аудио для `src/Kageyomi.App/Assets/Audio/`.
Используется [uv](https://docs.astral.sh/uv/) (Python 3.12 и зависимости из
PEP 723-заголовков скриптов: `numpy==2.5.5`, `scipy==1.18.1`,
`soundfile==0.14.0`; для `fetch_restricted_audio.py` дополнительно
`imageio-ffmpeg==0.8.2`).

## Две группы ресурсов

- **CC0 1.0 Universal** (20 файлов) — хранятся в Git. Готовятся скриптом
  `prepare_audio_assets.py`; происхождение и SHA-256 фиксируются в
  `audio-assets.manifest.json`.
- **Локально подключаемые ресурсы с ограниченной лицензией** (3 файла:
  `Music/menu_theme.wav`, `Music/battle_theme.wav`, `Stingers/match_victory.wav`) —
  исходные треки Mahoroba Stock и WAFU Vol.63 **нельзя распространять через
  публичный репозиторий**. В Git хранятся только
  `fetch_restricted_audio.py` и `restricted-audio.manifest.json`; скрипт
  скачивает оригиналы с официальных страниц (или берёт из локального кэша),
  проверяет SHA-256 и создаёт WAV в игнорируемых Git путях. Эти файлы
  встраиваются только в готовую сборку игры и не коммитятся.

Загрузка устойчива к временным сбоям внешних серверов: выполняется до трёх
попыток с ограниченным тайм-аутом и увеличивающейся задержкой при сетевых
ошибках, HTTP 408/425/429/5xx, повреждённом ответе или несовпадении SHA-256.
Ответ проверяется по HTTP-статусу, `Content-Length` (если он есть), ожидаемому
размеру и формату; `Content-Type` и `Content-Length` не считаются обязательными,
а окончательным критерием целостности остаётся SHA-256. Загрузка идёт во
временный файл в каталоге кэша и публикуется атомарно только после полной
проверки; неудачная попытка не заменяет ранее сохранённый файл. В диагностике
указываются номер попытки, HTTP-статус, конечный URL без чувствительных
query-параметров, тип содержимого, размер и контрольные суммы — без вывода
содержимого аудиофайлов.

## Подготовка CC0-ресурсов (для сопровождающих)

Оригинальные исходники лежат вне Git в `design-workspace/audio/source/`.
Структура каталогов соответствует полю `source.path` в
`audio-assets.manifest.json` (OpenGameArt-паки распакованы в подкаталоги,
оригиналы Freesound — в `freesound/` под точными именами из манифеста).
Скачивание оригиналов Freesound требует входа в аккаунт Freesound.

```powershell
# Пересобрать WAV и манифест
uv run tools/audio/prepare_audio_assets.py `
  --source-dir design-workspace/audio/source `
  --output-dir src/Kageyomi.App/Assets/Audio `
  --manifest tools/audio/audio-assets.manifest.json

# Проверить соответствие файлов манифесту (байты и SHA-256)
uv run tools/audio/prepare_audio_assets.py --check `
  --source-dir design-workspace/audio/source `
  --output-dir src/Kageyomi.App/Assets/Audio `
  --manifest tools/audio/audio-assets.manifest.json
```

## Получение ограниченных ресурсов (для полного саундтрека и публикации)

Обычная сборка (`dotnet build` / запуск из IDE) работает **без** этих файлов, Python и `uv`: игра запускается с 20 встроенными ресурсами CC0, а MSBuild выводит предупреждение `KGY001`. Для локальной сборки с полным саундтреком, строгой проверки (`-p:RequireRestrictedAudio=true`) и **любой** публикации (`dotnet publish`, в том числе без профиля `win-x64`) эти файлы обязательны.

```powershell
# Скачать/проверить источники и подготовить локальные WAV
uv run tools/audio/fetch_restricted_audio.py

# Проверить только готовые WAV по манифесту (без сети)
uv run tools/audio/fetch_restricted_audio.py --check

# Детерминированные тесты устойчивости загрузки (локальный HTTP-сервер)
python -m unittest discover -s tools/audio -p "test_*.py"
```

- Источники кэшируются в `design-workspace/audio/restricted-source/`
  (`mahoroba_morning_mist.mp3`, `mahoroba_yinyang_confrontation.mp3`,
  `wafu_vol63_ogg.zip`). При отсутствии сети или автоматической загрузки можно
  скачать файлы вручную с официальных страниц и положить туда же под этими
  именами — скрипт проверит SHA-256.
- Готовые WAV записываются в `src/Kageyomi.App/Assets/Audio/...` и исключены в
  `.gitignore`. При обычной сборке `Kageyomi.App` отсутствие этих файлов
  выдаёт предупреждение `KGY001`; при `-p:RequireRestrictedAudio=true` и при
  любой публикации (`PrepareForPublish`) сборка завершается ошибкой `KGY001`.
- OGG-стингер WAFU декодируется через закреплённый `imageio-ffmpeg==0.8.2` в
  f32le, а не через libsndfile: сборки libvorbis в колёсах Windows и Linux
  расходятся в последних битах float-сэмплов, что меняло SHA-256 итогового WAV.
  FFmpeg даёт побайтово одинаковый поток на обеих платформах; дальнейшие
  ресемплинг, обрезка и нормализация остаются прежними.
- В `restricted-audio.manifest.json` для HTTP-источников дополнительно
  закреплены ожидаемые `format` и `bytes`, для архива WAFU — `archiveBytes` и
  `archiveMemberBytes`; это ранняя проверка размера/формата, не заменяющая
  SHA-256.
- Для треков Mahoroba основным источником остаётся официальная ссылка
  WordPress `downloadUrl`. Если она возвращает не аудио (например, HTML
  промежуточной/защитной страницы), после исчерпания попыток скрипт переходит
  на официальные прямые URL медиафайлов из `fallbackUrls` на том же домене
  поставщика. Резервные URL проходят те же проверки размера, формата и
  SHA-256; это не обход авторизации или платных ограничений, а использование
  опубликованных поставщиком файлов, на которые штатно перенаправляет
  WordPress.
- JSON-ответы API itch.io на обоих этапах получения ссылки проверяются как
  объект с обязательным непустым строковым полем `url`, являющимся корректным
  HTTP(S)-адресом на `itch.io`, `itch.zone` или официальном CDN-хосте
  `itchio-mirror.<id>.r2.cloudflarestorage.com`. Некорректные ответы, ошибки
  декомпрессии ZIP (`zlib.error`) и повреждённый локальный кэш приводят к
  повторяемой ошибке загрузки/повторному скачиванию без публикации
  повреждённого файла и без вывода подписанных URL в лог.
- `--write-manifest` пересчитывает runtime-хеши в
  `restricted-audio.manifest.json`; использовать только при намеренном
  обновлении утверждённых версий.
- GitHub Actions (`ci.yml`, `release.yml`) устанавливают Python-зависимости и
  запускают `python tools/audio/fetch_restricted_audio.py` перед сборкой,
  тестами и публикацией.

## Правила подготовки

- Декодирование OGG/FLAC/MP3/AIFF/WAV через `soundfile`;
- музыка — 22 050 Гц stereo PCM 16-bit WAV, RMS −20 dBFS, equal-power кроссфейд
  петли (меню 2 с, бой 1.5 с);
- атмосфера — 22 050 Гц mono, RMS −28 dBFS, кроссфейд петли (меню 1.5 с, бой 3 с);
- эффекты — 44 100 Гц mono, обрезка тишины, микрофейды, пик −3 dBFS;
- отдельные стингеры обрезаются по длительности с плавным затуханием
  (старт 3.0/0.8 с, поражение 5.0/1.2 с, ничья 6.0/1.5 с);
- `ui_adjust.wav` не подготавливается: шаговая настройка и служебная навигация
  не озвучиваются.

## Состав ресурсов

| Назначение | Runtime-файлы | Группа |
| --- | --- | --- |
| Музыка меню и боя | `Music/menu_theme.wav`, `Music/battle_theme.wav` | ограниченная лицензия (локально) |
| Атмосфера меню и боя | `Ambience/menu_garden.wav`, `Ambience/battle_waterfall.wav` | CC0 |
| Интерфейс | `Ui/ui_click.wav`, `ui_confirm.wav`, `ui_back.wav`, `ui_denied.wav` | CC0 |
| Боевые эффекты | `Combat/attack_*.wav`, `hit_*.wav`, `block.wav`, `parry.wav`, `clash.wav`, `burst.wav`, `knockdown.wav`, `cancel.wav` | CC0 |
| Стингеры | `Stingers/match_start.wav`, `match_defeat.wav`, `match_draw.wav` | CC0 |
| Стингер победы | `Stingers/match_victory.wav` | ограниченная лицензия (локально) |

Происхождение и лицензии: [NOTICE.md](../../src/Kageyomi.App/Assets/Audio/NOTICE.md),
[THIRD_PARTY_NOTICES.md](../../THIRD_PARTY_NOTICES.md),
[CC0-1.0.txt](../../src/Kageyomi.App/Assets/Audio/CC0-1.0.txt).
