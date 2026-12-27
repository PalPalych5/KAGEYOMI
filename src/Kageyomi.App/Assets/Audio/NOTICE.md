# Аудиоресурсы KAGEYOMI

Runtime-ресурсы лежат в `src/Kageyomi.App/Assets/Audio/` и подключаются как
AvaloniaResource. Набор разделён на две группы.

1. **CC0 1.0 Universal** — файлы хранятся в репозитории; они подготовлены
   офлайн из оригинальных исходников (внешние скрипты подготовки вынесены из
   основного репозитория), а происхождение, изменения и SHA-256 зафиксированы в
   `tools/audio/audio-assets.manifest.json`. Полный текст лицензии —
   [CC0-1.0.txt](CC0-1.0.txt).
2. **Ресурсы с ограничением распространения исходников** — исходные аудиофайлы
   нельзя публиковать в репозитории, поэтому в Git хранятся только скрипт
   утилита `tools/Kageyomi.AudioTool` и метаданные
   `tools/audio/restricted-audio.manifest.json`. При подготовке релиза утилита получает
   оригиналы с официальных страниц (или из локального кэша), проверяет SHA-256
   и создаёт WAV в игнорируемых Git путях. В готовой сборке игра использует эти
   треки на условиях их лицензий (включая обязательную атрибуцию Mahoroba Stock).

## Музыка и атмосфера

| Ресурс | Исходный файл | Автор | Источник | Лицензия / изменения |
| --- | --- | --- | --- | --- |
| `Music/menu_theme.wav` | `mahoroba_morning_mist.mp3` | 音ノ庵 (OTO NO IORI) / Mahoroba Stock | [杉の朝霧 / Morning mist over cedar trees](https://stock.st-mahoroba.com/en/cedar-morning-mist/) | Бесплатная лицензия Mahoroba Stock (обязательна атрибуция; перераспространение исходных аудиофайлов запрещено). Локальная сборка: 22 050 Гц stereo, RMS −20 dBFS, 2 с кроссфейд цикла. Не в Git. |
| `Music/battle_theme.wav` | `mahoroba_yinyang_confrontation.mp3` | 音ノ庵 (OTO NO IORI) / Mahoroba Stock | [陰陽対峙 / Yin and Yang Confrontation](https://stock.st-mahoroba.com/en/inyo-taiji/) | Бесплатная лицензия Mahoroba Stock (обязательна атрибуция; перераспространение исходных аудиофайлов запрещено). Локальная сборка: 22 050 Гц stereo, RMS −20 dBFS, 1.5 с кроссфейд цикла. Не в Git. |
| `Ambience/menu_garden.wav` | `606960__magnesus__wind-in-a-forest.flac` | Magnesus | [Wind in a forest (Freesound 606960)](https://freesound.org/people/Magnesus/sounds/606960/) | CC0 1.0. 22 050 Гц mono, RMS −28 dBFS, 1.5 с кроссфейд цикла. |
| `Ambience/battle_waterfall.wav` | `park_ambience_river.wav` | Thimras | [Park ambiences](https://opengameart.org/content/park-ambiences) | CC0 1.0. Фрагмент 00:30–01:10, 22 050 Гц mono, RMS −28 dBFS, 3 с кроссфейд цикла. |

Обязательная строка атрибуции Mahoroba Stock:

`音楽：音ノ庵（OTO NO IORI）　https://stock.st-mahoroba.com/`

Условия использования Mahoroba Stock: <https://stock.st-mahoroba.com/en/terms-of-use/>.

## Эффекты интерфейса

Файлы CC0 декодированы в моно WAV 44 100 Гц, обрезана тишина, применены
микрофейды и нормализация пика −3 dBFS.

| Ресурс | Исходный файл | Автор | Источник |
| --- | --- | --- | --- |
| `Ui/ui_click.wav` | `692828__hollandm__woodblock-soft.wav` | hollandm | [Woodblock-soft (Freesound 692828)](https://freesound.org/people/hollandm/sounds/692828/) |
| `Ui/ui_confirm.wav` | `822568__qubodup__user-interface-elegant-wooden-confirmation-sound.wav` | qubodup | [User Interface Elegant Wooden Confirmation Sound (Freesound 822568)](https://freesound.org/people/qubodup/sounds/822568/) |
| `Ui/ui_back.wav` | `Paper Sound - 1.wav` | Luckius | [Various Paper Sound Effects](https://opengameart.org/content/various-paper-sound-effects) |
| `Ui/ui_denied.wav` | `wood_hit_05.ogg` | rubberduck | [100 CC0 metal and wood SFX](https://opengameart.org/content/100-cc0-metal-and-wood-sfx) |

Шаговая настройка значений и служебная навигация (стрелки, ползунки, клавиатура
в диалогах) намеренно не озвучиваются; отдельный ресурс `ui_adjust.wav` удалён.

## Боевые эффекты и стингеры

Если не указано иное, файлы CC0 декодированы в моно WAV 44 100 Гц, обрезана
тишина, применены микрофейды и нормализация пика −3 dBFS.

| Ресурс | Исходный файл | Автор | Источник / лицензия |
| --- | --- | --- | --- |
| `Combat/attack_light.wav` | `swosh-01.flac` | qubodup | [Swish - bamboo stick weapon swhoshes](https://opengameart.org/content/swish-bamboo-stick-weapon-swhoshes), CC0 1.0 |
| `Combat/attack_heavy.wav` | `swosh-13.flac` | qubodup | то же, CC0 1.0 |
| `Combat/attack_super.wav` | `swosh-31.flac` | qubodup | то же, CC0 1.0 |
| `Combat/hit_light.wav` | `hit09.mp3.flac` | Independent.nu | [37 hits/punches](https://opengameart.org/content/37-hitspunches), CC0 1.0 |
| `Combat/hit_heavy.wav` | `hit37.mp3.flac` | Independent.nu | то же, CC0 1.0 |
| `Combat/block.wav` | `impact.8.ogg` | StarNinjas | [10 Impact/Shield Blocks](https://opengameart.org/content/10-impactshield-blocks), CC0 1.0 |
| `Combat/parry.wav` | `sword_clash.3.ogg` | StarNinjas | [20 Sword Sound Effects (Attacks and Clashes)](https://opengameart.org/content/20-sword-sound-effects-attacks-and-clashes), CC0 1.0 |
| `Combat/clash.wav` | `sword_clash.1.ogg` | StarNinjas | то же, CC0 1.0 |
| `Combat/burst.wav` | `sword_clash.9.ogg` | StarNinjas | то же, CC0 1.0 |
| `Combat/knockdown.wav` | `slam_03.ogg` | rubberduck | [100 CC0 SFX](https://opengameart.org/content/100-cc0-sfx), CC0 1.0 |
| `Combat/cancel.wav` | `swish-9.wav` | artisticdude | [Swishes Sound Pack](https://opengameart.org/content/swishes-sound-pack), CC0 1.0 |
| `Stingers/match_start.wav` | `369428__cabled_mess__small-gong_soft-hit_raw.wav` | cabled_mess | [Small Gong_Soft Hit_RAW (Freesound 369428)](https://freesound.org/people/cabled_mess/sounds/369428/), CC0 1.0; обрезка до 3.0 с, затухание 0.8 с |
| `Stingers/match_victory.wav` | `Cue_Otsukare_01.ogg` (WAFU Vol.63) | WAFU Sound Works | [WAFU Vol.63 — Stay As Long As You Like](https://wafusoundworks.itch.io/wafu-vol63-japanese-idle-desktop-pet-music-pack); лицензия WAFU Sound Works: использование в игре разрешено, распространение аудиофайлов отдельно запрещено; моно 44.1 кГц, обрезка тишины, фейды, пик −3 dBFS. Не в Git. |
| `Stingers/match_defeat.wav` | `119545__vrodge__instrument_gong_soft.aiff` | vrodge | [Instrument_gong_soft (Freesound 119545)](https://freesound.org/people/vrodge/sounds/119545/), CC0 1.0; обрезка до 5.0 с, затухание 1.2 с |
| `Stingers/match_draw.wav` | `668647__tec_studio__temple_bell_002.wav` | tec_studio | [temple_bell_002 (Freesound 668647)](https://freesound.org/people/tec_studio/sounds/668647/), CC0 1.0; обрезка до 6.0 с, затухание 1.5 с |

Для WAFU Sound Works указание авторства не обязательно; рекомендуемая строка:
`Music: WAFU Sound Works — https://wafusoundworks.itch.io/`.

## Примечания

- Оригиналы Freesound требуют входа в аккаунт и в репозиторий не входят; их
  SHA-256 и пути зафиксированы в `tools/audio/audio-assets.manifest.json`.
  Для повторной генерации файлов положите оригиналы в
  `design-workspace/audio/source/freesound/` под именами из манифеста.
- Ограниченные ресурсы получает `tools/Kageyomi.AudioTool`;
  источник, лицензия, атрибуция, SHA-256 оригинала и runtime-файла записаны в
  `tools/audio/restricted-audio.manifest.json`. Сгенерированные файлы исключены
  в `.gitignore` и не должны коммититься.
- В готовой single-file сборке музыка и звуки встроены как ресурсы игры;
  исходные аудиофайлы Mahoroba Stock и WAFU Sound Works в репозитории
  отсутствуют.
