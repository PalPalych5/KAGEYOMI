# Аудиоресурсы KAGEYOMI

Все звуковые ресурсы `Assets/Audio/` подготовлены из материалов, опубликованных под
[CC0 1.0 Universal](https://creativecommons.org/publicdomain/zero/1.0/) (полный текст —
[CC0-1.0.txt](CC0-1.0.txt)). CC0 не требует указания авторства, но происхождение каждого
исходного файла зафиксировано ниже и в машинном манифесте
`tools/audio/audio-assets.manifest.json`.

Подготовка выполняется воспроизводимо скриптом `tools/audio/prepare_audio_assets.py`:
ресемплинг в PCM 16-bit WAV (музыка и окружение — 22 050 Гц, эффекты — 44 100 Гц),
моно/стерео-преобразование, нормализация громкости, обрезка тишины и equal-power
кроссфейд для бесшовных циклов. Оригинальные файлы в репозиторий не входят.

## Музыка и атмосфера

| Ресурс | Исходный файл | Автор | Источник | Изменения |
| --- | --- | --- | --- | --- |
| `Music/menu_theme.wav` | `hot_spring_town_1.ogg` | Kistol | [Hot Springs Town](https://opengameart.org/content/hot-springs-town) | 22 050 Гц stereo, RMS −20 dBFS, 2 с кроссфейд цикла |
| `Music/battle_theme.wav` | `qubodup-yd-DarkShrineLoop-OpenGameArt.ogg` | qubodup (ремикс «Shrine» от yd) | [Dark Shrine Loop](https://opengameart.org/content/dark-shrine-loop) | 22 050 Гц stereo, RMS −20 dBFS, 1 с кроссфейд цикла |
| `Ambience/menu_garden.wav` | `birds-isaiah658_0.ogg` | isaiah658 | [Ambient Bird Sounds](https://opengameart.org/content/ambient-bird-sounds) | 22 050 Гц mono, RMS −26 dBFS, 1.5 с кроссфейд цикла |
| `Ambience/battle_waterfall.wav` | `park_ambience_river.wav` | Thimras | [Park ambiences](https://opengameart.org/content/park-ambiences) | Фрагмент 00:30–01:10, 22 050 Гц mono, RMS −26 dBFS, 3 с кроссфейд цикла |

## Эффекты интерфейса

Все пять эффектов взяты из набора **Interface Sounds (1.0)** (Kenney, `kenney.nl`),
[страница OpenGameArt](https://opengameart.org/content/interface-sounds), CC0 1.0.
Исходные OGG декодированы в моно WAV 44 100 Гц, обрезана тишина, применены
микрофейды и нормализация пика −3 dBFS.

| Ресурс | Исходный файл |
| --- | --- |
| `Ui/ui_click.wav` | `Audio/select_001.ogg` |
| `Ui/ui_confirm.wav` | `Audio/confirmation_003.ogg` |
| `Ui/ui_back.wav` | `Audio/back_002.ogg` |
| `Ui/ui_denied.wav` | `Audio/error_004.ogg` |
| `Ui/ui_adjust.wav` | `Audio/toggle_004.ogg` |

## Боевые эффекты и стингеры

Все файлы декодированы в моно WAV 44 100 Гц 16-bit, обрезана тишина, применены
микрофейды и нормализация пика −3 dBFS.

| Ресурс | Исходный файл | Автор | Источник |
| --- | --- | --- | --- |
| `Combat/attack_light.wav` | `swosh-01.flac` | qubodup | [Swish - bamboo stick weapon swhoshes](https://opengameart.org/content/swish-bamboo-stick-weapon-swhoshes) |
| `Combat/attack_heavy.wav` | `swosh-13.flac` | qubodup | [Swish - bamboo stick weapon swhoshes](https://opengameart.org/content/swish-bamboo-stick-weapon-swhoshes) |
| `Combat/attack_super.wav` | `swosh-31.flac` | qubodup | [Swish - bamboo stick weapon swhoshes](https://opengameart.org/content/swish-bamboo-stick-weapon-swhoshes) |
| `Combat/hit_light.wav` | `hit09.mp3.flac` | Independent.nu | [37 hits/punches](https://opengameart.org/content/37-hitspunches) |
| `Combat/hit_heavy.wav` | `hit37.mp3.flac` | Independent.nu | [37 hits/punches](https://opengameart.org/content/37-hitspunches) |
| `Combat/block.wav` | `impact.10.ogg` | StarNinjas | [10 Impact/Shield Blocks](https://opengameart.org/content/10-impactshield-blocks) |
| `Combat/parry.wav` | `sword_clash.5.ogg` | StarNinjas | [20 Sword Sound Effects (Attacks and Clashes)](https://opengameart.org/content/20-sword-sound-effects-attacks-and-clashes) |
| `Combat/clash.wav` | `sword_clash.1.ogg` | StarNinjas | [20 Sword Sound Effects (Attacks and Clashes)](https://opengameart.org/content/20-sword-sound-effects-attacks-and-clashes) |
| `Combat/burst.wav` | `impact.4.ogg` | StarNinjas | [10 Impact/Shield Blocks](https://opengameart.org/content/10-impactshield-blocks) |
| `Combat/knockdown.wav` | `slam_03.ogg` | rubberduck | [100 CC0 SFX](https://opengameart.org/content/100-cc0-sfx) |
| `Combat/cancel.wav` | `swish-9.wav` | artisticdude | [Swishes Sound Pack](https://opengameart.org/content/swishes-sound-pack) |
| `Stingers/match_start.wav` | `gong_01.ogg` | rubberduck | [100 CC0 SFX](https://opengameart.org/content/100-cc0-sfx) |
| `Stingers/match_victory.wav` | `mystery_sting.ogg` | railkill | [Mystery Sting](https://opengameart.org/content/mystery-sting) |
| `Stingers/match_defeat.wav` | `gong_02.ogg` | rubberduck | [100 CC0 SFX](https://opengameart.org/content/100-cc0-sfx) |
| `Stingers/match_draw.wav` | `bell_01.ogg` | rubberduck | [100 CC0 SFX](https://opengameart.org/content/100-cc0-sfx) |

## Примечания

- Исходные страницы OpenGameArt указывают для перечисленных файлов лицензию CC0 1.0;
  для `Dark Shrine Loop` указано, что это лёгкий ремикс композиции «Shrine» пользователя yd
  (исходная работа также распространяется как CC0).
- Скрипт подготовки и манифест с SHA-256 оригиналов и runtime-файлов находятся в
  `tools/audio/`.
