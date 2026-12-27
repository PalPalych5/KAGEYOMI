<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/kageyomi_logo_light.png" />
  <source media="(prefers-color-scheme: light)" srcset="src/Kageyomi.App/Assets/MainMenu/Interface/Logo/kageyomi_logo.png" />
  <img src="src/Kageyomi.App/Assets/MainMenu/Interface/Logo/kageyomi_logo.png" alt="KAGEYOMI" width="420" />
</picture>

### 影読み — Искусство предвидеть удар

Пошаговый тактический файтинг, в котором исход поединка решает не скорость реакции, а точность расчёта.

<p>
  <a href="https://github.com/PalPalych5/KAGEYOMI/releases/latest"><img src="https://img.shields.io/github/v/release/PalPalych5/KAGEYOMI?style=flat&amp;labelColor=231F1B&amp;color=B54A3C&amp;label=Release" alt="Release" height="20" /></a>
  <a href="https://github.com/PalPalych5/KAGEYOMI/actions/workflows/ci.yml"><img src="https://img.shields.io/github/actions/workflow/status/PalPalych5/KAGEYOMI/ci.yml?branch=main&amp;style=flat&amp;labelColor=231F1B&amp;label=CI" alt="CI" height="20" /></a>
  <img src="https://img.shields.io/badge/Platform-Windows%20%7C%20Linux%20x64-3B6E8C?style=flat&amp;labelColor=231F1B" alt="Platform: Windows | Linux x64" height="20" />
  <img src="https://img.shields.io/badge/.NET-11-685A78?style=flat&amp;labelColor=231F1B" alt=".NET 11" height="20" />
  <img src="https://img.shields.io/badge/UI-Avalonia%2012-8C6A4A?style=flat&amp;labelColor=231F1B" alt="UI: Avalonia 12" height="20" />
</p>

<p>
  <a href="https://github.com/PalPalych5/KAGEYOMI/releases/latest"><strong>Скачать (Windows / Linux x64)</strong></a>
  &nbsp;·&nbsp;
  <a href="CONTRIBUTING.md">Руководство разработчика</a>
  &nbsp;·&nbsp;
  <a href="docs/ARCHITECTURE.md">Архитектура</a>
  &nbsp;·&nbsp;
  <a href="docs/GAME_DESIGN.md">Игровой дизайн</a>
</p>

<img src="docs/screenshots/menu.jpg" alt="Главное меню KAGEYOMI" width="100%" />

</div>

---

## Об игре

**KAGEYOMI** — двухмерный тактический файтинг, объединяющий глубину пошагового планирования, динамику классических боевых игр и эстетику японской живописи тушью и бумаги васи.

Каждый поединок — противостояние двух решений. Бойцы выбирают действия независимо друг от друга, после чего столкновение рассчитывается покадрово с частотой **60 FPS**.

Концепция вдохновлена [Your Only Move Is HUSTLE](https://store.steampowered.com/app/2212330/).

## Особенности

- **Окна принятия решений.** Игра останавливается только тогда, когда у одного или обоих бойцов появляется право выбора: новый приём, отмена (`Free Cancel`), направленное влияние (`DI`) или выход из серии (`Burst`).
- **Интерактивное прогнозирование.** Прогноз рассчитывается тем же детерминированным движком на копии публичного состояния и позволяет проверить гипотезы о действиях соперника до подтверждения хода.
- **Полный набор тактических приёмов.** Наземное и воздушное перемещение, удары, захваты, блоки, парирования, уклонения, накопление энергии и суперприёмы.
- **Три режима игры.** Локальный матч за одним компьютером, сетевой поединок по LAN (прямое подключение по IPv4 и порту `7777`) и непрерывный повтор завершённого матча с перемоткой и выбором скорости.
- **Графика и звук.** Многослойный пейзаж с сакурой и водопадами, силуэтные бойцы, чернильные эффекты, динамическая камера, атмосферные циклы окружения и пять раздельных каналов громкости.

## Платформы и системные требования

| Платформа | Требования | Статус проверки |
| --- | --- | --- |
| **Windows x64** | Windows 10 / 11 (x64), поддержка OpenGL | Локально проверена сборка, тесты и автономный `KAGEYOMI.exe` |
| **Linux x64** | Ubuntu 24.04 и совместимые дистрибутивы, X11 или Wayland с XWayland, системный `libpulse0` (PulseAudio или PipeWire) | Реализовано; локально проверено в **WSL2/WSLg (Ubuntu 24.04)** и **Xvfb**. Проверка на нативном физическом Linux и удалённом Linux CI выполняется перед выпуском |

- **Управление:** мышь и клавиатура.
- **Разрешение:** от `800×600`; рекомендуется `1920×1080`.

## Загрузка и запуск

Скачайте дистрибутив для вашей платформы на странице [Releases](https://github.com/PalPalych5/KAGEYOMI/releases/latest) — установка .NET Runtime или Python не требуется.

- **Windows:** запустите `KAGEYOMI-vX.Y.Z-win-x64.exe`.
- **Linux:** распакуйте `KAGEYOMI-vX.Y.Z-linux-x64.tar.gz`, убедитесь в наличии системных библиотек из `README.md` внутри архива и выполните `./KAGEYOMI`.

Правила, описание приёмов и горячие клавиши доступны внутри игры в разделе «Как играть».

## Сборка из исходного кода

Требуется **.NET 11.0.101 SDK** (зафиксирован в `global.json`):

```bash
dotnet restore KAGEYOMI.slnx --locked-mode -p:ContinuousIntegrationBuild=true
dotnet build KAGEYOMI.slnx -c Release --no-restore
dotnet run --project src/Kageyomi.App/Kageyomi.App.csproj -c Release
```

Запуск тестов:

```bash
dotnet test --solution KAGEYOMI.slnx -c Release --no-build
```

Для публикации и локальной сборки с полным саундтреком требуются три музыкальных трека с ограниченной лицензией — порядок их получения описан в [tools/audio/README.md](tools/audio/README.md). Подробности о разработке, Linux/WSLg и упаковке доступны в [CONTRIBUTING.md](CONTRIBUTING.md).

## Технологии

| Компонент | Стек |
| --- | --- |
| Платформа и язык | .NET 11, C# |
| Интерфейс | Avalonia UI 12.2, ReactiveUI.Avalonia 12.1 |
| Графика и рендеринг | SkiaSharp 3.119 |
| Аудиовывод | Windows: WinMM (`waveOut`); Linux: PulseAudio / PipeWire (`libpulse-simple.so.0`) |
| Тестирование | xUnit v3, Microsoft.Testing.Platform v2 |

## Документация

- [Руководство разработчика](CONTRIBUTING.md)
- [Архитектура проекта](docs/ARCHITECTURE.md)
- [Игровые механики и дизайн](docs/GAME_DESIGN.md)
- [Выпуск релизов](docs/RELEASING.md)
- [История обновлений](CHANGELOG.md)
- [Инструменты графики](tools/assets/README.md) и [аудио](tools/audio/README.md)

## Авторы и лицензирование

Участники: [PalPalych5](https://github.com/PalPalych5), Mark Staricyn, Vissg.

Обязательная атрибуция музыкальных ресурсов:

- 音楽：音ノ庵（OTO NO IORI）　https://stock.st-mahoroba.com/
- Music: WAFU Sound Works — https://wafusoundworks.itch.io/

Полный перечень сторонних компонентов, шрифтов, иконок, звуков и условий их использования приведён в [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). Отдельный файл `LICENSE` для исходного кода в корне репозитория на данный момент отсутствует (выбор лицензии ожидает согласования с соавторами).
