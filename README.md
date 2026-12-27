<div align="center">

<img src="src/Kageyomi.App/Assets/MainMenu/Interface/Logo/kageyomi_logo.png" alt="KAGEYOMI" width="420" />

### 影読み — Искусство предвидеть удар

Пошаговый тактический файтинг, в котором исход поединка решает не скорость реакции, а точность расчёта.

<p>
  <a href="https://github.com/PalPalych5/KAGEYOMI/releases/latest"><img src="https://img.shields.io/github/v/release/PalPalych5/KAGEYOMI?style=flat&labelColor=231F1B&color=B54A3C&label=Release" alt="Release" height="22" /></a>
  <a href="https://github.com/PalPalych5/KAGEYOMI/actions/workflows/ci.yml"><img src="https://img.shields.io/github/actions/workflow/status/PalPalych5/KAGEYOMI/ci.yml?branch=main&style=flat&labelColor=231F1B&color=3B6E8C&label=CI" alt="CI" height="22" /></a>
  <img src="docs/media/badges/platform-windows.svg" alt="Platform: Windows x64" height="22" />
  <img src="docs/media/badges/dotnet-11.svg" alt=".NET 11" height="22" />
  <img src="docs/media/badges/avalonia-12.svg" alt="UI: Avalonia 12" height="22" />
</p>

<p>
  <a href="https://github.com/PalPalych5/KAGEYOMI/releases/download/v1.0.0/KAGEYOMI-v1.0.0-win-x64.exe"><strong>Скачать для Windows (x64)</strong></a>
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
- **Живая графика и звук.** Многослойный пейзаж с сакурой и водопадами, силуэтные бойцы, чернильные эффекты, динамическая камера, атмосферные циклы окружения и пять раздельных каналов громкости.

## Игровой процесс

<p align="center">
  <img src="docs/screenshots/battle.jpg" alt="Боевой интерфейс KAGEYOMI" width="100%" />
</p>
<p align="center">
  <sub>Боевой экран: арена «Сакура», силуэтные бойцы, индикаторы ресурсов, хроника боя и панель выбора действий с параметрами дистанции.</sub>
</p>

## Загрузка и запуск

Готовая сборка доступна в разделе [Releases](https://github.com/PalPalych5/KAGEYOMI/releases/latest). Скачайте `KAGEYOMI-v1.0.0-win-x64.exe` и запустите — установка .NET Runtime не требуется.

- **Платформа:** Windows 10 / 11 (x64).
- **Управление:** мышь и клавиатура.
- **Рекомендуемое разрешение:** 1920×1080.

Подробные правила, описание приёмов и горячие клавиши доступны внутри игры в разделе «Как играть».

## Сборка из исходного кода

Для разработки и сборки требуется **.NET 11 SDK**:

```powershell
dotnet restore KAGEYOMI.slnx --locked-mode -p:ContinuousIntegrationBuild=true
dotnet build KAGEYOMI.slnx -c Release --no-restore
dotnet run --project src/Kageyomi.App/Kageyomi.App.csproj -c Release
```

Запуск тестов:

```powershell
dotnet test --solution KAGEYOMI.slnx -c Release --no-build
```

Обычная сборка работает со всеми встроенными звуками CC0. Три музыкальных трека с ограниченной лицензией не хранятся в публичном репозитории; для локальной сборки с полным саундтреком и публикации используется встроенная утилита `tools/Kageyomi.AudioTool`:

```powershell
dotnet run --project tools/Kageyomi.AudioTool -c Release
dotnet publish src/Kageyomi.App/Kageyomi.App.csproj -p:PublishProfile=win-x64 --no-restore -o publish/stage
```

Подготовка графических и аудиоресурсов, отладка, тестирование и правила участия подробно описаны в [CONTRIBUTING.md](CONTRIBUTING.md).

## Технологии

| Компонент | Стек |
| --- | --- |
| Платформа и язык | .NET 11, C# |
| Интерфейс | Avalonia UI 12.2, ReactiveUI.Avalonia 12.1 |
| Графика и рендеринг | SkiaSharp 3.119 |
| Аудиовывод | WinMM (`waveOut`) через source-generated `[LibraryImport]` |
| Тестирование | xUnit v3, Microsoft.Testing.Platform v2 |

## Архитектура

Решение разделено на три основных проекта и автономные утилиты:

- `src/Kageyomi.Core` — детерминированная боевая симуляция, приёмы, прогнозирование, повторы и сетевой протокол LAN.
- `src/Kageyomi.Rendering` — процедурная отрисовка, анимации, эффекты и камера.
- `src/Kageyomi.App` — интерфейс Avalonia, ViewModel, навигация и аудиоподсистема.
- `tools/Kageyomi.AssetTool` и `tools/Kageyomi.AudioTool` — автономные CLI-утилиты подготовки и проверки графики и аудио.
- `tools/Kageyomi.Bench` — профилирование производительности и памяти.

Подробнее: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Документация

- [Руководство разработчика](CONTRIBUTING.md)
- [Игровые механики и дизайн](docs/GAME_DESIGN.md)
- [Архитектура проекта](docs/ARCHITECTURE.md)
- [Подготовка графических ресурсов](tools/assets/README.md)
- [Подготовка аудиоресурсов](tools/audio/README.md)
- [История обновлений](CHANGELOG.md)
- [Выпуск релизов](docs/RELEASING.md)
- [Отчёт об архитектурном рефакторинге](docs/REFACTORING_REPORT.md)

## Участники проекта

- [PalPalych5](https://github.com/PalPalych5)
- Mark Staricyn
- Vissg

## Лицензия и атрибуция ресурсов

- 音楽：音ノ庵（OTO NO IORI） — https://stock.st-mahoroba.com/
- Music: WAFU Sound Works — https://wafusoundworks.itch.io/

Полный перечень сторонних компонентов, шрифтов, иконок, звуков и условий их использования приведён в [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). Отдельный файл `LICENSE` для исходного кода в корне репозитория на данный момент отсутствует.
