
<div align="center">

<img src="src/Kageyomi.App/Assets/MainMenu/Interface/Logo/kageyomi_logo.png" alt="KAGEYOMI" width="440" />

### 影読み — Искусство предвидеть удар

Пошаговый тактический файтинг, в котором побеждает не тот, кто быстрее нажимает кнопки, а тот, кто лучше читает противника.

[![Release](https://img.shields.io/github/v/release/PalPalych5/KAGEYOMI?style=flat-square&color=B54A3C)](https://github.com/PalPalych5/KAGEYOMI/releases/latest)
![Platform](https://img.shields.io/badge/Platform-Windows-4786A3?style=flat-square)
![.NET](https://img.shields.io/badge/.NET-11-756492?style=flat-square)
[![Build](https://img.shields.io/github/actions/workflow/status/PalPalych5/KAGEYOMI/ci.yml?branch=main&style=flat-square)](https://github.com/PalPalych5/KAGEYOMI/actions)

<a href="https://github.com/PalPalych5/KAGEYOMI/releases/download/v1.0.0/KAGEYOMI-v1.0.0-win-x64.exe"><img src="https://img.shields.io/badge/Download%20for%20Windows-x64-B54A3C?style=for-the-badge&logo=github&logoColor=white" alt="Download for Windows" /></a>
<br />
<sub>Windows 10 / 11 · Без установки</sub>

</div>

![KAGEYOMI](docs/screenshots/menu.jpg)

## Об игре

Каждый удар начинается с решения.

**KAGEYOMI** — двухмерный тактический файтинг, объединяющий глубину пошаговой стратегии, динамику классических боевых игр и эстетику японской живописи тушью.

Здесь скорость реакции уступает место расчёту, предвидению и психологической игре. Каждый поединок становится противостоянием двух умов: необходимо читать намерения соперника, контролировать дистанцию, грамотно расходовать ресурсы и находить момент для решающего удара.

Концепция игры вдохновлена [Your Only Move Is HUSTLE](https://store.steampowered.com/app/2212330/).

## Игровой процесс

### Думайте прежде, чем действовать

Бой разделён на окна принятия решений. Игроки выбирают свои действия независимо друг от друга, после чего столкновение рассчитывается покадрово с частотой 60 FPS.

Каждый приём имеет собственные фазы подготовки, атаки и восстановления. Дистанция, положение бойцов, кадровое преимущество и доступные ресурсы определяют исход столкновения.

### Предугадывайте действия соперника

Интерактивная система прогнозирования позволяет увидеть возможный результат ещё до подтверждения хода.

Выбирайте собственное действие, предполагайте ответ противника и наблюдайте за развитием столкновения: перемещениями бойцов, попаданиями, изменениями здоровья, ресурсов и кадрового преимущества.

Однако прогноз — лишь гипотеза. Настоящее решение остаётся за соперником.

### Создавайте собственную тактику

Боевая система сочетает традиционные механики файтингов с возможностями пошагового планирования:

- Наземное и воздушное перемещение.
- Удары, захваты и комбинации атак.
- Блоки, парирования и уклонения.
- Отмена приёмов и продолжение комбинаций.
- «Всплеск» для выхода из серии ударов.
- Направленное влияние на отбрасывание.
- Накопление энергии и применение суперприёмов.

Победа зависит не только от выбранного удара, но и от момента, в который он применяется.

## Игровые режимы

| Режим | Описание |
| :--- | :--- |
| **Локальный матч** | Тактический поединок двух игроков за одним компьютером с передачей управления и скрытым выбором действий. |
| **Сетевой матч** | Сражение между двумя компьютерами по локальной сети (LAN). |
| **Повтор** | Просмотр завершённого поединка без остановок на принятие решений, с перемоткой, изменением скорости и управлением камерой. |

Система повторов позволяет увидеть весь матч как непрерывное сражение, проанализировать собственные решения и проследить ключевые моменты поединка.

## Визуальный стиль

Художественная концепция KAGEYOMI основана на сочетании японской живописи тушью, бумаги васи и каллиграфии.

Горные пейзажи, цветущая сакура, облака, водопады и традиционная архитектура создают атмосферу спокойствия, контрастирующую с напряжённостью поединков.

Силуэтные бойцы, рукописная типографика, динамическая камера и чернильные боевые эффекты объединены в единую визуальную композицию. Музыкальное сопровождение и звуки природы дополняют атмосферу игры.

## Начало игры

Готовая версия KAGEYOMI доступна в разделе [Releases](https://github.com/PalPalych5/KAGEYOMI/releases/latest).

Скачайте исполняемый файл и запустите его. Дополнительная установка .NET Runtime не требуется.

- **Платформа:** Windows 10 / 11 (x64).
- **Управление:** мышь и клавиатура.
- **Рекомендуемое разрешение:** 1920×1080.
- **Мультиплеер:** локальный матч или LAN.

Правила, описание приёмов и управление доступны непосредственно в игре в разделе «Как играть».

## Разработка

KAGEYOMI разработана на C# с использованием .NET 11 и Avalonia UI.

В основе проекта лежит детерминированная игровая симуляция, отделённая от визуального представления. Единая модель боя используется для проведения матчей, интерактивного прогнозирования и формирования записей повторов.

### Сборка из исходного кода

Временные публикации, серии скриншотов и экспериментальные копии проекта размещайте в отдельном каталоге внутри `$env:TEMP`. После проверки сохраните в `artifacts/` только итоговый отчёт и нужные для сравнения примеры. Удаляйте временный каталог после проверки сохранённых материалов. Уникальные исходники и аудиокэш храните отдельно от результатов сборки.

Перед сменой SDK или переименованием проекта выполните `dotnet clean KAGEYOMI.slnx -c Debug` и `dotnet clean KAGEYOMI.slnx -c Release`. Старые каталоги `bin` и `obj` проверяйте отдельно. Правила `.gitignore` не очищают диск.

#### Обычная сборка и запуск

Требуется только **.NET 11 SDK** (Visual Studio 2026, JetBrains Rider 2026.3+ или VS Code с C# Dev Kit). Python, `uv` и обращение к сайтам аудиоресурсов не нужны.

```powershell
dotnet build KAGEYOMI.slnx -c Release
dotnet run --project src/Kageyomi.App/Kageyomi.App.csproj -c Release
```

Запуск тестов (xUnit v3 + Microsoft.Testing.Platform v2):

```powershell
dotnet test --solution KAGEYOMI.slnx -c Release --report-trx --coverlet --coverlet-output-format cobertura
```

Решение `KAGEYOMI.slnx` можно открыть и запустить напрямую из IDE (F5) без предварительного запуска скриптов. Без трёх локально подключаемых треков игра запускается со всеми 20 встроенными звуками CC0, а сборка выводит информационное сообщение `KGY001`.

#### Зависимости NuGet и lock-файлы

Версии прямых NuGet-пакетов задаются централизованно в `Directory.Packages.props`. Для приложения и тестовых проектов (`Kageyomi.App`, `Kageyomi.App.Tests`, `Kageyomi.Core.Tests`) в репозитории хранятся файлы `packages.lock.json`, фиксирующие полный граф прямых и транзитивных зависимостей (включая `win-x64` для публикации).

- Клонирование и обычная сборка: `dotnet build KAGEYOMI.slnx -c Release`
- Строгое восстановление зафиксированных зависимостей (как в CI):
  ```powershell
  dotnet restore KAGEYOMI.slnx --locked-mode -p:ContinuousIntegrationBuild=true
  ```
- Обновление NuGet-пакета: измените версию в `Directory.Packages.props`, затем обновите lock-файлы:
  ```powershell
  dotnet restore KAGEYOMI.slnx --force-evaluate
  ```
- Проверка перед коммитом изменений зависимостей:
  ```powershell
  dotnet restore KAGEYOMI.slnx --locked-mode -p:ContinuousIntegrationBuild=true
  dotnet build KAGEYOMI.slnx -c Release --no-restore
  dotnet test KAGEYOMI.slnx -c Release --no-build
  ```

#### Полный саундтрек и публикация релиза

Три аудиоресурса с ограниченной лицензией не хранятся в публичном репозитории (см. [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)). Для локальной сборки с полным саундтреком и для **любой** команды `dotnet publish` используется встроенная утилита на .NET 11 (`tools/Kageyomi.AudioTool`); Python и `uv` больше не требуются:

```powershell
dotnet run --project tools/Kageyomi.AudioTool -c Release
dotnet restore KAGEYOMI.slnx --locked-mode
dotnet publish src/Kageyomi.App/Kageyomi.App.csproj -p:PublishProfile=win-x64 --no-restore -o publish/stage
```

Офлайн-инструменты подготовки графики и аудио встроены в решение на **.NET 11**:

- `tools/Kageyomi.AssetTool` — сборка `AppIcon.ico` из [tools/branding/source/](tools/branding/source/), правайзинг PNG (`resize`), проверка всех 74 записей манифеста (`runtime --check`) на `SkiaSharp` (MIT).
- `tools/Kageyomi.AudioTool` — подготовка любых локальных `.wav`/`.mp3`/`.ogg` (`prepare`), проверка 20 встроенных CC0-звуков (`check-cc0`) и загрузка 3 локальных ограниченных треков (`--check` / default).

Python и внешнее рабочее пространство `KAGEYOMI-Asset-Workspace` **не требуются** ни для обычной разработки, ни для подготовки новых ресурсов, ни для публикации игры. Подробное руководство для контрибьюторов: [CONTRIBUTING.md](CONTRIBUTING.md).

Флаг `--no-restore` при публикации повторно использует уже проверенный в `--locked-mode` граф зависимостей. Свойство `<EnableSingleFileAnalyzer>true</EnableSingleFileAnalyzer>` в `Kageyomi.App.csproj` обеспечивает одинаковый граф зависимостей и загрузку `ILLink.RoslynAnalyzer.dll` как при обычной сборке, так и при публикации; при обновлении патч-версии .NET 11 SDK, изменяющей версию `Microsoft.NET.ILLink.Tasks`, обновите lock-файлы командой `dotnet restore KAGEYOMI.slnx --force-evaluate`.

### Документация

- [Руководство разработчика (CONTRIBUTING)](CONTRIBUTING.md)
- [Игровые механики и дизайн](docs/GAME_DESIGN.md)
- [Архитектура проекта](docs/ARCHITECTURE.md)
- [Подготовка графических ресурсов](tools/assets/README.md)
- [Подготовка аудиоресурсов](tools/audio/README.md)
- [История обновлений](CHANGELOG.md)
- [Итоговый отчёт о рефакторинге](docs/REFACTORING_REPORT.md)
- [Выпуск релизов](docs/RELEASING.md)

## Авторы

- [PalPalych5](https://github.com/PalPalych5)
- Mark Staricyn
- Vissg

### Музыка и сторонние ресурсы

音楽：音ノ庵（OTO NO IORI） https://stock.st-mahoroba.com/

Music: WAFU Sound Works — https://wafusoundworks.itch.io/

Полная информация об авторстве сторонних ресурсов и условиях их использования приведена в [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
