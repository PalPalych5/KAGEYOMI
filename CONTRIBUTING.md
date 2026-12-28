# Руководство разработчика (CONTRIBUTING)

Для разработки достаточно .NET 11 SDK и системных библиотек ОС. Для строгой публикации дополнительно требуются три локальных WAV с проверенными SHA-256.

## 1. Требования к окружению

- **.NET 11.0.101 SDK** (зафиксирован в `global.json`; проверка: `dotnet --version`).
- Windows x64 (WinMM) или Ubuntu 24.04 x64 (X11/XWayland и PulseAudio/PipeWire).
- IDE: Visual Studio, JetBrains Rider или VS Code (C# Dev Kit).

На Ubuntu 24.04 установите клиентские библиотеки из [packaging/linux/README.md](packaging/linux/README.md), а для локального smoke-теста и диагностики также `xvfb`, `xauth`, `desktop-file-utils`, `pulseaudio-utils`, `mesa-utils`. В WSLg используйте штатный сервер `PULSE_SERVER` (не запускайте второй демон поверх него). При отсутствии аппаратного драйвера в WSLg для отдельного процесса можно задать `LD_LIBRARY_PATH=/usr/lib/wsl/lib GALLIUM_DRIVER=d3d12`.

## 2. Структура решения

| Путь | Назначение |
| --- | --- |
| `src/Kageyomi.Core/` | Детерминированная боевая симуляция, действия, фреймдата, повторы и сетевой протокол LAN (без UI). |
| `src/Kageyomi.Rendering/` | Общая графика и слои рендеринга (Avalonia + SkiaSharp). |
| `src/Kageyomi.App/` | Десктоп-приложение Avalonia, ViewModel, AXAML, аудиовывод и `Assets/`. |
| `tools/Kageyomi.AssetTool/` | CLI подготовки графики (иконка `.ico`, масштабирование PNG, проверка манифеста). |
| `tools/Kageyomi.AudioTool/` | CLI подготовки и проверки аудио (`prepare`, `check-cc0`, загрузка ограниченных треков). |
| `tools/Kageyomi.Bench/` | Профилирование и бенчмарки. |
| `tests/` | Модульные и интеграционные тесты (`Core`, `Rendering`, `App`, `AudioTool`, `AssetTool`). |

## 3. Сборка, запуск и отладка

```powershell
# Восстановление зафиксированных зависимостей (как в CI)
dotnet restore KAGEYOMI.slnx --locked-mode -p:ContinuousIntegrationBuild=true

# Сборка Debug и Release
dotnet build KAGEYOMI.slnx -c Debug --no-restore
dotnet build KAGEYOMI.slnx -c Release --no-restore

# Запуск игры
dotnet run --project src/Kageyomi.App/Kageyomi.App.csproj -c Release
```

В конфигурации `Debug` автоматически подключены Avalonia Developer Tools (`WithDeveloperTools()`). В `Release` пакет `AvaloniaUI.DiagnosticsSupport` и его транзитивная зависимость `Microsoft.IO.RecyclableMemoryStream` исключаются на этапе `ResolvePackageAssets`.

## 4. Изменение игровой логики

Вся боевая логика изолирована в `src/Kageyomi.Core/`. Изменения правил, урона, фреймдаты и состояний выполняются там и проверяются детерминированными тестами:

```powershell
dotnet test --project tests/Kageyomi.Core.Tests/Kageyomi.Core.Tests.csproj -c Release
```

## 5. Интерфейс, арены, персонажи и главное меню

- Перед визуальными изменениями ознакомьтесь с [docs/ART_DIRECTION.md](docs/ART_DIRECTION.md) и [docs/VISUAL_FOUNDATIONS.md](docs/VISUAL_FOUNDATIONS.md).
- Экраны и стили находятся в `src/Kageyomi.App/Views/`, логика представления — в `src/Kageyomi.App/ViewModels/`.
- **Новая арена:** добавьте PNG-слои в `src/Kageyomi.App/Assets/Arenas/<ИмяАрены>/`. Проект автоматически включит их через `<AvaloniaResource Include="Assets\**" />`.
- **Главное меню:** готовые слои лежат в `src/Kageyomi.App/Assets/MainMenu/` в единой координатной системе `1672×941`. Для редактирования используйте любой графический редактор с сохранением альфа-канала.
- **Персонажи и эффекты:** логика отрисовки находится в `src/Kageyomi.Rendering/` и `src/Kageyomi.App/Views/`.

## 6. Подготовка графики (`Kageyomi.AssetTool`)

```powershell
# Проверка всех 74 записей манифеста и 62 правил размеров
dotnet run --project tools/Kageyomi.AssetTool -c Release -- runtime --check

# Сборка иконки приложения (16..256 px) из tools/branding/source/KAGEYOMI-K-mark.png
dotnet run --project tools/Kageyomi.AssetTool -c Release -- icon `
  --output src/Kageyomi.App/Assets/AppIcon.ico

# Масштабирование нового PNG (Lanczos-3 с сохранением метаданных)
dotnet run --project tools/Kageyomi.AssetTool -c Release -- resize `
  --input path/to/raw.png `
  --output src/Kageyomi.App/Assets/Arenas/MyArena/02_layer.png `
  --width 2560 --height 853 --resample premultiplied
```

Подробнее: [tools/assets/README.md](tools/assets/README.md).

## 7. Подготовка аудио (`Kageyomi.AudioTool`)

```powershell
# Проверка 20 встроенных звуков CC0
dotnet run --project tools/Kageyomi.AudioTool -c Release -- check-cc0

# Подготовка собственного SFX (моно, 44.1 кГц, peak -3 dBFS, обрезка тишины и фейды)
dotnet run --project tools/Kageyomi.AudioTool -c Release -- prepare `
  --input path/to/raw.wav `
  --output src/Kageyomi.App/Assets/Audio/Combat/custom_hit.wav `
  --kind sfx

# Подготовка зацикленного эмбиенса (моно, 22.05 кГц, RMS -28 dBFS, кроссфейд цикла)
dotnet run --project tools/Kageyomi.AudioTool -c Release -- prepare `
  --input path/to/ambience.wav `
  --output src/Kageyomi.App/Assets/Audio/Ambience/custom_wind.wav `
  --kind ambience --loop-fade-s 1.5
```

Подробнее: [tools/audio/README.md](tools/audio/README.md).

## 8. Работа с ограниченными аудиоресурсами

Три трека (`Music/menu_theme.wav`, `Music/battle_theme.wav`, `Stingers/match_victory.wav`) не распространяются через публичный Git из-за условий лицензий Mahoroba Stock и WAFU Sound Works.

- **Обычная разработка:** работает без этих файлов (сообщение `KGY001` является информационным).
- **Легальное локальное получение:** `dotnet run --project tools/Kageyomi.AudioTool -c Release` скачивает официальные исходники в игнорируемый каталог `design-workspace/audio/restricted-source/` и формирует локальные WAV.
- **Офлайн-размещение:** поместите легально полученные исходники в `design-workspace/audio/restricted-source/` и повторно запустите ту же команду.
- **Замена свободными аналогами:** подготовьте любые CC0 `.wav`/`.mp3`/`.ogg` через `Kageyomi.AudioTool prepare`, замените файлы и обновите `tools/audio/restricted-audio.manifest.json` (`--write-manifest`) и `THIRD_PARTY_NOTICES.md`.

## 9. Тесты и проверка стиля кода

```powershell
dotnet test --solution KAGEYOMI.slnx -c Release --no-build
dotnet format style KAGEYOMI.slnx --verify-no-changes --severity info
dotnet format analyzers KAGEYOMI.slnx --verify-no-changes --severity info
```

## 10. Публикация и smoke-test

```powershell
# Single-file публикация win-x64 (требуются 3 локальных аудиофайла)
dotnet publish src/Kageyomi.App/Kageyomi.App.csproj -p:PublishProfile=win-x64 --no-restore -o "$env:TEMP\kgy-publish"

# Smoke-test Windows без GUI-подтверждения
& "$env:TEMP\kgy-publish\KAGEYOMI.exe" --smoke-test "$env:TEMP\kgy-smoke"
```

Для Linux x64 (проверка выполнена в CI, WSL2/WSLg Ubuntu 24.04 и Xvfb; полная приёмка на нативном десктопе Linux ещё не выполнена):

```bash
bash tools/package-linux.sh
(cd publish && sha256sum -c *.tar.gz.sha256)
stage=$(mktemp -d)
tar -xzf publish/KAGEYOMI-v*-linux-x64.tar.gz -C "$stage"
desktop-file-validate "$stage/KAGEYOMI/KAGEYOMI.desktop"
bash .github/scripts/smoke-linux.sh "$stage/KAGEYOMI"
```

Аудиоподсистема Linux использует системную `libpulse-simple.so.0` (пакет `libpulse0`, 44 100 Гц, 2 канала `S16LE`). Для запуска аудиотестов с обязательным устройством на Linux задайте `KAGEYOMI_REQUIRE_AUDIO_DEVICE=1`. Скрипт `.github/scripts/ci-pulse.sh` предназначен только для изолированных раннеров GitHub Actions (`ubuntu-24.04`).

## 11. Правила Git

- Не коммитьте ограниченные исходники и WAV (`design-workspace/`, 3 закрытых трека), временные файлы и локальные черновики.
- При изменении версий пакетов в `Directory.Packages.props` обновляйте lock-файлы: `dotnet restore KAGEYOMI.slnx --force-evaluate` и проверяйте `--locked-mode`.
- Не добавляйте `#pragma warning disable`, `NoWarn` или `[SuppressMessage]` ради скрытия диагностик.
