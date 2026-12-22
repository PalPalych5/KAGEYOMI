# Уведомления о сторонних компонентах и лицензиях

В автономном исполняемом файле `KAGEYOMI-vX.Y.Z-win-x64.exe` и исходном коде проекта используются следующие сторонние шрифты, графические и аудиоресурсы, прямые и транзитивные библиотеки и компоненты среды выполнения.

Полные тексты лицензий графических и аудиоресурсов, шрифтов также встроены в ресурсы приложения (`Assets/**`) и доступны в репозитории. Полные тексты применимых лицензий приведены ниже в разделе 5.

## 1. Шрифты (SIL Open Font License 1.1)

- **Lora** — `Copyright 2011 The Lora Project Authors (https://github.com/cyrealtype/Lora-Cyrillic), with Reserved Font Name "Lora".`
  - Лицензия: SIL Open Font License, Version 1.1 (`src/Kageyomi.App/Assets/Fonts/Lora/OFL.txt`, https://scripts.sil.org/OFL).
- **Caveat** — `Copyright 2014 The Caveat Project Authors (https://github.com/googlefonts/caveat).`
  - Лицензия: SIL Open Font License, Version 1.1 (`src/Kageyomi.App/Assets/Fonts/Caveat/OFL.txt`, https://scripts.sil.org/OFL).

## 2. Графические иконки

- **Game-icons.net (CC BY 3.0)** — иконка *Explosion Rays* (автор: Lorc, ресурс `BattleBurstMark`, с адаптацией плоских окончаний крупных лучей для HUD).
  - Источник: https://game-icons.net/1x1/lorc/explosion-rays.html
  - Лицензия: [Creative Commons Attribution 3.0 Unported (CC BY 3.0)](https://creativecommons.org/licenses/by/3.0/) (`src/Kageyomi.App/Assets/BattleDesign/Game-icons-LICENSE.txt`, `src/Kageyomi.App/Assets/BattleDesign/NOTICE.md`).
- **Phosphor Icons (MIT)** — иконка *Pause Regular* (`@phosphor-icons/core` 2.1.1, ресурс `BattlePause`).
  - `Copyright (c) 2023 Phosphor Icons.`
  - Лицензия: MIT (`src/Kageyomi.App/Assets/Phosphor/LICENSE.txt`, `src/Kageyomi.App/Assets/Phosphor/NOTICE.md`).

## 3. Аудиоресурсы

Происхождение, авторы, исходные файлы, внесённые изменения и контрольные суммы
зафиксированы в `src/Kageyomi.App/Assets/Audio/NOTICE.md`,
`tools/audio/audio-assets.manifest.json` и
`tools/audio/restricted-audio.manifest.json`.

### 3.1. Материалы под CC0 1.0 Universal

Полный текст лицензии встроен в `src/Kageyomi.App/Assets/Audio/CC0-1.0.txt`.
Все перечисленные файлы подготовлены скриптом `tools/audio/prepare_audio_assets.py`.

| Назначение | Автор / источник | Лицензия |
| --- | --- | --- |
| Атмосфера меню (`Ambience/menu_garden.wav`) | Magnesus — [Wind in a forest](https://freesound.org/people/Magnesus/sounds/606960/) | CC0 1.0 |
| Атмосфера боя (`Ambience/battle_waterfall.wav`) | Thimras — [Park ambiences](https://opengameart.org/content/park-ambiences) | CC0 1.0 |
| Клик интерфейса (`Ui/ui_click.wav`) | hollandm — [Woodblock-soft](https://freesound.org/people/hollandm/sounds/692828/) | CC0 1.0 |
| Подтверждение (`Ui/ui_confirm.wav`) | qubodup — [User Interface Elegant Wooden Confirmation Sound](https://freesound.org/people/qubodup/sounds/822568/) | CC0 1.0 |
| Назад (`Ui/ui_back.wav`) | Luckius — [Various Paper Sound Effects](https://opengameart.org/content/various-paper-sound-effects) | CC0 1.0 |
| Отказ (`Ui/ui_denied.wav`) | rubberduck — [100 CC0 metal and wood SFX](https://opengameart.org/content/100-cc0-metal-and-wood-sfx) | CC0 1.0 |
| Замахи атак (`Combat/attack_*.wav`) | qubodup — [Swish - bamboo stick weapon swhoshes](https://opengameart.org/content/swish-bamboo-stick-weapon-swhoshes) | CC0 1.0 |
| Удары (`Combat/hit_*.wav`) | Independent.nu — [37 hits/punches](https://opengameart.org/content/37-hitspunches) | CC0 1.0 |
| Блок (`Combat/block.wav`) | StarNinjas — [10 Impact/Shield Blocks](https://opengameart.org/content/10-impactshield-blocks) | CC0 1.0 |
| Парирование, столкновение, спецакцент (`Combat/parry.wav`, `clash.wav`, `burst.wav`) | StarNinjas — [20 Sword Sound Effects (Attacks and Clashes)](https://opengameart.org/content/20-sword-sound-effects-attacks-and-clashes) | CC0 1.0 |
| Нокдаун (`Combat/knockdown.wav`) | rubberduck — [100 CC0 SFX](https://opengameart.org/content/100-cc0-sfx) | CC0 1.0 |
| Отмена (`Combat/cancel.wav`) | artisticdude — [Swishes Sound Pack](https://opengameart.org/content/swishes-sound-pack) | CC0 1.0 |
| Старт матча (`Stingers/match_start.wav`) | cabled_mess — [Small Gong_Soft Hit_RAW](https://freesound.org/people/cabled_mess/sounds/369428/) | CC0 1.0 |
| Поражение (`Stingers/match_defeat.wav`) | vrodge — [Instrument_gong_soft](https://freesound.org/people/vrodge/sounds/119545/) | CC0 1.0 |
| Ничья (`Stingers/match_draw.wav`) | tec_studio — [temple_bell_002](https://freesound.org/people/tec_studio/sounds/668647/) | CC0 1.0 |

### 3.2. Локально подключаемые материалы (не распространяются отдельно)

Эти ресурсы не хранятся в публичном репозитории. Их получает и подготавливает
`tools/audio/fetch_restricted_audio.py` с официальных страниц авторов при сборке
(или из локального кэша); сгенерированные WAV-файлы исключены из Git и
встраиваются только в готовое приложение как часть игры.

| Назначение | Автор / произведение | Условия использования |
| --- | --- | --- |
| Музыка меню (`Music/menu_theme.wav`) | 音ノ庵 (OTO NO IORI) / Mahoroba Stock — [杉の朝霧 / Morning mist over cedar trees](https://stock.st-mahoroba.com/en/cedar-morning-mist/) | Бесплатная лицензия Mahoroba Stock: использование в играх (коммерческих и некоммерческих) разрешено; обязательна атрибуция; перераспространение/продажа исходных аудиофайлов и распространение в виде, допускающем отдельное скачивание трека, запрещены. [Условия](https://stock.st-mahoroba.com/en/terms-of-use/). |
| Музыка боя и повтора (`Music/battle_theme.wav`) | 音ノ庵 (OTO NO IORI) / Mahoroba Stock — [陰陽対峙 / Yin and Yang Confrontation](https://stock.st-mahoroba.com/en/inyo-taiji/) | Те же условия Mahoroba Stock. |
| Победа (`Stingers/match_victory.wav`) | WAFU Sound Works — [WAFU Vol.63 «Stay As Long As You Like»](https://wafusoundworks.itch.io/wafu-vol63-japanese-idle-desktop-pet-music-pack), `Cue_Otsukare_01.ogg` | Бесплатная royalty-free лицензия WAFU Sound Works: использование в играх и другом ПО, изменение и зацикливание разрешены, указание авторства не обязательно; перепродажа/перераспространение/сублицензирование самих аудиофайлов как отдельного аудио, загрузка на стриминговые платформы и обучение ИИ запрещены. |

Обязательная строка атрибуции Mahoroba Stock:

`音楽：音ノ庵（OTO NO IORI）　https://stock.st-mahoroba.com/`

Рекомендуемая (необязательная) строка для WAFU Sound Works:

`Music: WAFU Sound Works — https://wafusoundworks.itch.io/`

## 4. Прямые и транзитивные зависимости (.NET / UI / рендеринг, Release win-x64)

| Компонент | Версия | Лицензия | Правообладатель |
| --- | --- | --- | --- |
| .NET 10 Runtime | 10.0.x | MIT | .NET Foundation and Contributors |
| Avalonia (`Desktop`, `Themes.Fluent`, `Skia`, `Win32`, `HarfBuzz`, `FreeDesktop`, `FreeDesktop.AtSpi`, `Native`, `X11`, `Remote.Protocol`) | 12.1.6 | MIT | Copyright 2013-2026 © The AvaloniaUI Project |
| Avalonia.Angle.Windows.Natives / ANGLE (`av_libglesv2.dll`) | 2.1.27548.20260419 | BSD-3-Clause | Copyright 2018 The ANGLE Project Authors (упаковка: The AvaloniaUI Project) |
| SkiaSharp / SkiaSharp.NativeAssets.Win32 (`libSkiaSharp.dll`) | 3.119.4 | MIT | © Microsoft Corporation. All rights reserved. |
| Skia (нативная библиотека) | — | BSD-3-Clause | Copyright (c) 2011 Google Inc. |
| HarfBuzzSharp / HarfBuzzSharp.NativeAssets.Win32 (`libHarfBuzzSharp.dll`) | 8.3.1.3 | MIT | © Microsoft Corporation. All rights reserved. |
| HarfBuzz (нативная библиотека) | — | Old MIT | Copyright (c) 2010-2022 Google, Inc. and others |
| MicroCom.Runtime | 0.11.6 | MIT | Copyright 2021 © Nikita Tsukanov |
| ReactiveUI.Avalonia | 12.0.3 | MIT | Copyright (c) .NET Foundation and Contributors |
| ReactiveUI | 23.2.28 | MIT | Copyright (c) .NET Foundation and Contributors |
| DynamicData | 9.4.31 | MIT | Copyright (c) Roland Pheasant 2011-2026 |
| Splat (`Core`, `Builder`, `Logging`) | 19.4.1 | MIT | Copyright (c) .NET Foundation and Contributors |
| System.Reactive | 6.1.0 | MIT | Copyright (c) .NET Foundation and Contributors. |
| Microsoft.Extensions.DependencyInjection.Abstractions | 8.0.0 | MIT | © Microsoft Corporation. All rights reserved. |
| Microsoft.Extensions.Logging.Abstractions | 8.0.0 | MIT | © Microsoft Corporation. All rights reserved. |
| Microsoft.IO.RecyclableMemoryStream | 3.0.1 | MIT | © Microsoft Corporation. All rights reserved. |
| Tmds.DBus.Protocol | 0.94.1 | MIT | Tom Deseyn |

Примечание: `AvaloniaUI.DiagnosticsSupport` исключён из Release-сборки (`IncludeAssets=None`), `Avalonia.BuildServices` используется только на этапе сборки.

## 5. Полные тексты применимых лицензий

Тексты ниже автоматически включены из официальных файлов лицензий в репозитории и локальном кэше пакетов NuGet.

### MIT License (Phosphor Icons / стандартная MIT)

```text
MIT License

Copyright (c) 2023 Phosphor Icons

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### ANGLE License (Avalonia.Angle.Windows.Natives)

```text
// Copyright 2018 The ANGLE Project Authors.
// All rights reserved.
//
// Redistribution and use in source and binary forms, with or without
// modification, are permitted provided that the following conditions
// are met:
//
//     Redistributions of source code must retain the above copyright
//     notice, this list of conditions and the following disclaimer.
//
//     Redistributions in binary form must reproduce the above
//     copyright notice, this list of conditions and the following
//     disclaimer in the documentation and/or other materials provided
//     with the distribution.
//
//     Neither the name of TransGaming Inc., Google Inc., 3DLabs Inc.
//     Ltd., nor the names of their contributors may be used to endorse
//     or promote products derived from this software without specific
//     prior written permission.
//
// THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
// "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
// LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS
// FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE
// COPYRIGHT OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT,
// INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING,
// BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
// LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
// CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT
// LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN
// ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE
// POSSIBILITY OF SUCH DAMAGE.
```

### SkiaSharp License

```text
Copyright (c) 2015-2016 Xamarin, Inc.
Copyright (c) 2017-2018 Microsoft Corporation.

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of
the Software, and to permit persons to whom the Software is furnished to do so,
subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR 
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS
FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

### HarfBuzzSharp License

```text
Copyright (c) 2015-2016 Xamarin, Inc.
Copyright (c) 2017-2018 Microsoft Corporation.

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of
the Software, and to permit persons to whom the Software is furnished to do so,
subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR 
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS
FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

### SIL Open Font License 1.1 — Lora

```text
Copyright 2011 The Lora Project Authors (https://github.com/cyrealtype/Lora-Cyrillic), with Reserved Font Name "Lora".

This Font Software is licensed under the SIL Open Font License, Version 1.1.
This license is copied below, and is also available with a FAQ at:
https://scripts.sil.org/OFL


-----------------------------------------------------------
SIL OPEN FONT LICENSE Version 1.1 - 26 February 2007
-----------------------------------------------------------

PREAMBLE
The goals of the Open Font License (OFL) are to stimulate worldwide
development of collaborative font projects, to support the font creation
efforts of academic and linguistic communities, and to provide a free and
open framework in which fonts may be shared and improved in partnership
with others.

The OFL allows the licensed fonts to be used, studied, modified and
redistributed freely as long as they are not sold by themselves. The
fonts, including any derivative works, can be bundled, embedded, 
redistributed and/or sold with any software provided that any reserved
names are not used by derivative works. The fonts and derivatives,
however, cannot be released under any other type of license. The
requirement for fonts to remain under this license does not apply
to any document created using the fonts or their derivatives.

DEFINITIONS
"Font Software" refers to the set of files released by the Copyright
Holder(s) under this license and clearly marked as such. This may
include source files, build scripts and documentation.

"Reserved Font Name" refers to any names specified as such after the
copyright statement(s).

"Original Version" refers to the collection of Font Software components as
distributed by the Copyright Holder(s).

"Modified Version" refers to any derivative made by adding to, deleting,
or substituting -- in part or in whole -- any of the components of the
Original Version, by changing formats or by porting the Font Software to a
new environment.

"Author" refers to any designer, engineer, programmer, technical
writer or other person who contributed to the Font Software.

PERMISSION & CONDITIONS
Permission is hereby granted, free of charge, to any person obtaining
a copy of the Font Software, to use, study, copy, merge, embed, modify,
redistribute, and sell modified and unmodified copies of the Font
Software, subject to the following conditions:

1) Neither the Font Software nor any of its individual components,
in Original or Modified Versions, may be sold by itself.

2) Original or Modified Versions of the Font Software may be bundled,
redistributed and/or sold with any software, provided that each copy
contains the above copyright notice and this license. These can be
included either as stand-alone text files, human-readable headers or
in the appropriate machine-readable metadata fields within text or
binary files as long as those fields can be easily viewed by the user.

3) No Modified Version of the Font Software may use the Reserved Font
Name(s) unless explicit written permission is granted by the corresponding
Copyright Holder. This restriction only applies to the primary font name as
presented to the users.

4) The name(s) of the Copyright Holder(s) or the Author(s) of the Font
Software shall not be used to promote, endorse or advertise any
Modified Version, except to acknowledge the contribution(s) of the
Copyright Holder(s) and the Author(s) or with their explicit written
permission.

5) The Font Software, modified or unmodified, in part or in whole,
must be distributed entirely under this license, and must not be
distributed under any other license. The requirement for fonts to
remain under this license does not apply to any document created
using the Font Software.

TERMINATION
This license becomes null and void if any of the above conditions are
not met.

DISCLAIMER
THE FONT SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO ANY WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT
OF COPYRIGHT, PATENT, TRADEMARK, OR OTHER RIGHT. IN NO EVENT SHALL THE
COPYRIGHT HOLDER BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY,
INCLUDING ANY GENERAL, SPECIAL, INDIRECT, INCIDENTAL, OR CONSEQUENTIAL
DAMAGES, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
FROM, OUT OF THE USE OR INABILITY TO USE THE FONT SOFTWARE OR FROM
OTHER DEALINGS IN THE FONT SOFTWARE.
```

### SIL Open Font License 1.1 — Caveat

```text
Copyright 2014 The Caveat Project Authors (https://github.com/googlefonts/caveat)

This Font Software is licensed under the SIL Open Font License, Version 1.1.
This license is copied below, and is also available with a FAQ at:
http://scripts.sil.org/OFL


-----------------------------------------------------------
SIL OPEN FONT LICENSE Version 1.1 - 26 February 2007
-----------------------------------------------------------

PREAMBLE
The goals of the Open Font License (OFL) are to stimulate worldwide
development of collaborative font projects, to support the font creation
efforts of academic and linguistic communities, and to provide a free and
open framework in which fonts may be shared and improved in partnership
with others.

The OFL allows the licensed fonts to be used, studied, modified and
redistributed freely as long as they are not sold by themselves. The
fonts, including any derivative works, can be bundled, embedded, 
redistributed and/or sold with any software provided that any reserved
names are not used by derivative works. The fonts and derivatives,
however, cannot be released under any other type of license. The
requirement for fonts to remain under this license does not apply
to any document created using the fonts or their derivatives.

DEFINITIONS
"Font Software" refers to the set of files released by the Copyright
Holder(s) under this license and clearly marked as such. This may
include source files, build scripts and documentation.

"Reserved Font Name" refers to any names specified as such after the
copyright statement(s).

"Original Version" refers to the collection of Font Software components as
distributed by the Copyright Holder(s).

"Modified Version" refers to any derivative made by adding to, deleting,
or substituting -- in part or in whole -- any of the components of the
Original Version, by changing formats or by porting the Font Software to a
new environment.

"Author" refers to any designer, engineer, programmer, technical
writer or other person who contributed to the Font Software.

PERMISSION & CONDITIONS
Permission is hereby granted, free of charge, to any person obtaining
a copy of the Font Software, to use, study, copy, merge, embed, modify,
redistribute, and sell modified and unmodified copies of the Font
Software, subject to the following conditions:

1) Neither the Font Software nor any of its individual components,
in Original or Modified Versions, may be sold by itself.

2) Original or Modified Versions of the Font Software may be bundled,
redistributed and/or sold with any software, provided that each copy
contains the above copyright notice and this license. These can be
included either as stand-alone text files, human-readable headers or
in the appropriate machine-readable metadata fields within text or
binary files as long as those fields can be easily viewed by the user.

3) No Modified Version of the Font Software may use the Reserved Font
Name(s) unless explicit written permission is granted by the corresponding
Copyright Holder. This restriction only applies to the primary font name as
presented to the users.

4) The name(s) of the Copyright Holder(s) or the Author(s) of the Font
Software shall not be used to promote, endorse or advertise any
Modified Version, except to acknowledge the contribution(s) of the
Copyright Holder(s) and the Author(s) or with their explicit written
permission.

5) The Font Software, modified or unmodified, in part or in whole,
must be distributed entirely under this license, and must not be
distributed under any other license. The requirement for fonts to
remain under this license does not apply to any document created
using the Font Software.

TERMINATION
This license becomes null and void if any of the above conditions are
not met.

DISCLAIMER
THE FONT SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO ANY WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT
OF COPYRIGHT, PATENT, TRADEMARK, OR OTHER RIGHT. IN NO EVENT SHALL THE
COPYRIGHT HOLDER BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY,
INCLUDING ANY GENERAL, SPECIAL, INDIRECT, INCIDENTAL, OR CONSEQUENTIAL
DAMAGES, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING
FROM, OUT OF THE USE OR INABILITY TO USE THE FONT SOFTWARE OR FROM
OTHER DEALINGS IN THE FONT SOFTWARE.
```

### Creative Commons Attribution 3.0 (Game-icons.net)

```text
Icons provided under the Creative Commons 3.0 BY or CC0 if mentioned below.

Each sub-folders in this archive correspond to a different contributor :

- Lorc, http://lorcblog.blogspot.com
- Delapouite, http://delapouite.com
- John Colburn, http://ninmunanmu.com
- Felbrigg, http://blackdogofdoom.blogspot.co.uk
- John Redman, http://www.uniquedicetowers.com
- Carl Olsen, https://twitter.com/unstoppableCarl
- Sbed, http://opengameart.org/content/95-game-icons
- PriorBlue
- Willdabeast, http://wjbstories.blogspot.com
- Viscious Speed, http://viscious-speed.deviantart.com - CC0
- Lord Berandas, http://berandas.deviantart.com
- Irongamer, http://ecesisllc.wix.com/home
- HeavenlyDog, http://www.gnomosygoblins.blogspot.com
- Lucas
- Faithtoken, http://fungustoken.deviantart.com
- Skoll
- Andy Meneely, http://www.se.rit.edu/~andy/
- Cathelineau
- Kier Heyl
- Aussiesim
- Sparker, http://citizenparker.com
- Zeromancer - CC0
- Rihlsul
- Quoting
- Guard13007, https://guard13007.com
- DarkZaitzev, http://darkzaitzev.deviantart.com
- SpencerDub
- GeneralAce135
- Zajkonur
- Catsu
- Starseeker
- Pepijn Poolman
- Pierre Leducq
- Caro Asercion
- SeregaCthtuf

Please, include a mention "Icons made by {author}" in your derivative work.

If you use them in one of your project, don't hesitate to drop a message to delapouite@gmail.com or ping @GameIcons on twitter.

More info and icons available at https://game-icons.net
```

### CC0 1.0 Universal

```text
Creative Commons Legal Code

CC0 1.0 Universal

    CREATIVE COMMONS CORPORATION IS NOT A LAW FIRM AND DOES NOT PROVIDE
    LEGAL SERVICES. DISTRIBUTION OF THIS DOCUMENT DOES NOT CREATE AN
    ATTORNEY-CLIENT RELATIONSHIP. CREATIVE COMMONS PROVIDES THIS
    INFORMATION ON AN "AS-IS" BASIS. CREATIVE COMMONS MAKES NO WARRANTIES
    REGARDING THE USE OF THIS DOCUMENT OR THE INFORMATION OR WORKS
    PROVIDED HEREUNDER, AND DISCLAIMS LIABILITY FOR DAMAGES RESULTING FROM
    THE USE OF THIS DOCUMENT OR THE INFORMATION OR WORKS PROVIDED
    HEREUNDER.

Statement of Purpose

The laws of most jurisdictions throughout the world automatically confer
exclusive Copyright and Related Rights (defined below) upon the creator
and subsequent owner(s) (each and all, an "owner") of an original work of
authorship and/or a database (each, a "Work").

Certain owners wish to permanently relinquish those rights to a Work for
the purpose of contributing to a commons of creative, cultural and
scientific works ("Commons") that the public can reliably and without fear
of later claims of infringement build upon, modify, incorporate in other
works, reuse and redistribute as freely as possible in any form whatsoever
and for any purposes, including without limitation commercial purposes.
These owners may contribute to the Commons to promote the ideal of a free
culture and the further production of creative, cultural and scientific
works, or to gain reputation or greater distribution for their Work in
part through the use and efforts of others.

For these and/or other purposes and motivations, and without any
expectation of additional consideration or compensation, the person
associating CC0 with a Work (the "Affirmer"), to the extent that he or she
is an owner of Copyright and Related Rights in the Work, voluntarily
elects to apply CC0 to the Work and publicly distribute the Work under its
terms, with knowledge of his or her Copyright and Related Rights in the
Work and the meaning and intended legal effect of CC0 on those rights.

1. Copyright and Related Rights. A Work made available under CC0 may be
protected by copyright and related or neighboring rights ("Copyright and
Related Rights"). Copyright and Related Rights include, but are not
limited to, the following:

  i. the right to reproduce, adapt, distribute, perform, display,
     communicate, and translate a Work;
 ii. moral rights retained by the original author(s) and/or performer(s);
iii. publicity and privacy rights pertaining to a person's image or
     likeness depicted in a Work;
 iv. rights protecting against unfair competition in regards to a Work,
     subject to the limitations in paragraph 4(a), below;
  v. rights protecting the extraction, dissemination, use and reuse of data
     in a Work;
 vi. database rights (such as those arising under Directive 96/9/EC of the
     European Parliament and of the Council of 11 March 1996 on the legal
     protection of databases, and under any national implementation
     thereof, including any amended or successor version of such
     directive); and
vii. other similar, equivalent or corresponding rights throughout the
     world based on applicable law or treaty, and any national
     implementations thereof.

2. Waiver. To the greatest extent permitted by, but not in contravention
of, applicable law, Affirmer hereby overtly, fully, permanently,
irrevocably and unconditionally waives, abandons, and surrenders all of
Affirmer's Copyright and Related Rights and associated claims and causes
of action, whether now known or unknown (including existing as well as
future claims and causes of action), in the Work (i) in all territories
worldwide, (ii) for the maximum duration provided by applicable law or
treaty (including future time extensions), (iii) in any current or future
medium and for any number of copies, and (iv) for any purpose whatsoever,
including without limitation commercial, advertising or promotional
purposes (the "Waiver"). Affirmer makes the Waiver for the benefit of each
member of the public at large and to the detriment of Affirmer's heirs and
successors, fully intending that such Waiver shall not be subject to
revocation, rescission, cancellation, termination, or any other legal or
equitable action to disrupt the quiet enjoyment of the Work by the public
as contemplated by Affirmer's express Statement of Purpose.

3. Public License Fallback. Should any part of the Waiver for any reason
be judged legally invalid or ineffective under applicable law, then the
Waiver shall be preserved to the maximum extent permitted taking into
account Affirmer's express Statement of Purpose. In addition, to the
extent the Waiver is so judged Affirmer hereby grants to each affected
person a royalty-free, non transferable, non sublicensable, non exclusive,
irrevocable and unconditional license to exercise Affirmer's Copyright and
Related Rights in the Work (i) in all territories worldwide, (ii) for the
maximum duration provided by applicable law or treaty (including future
time extensions), (iii) in any current or future medium and for any number
of copies, and (iv) for any purpose whatsoever, including without
limitation commercial, advertising or promotional purposes (the
"License"). The License shall be deemed effective as of the date CC0 was
applied by Affirmer to the Work. Should any part of the License for any
reason be judged legally invalid or ineffective under applicable law, such
partial invalidity or ineffectiveness shall not invalidate the remainder
of the License, and in such case Affirmer hereby affirms that he or she
will not (i) exercise any of his or her remaining Copyright and Related
Rights in the Work or (ii) assert any associated claims and causes of
action with respect to the Work, in either case contrary to Affirmer's
express Statement of Purpose.

4. Limitations and Disclaimers.

 a. No trademark or patent rights held by Affirmer are waived, abandoned,
    surrendered, licensed or otherwise affected by this document.
 b. Affirmer offers the Work as-is and makes no representations or
    warranties of any kind concerning the Work, express, implied,
    statutory or otherwise, including without limitation warranties of
    title, merchantability, fitness for a particular purpose, non
    infringement, or the absence of latent or other defects, accuracy, or
    the present or absence of errors, whether or not discoverable, all to
    the greatest extent permissible under applicable law.
 c. Affirmer disclaims responsibility for clearing rights of other persons
    that may apply to the Work or any use thereof, including without
    limitation any person's Copyright and Related Rights in the Work.
    Further, Affirmer disclaims responsibility for obtaining any necessary
    consents, permissions or other rights required for any use of the
    Work.
 d. Affirmer understands and acknowledges that Creative Commons is not a
    party to this document and has no duty or obligation with respect to
    this CC0 or use of the Work.
```
