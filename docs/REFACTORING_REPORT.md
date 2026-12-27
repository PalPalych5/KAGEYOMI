# KAGEYOMI — Итоговый отчёт о рефакторинге (`804c5a8..d2bf80d`)

**Ветка:** `refactor/radical-simplification`  
**Целевая ветка PR:** `develop` (`origin/develop`: `d883c4e`, `merge-base`: `23745e6`)  
**Исходная точка цикла упрощения:** `804c5a8`  
**Кодовый HEAD перед публикацией документа:** `d2bf80d`  
**Текущая версия приложения:** `1.0.0` (подготовка к последующему релизу `v1.0.1`)

---

## 1. Контекст и исходные архитектурные проблемы

После выпуска `v1.0.0` кодовая база KAGEYOMI накопила ряд структурных, стилистических и инфраструктурных проблем:

- **Избыточные абстракции и связанность:** часть вспомогательных сервисов и диагностического кода (`App/Diagnostics`) находилась внутри игрового приложения `Kageyomi.App`.
- **Накопленные диагностики IDE и Roslyn:** Visual Studio отображала 738 информационных предложений (упрощение инициализации, проверки `null`, collection expressions, primary constructors, пространства имён `IDE0130`, `[LibraryImport]` `SYSLIB1054` и др.), а также 16 ошибок `RXUIBIND021` в design-time IntelliSense.
- **Утечка отладочных зависимостей в Release:** условный `IncludeAssets` для `AvaloniaUI.DiagnosticsSupport` перезаписывал общий `obj/project.assets.json` при сборке Release, вызывая `CS1061` в Visual Studio Debug, а частичное удаление на этапе `ResolveAssemblyReferences` оставляло в `bin/Release/net11.0/` транзитивную `Microsoft.IO.RecyclableMemoryStream.dll` и записи в `KAGEYOMI.deps.json`.
- **Гонка состояния в LAN-режиме:** `BattleViewModel.IsDisconnected` читал `_session.IsDisconnected` напрямую (обновляемый фоновым TCP-потоком) до того, как `ApplyDisconnectStatus` заполнял `NetworkDisconnectReason`, что периодически проявлялось как падение `BattleViewModel_DisconnectAfterFinished_KeepsTurnErrorNullAndExposesDisconnectReason`.
- **Зависимость подготовки ресурсов от Python и локального `KAGEYOMI-Asset-Workspace`:** конвейер иконки, правайзинга PNG и обработки CC0-аудио требовал `uv`/Python (`pillow`, `numpy`, `scipy`, `soundfile`), а исходники бренда и манифест runtime-графики хранились вне основного репозитория.

---

## 2. Упрощение производственного кода и архитектуры

- В слое `src/` выполнено чистое сокращение объёма на **5 818 строк** (`151 file changed, 2 507 insertions(+), 8 325 deletions(-)` относительно `804c5a8`).
- Инструменты профилирования вынесены из `Kageyomi.App` в отдельный проект `tools/Kageyomi.Bench` (через `InternalsVisibleTo`).
- Выровнены 67 пространств имён (`IDE0130`) по фактической структуре каталогов `Core`, `App`, `Bench` и тестовых проектов.
- Инкапсулирована внутренняя система частиц `SakuraPetalSystem` и структура `Petal` (`public` → `internal`), что устранило все 14 предупреждений `CA1051` без замены прямых полей свойствами и без накладных расходов на защитное копирование 56-байтной структуры.
- Актуализирована архитектурная документация [docs/ARCHITECTURE.md](ARCHITECTURE.md): добавлены `AssetTool`, `AudioTool`, их тесты и явный запрет на runtime-зависимости `App` от инструментов.

---

## 3. Зависимости и конфигурация сборки

- Централизованное управление версиями в `Directory.Packages.props`: **12** записей `PackageVersion` (при `804c5a8` было **10**; добавлены центральные ссылки на `SkiaSharp 3.119.4` и `SkiaSharp.NativeAssets.Linux 3.119.4`, уже присутствовавшие в графе Avalonia).
- Все проекты используют `packages.lock.json` и проходят `dotnet restore KAGEYOMI.slnx --locked-mode -p:ContinuousIntegrationBuild=true`.
- **Исключение `AvaloniaUI.DiagnosticsSupport` в Release:** единый MSBuild-таргет `ExcludeDiagnosticsSupportInNonDebug` (`AfterTargets="ResolvePackageAssets"` при `'$(Configuration)' != 'Debug'`) удаляет и сам пакет, и транзитивный `Microsoft.IO.RecyclableMemoryStream` до `GenerateBuildDependencyFile` / `GeneratePublishDependencyFile`. В `bin/Release/net11.0/` и `KAGEYOMI.deps.json` нет ни одной ссылки; в `Debug` доступен `WithDeveloperTools()`; переходы `Debug → Release → Debug --no-restore` работают без повторного `restore`.
- **Чистота графа зависимостей:** `Kageyomi.App.csproj` не имеет `<ProjectReference>` на `Kageyomi.AssetTool` или `Kageyomi.AudioTool` (`AudioTool` запускается только как внешняя команда в MSBuild-таргете `VerifyRestrictedAudioIntegrity` при публикации). В `KAGEYOMI.deps.json` 0 упоминаний `AssetTool`, `AudioTool`, `DiagnosticsSupport` и `RecyclableMemoryStream`.

---

## 4. Модернизация C# и .NET 11

- Введён единый `.editorconfig` для всего решения без глобального подавления правил и без `NoWarn` ради счётчиков.
- Переход на современные идиомы C#/.NET 11: `System.Threading.Lock`, collection expressions, target-typed `new`, primary constructors (`IDE0290`), pattern matching и `switch` expressions, упрощение проверок `null`, удаление неиспользуемых параметров (`IDE0060`) и присваиваний (`IDE0059`), `sealed` для внутренних классов.
- Нативные вызовы WinMM в `WaveOutNative.cs` переведены с `DllImport` на source-generated `[LibraryImport]` (`SYSLIB1054`).
- Для устранения ложных ошибок `RXUIBIND021` в out-of-proc Roslyn IntelliSense переключено `<ReactiveUIBindingUseInterceptors>false</ReactiveUIBindingUseInterceptors>` с сохранением типизированной compile-time генерации без рефлексии и `Unsafe`-методов.
- Форматирование и стандартный анализ: `dotnet format style --verify-no-changes --severity info` — **exit 0**; `dotnet format analyzers --verify-no-changes --severity info` — **exit 0**.

---

## 5. Управление памятью, жизненный цикл ресурсов, рендеринг, аудио и сеть

- **Аудит `CA1001` (управление ресурсами):** проверены все 9 уникальных мест (`LatestRecommended`).
  - В `tests/Kageyomi.App.Tests/Audio/WaveOutNativeTestSupport.cs` для `BlockingAudioSource` реализован идемпотентный `IDisposable` (освобождение обоих `ManualResetEventSlim`), в тестах использован `using var source`.
  - Остальные 8 мест обоснованно сохранены без механической реализации `IDisposable`:
    - `DeviceSession` (`WaveOutAudioOutput.cs`) — разделённое нативное владение с `Interlocked.Exchange(ref session.CleanupClaimed, 1)` и намеренным удержанием буферов при таймауте драйвера.
    - 7 Avalonia-контролов (`BattleView`, `MainMenuSceneControl`, `MainWindow`, `HowToPlayView`, `LanSetupView`, `SettingSelector`, `BattleHistoryLine`) — очистка и отмена токенов выполняются на `DetachedFromVisualTree` / `Closed` с сохранением корректного повторного `attach`.
- **Рендеринг:** горячий цикл `SakuraPetalSystem` / `MainMenuSceneControl.DrawPetals` сохраняет `ref` / `ref readonly` доступ по плоскому массиву структур без копирования и аллокаций на кадр.
- **Аудиоподсистема:** `WaveOutAudioOutput` использует `[LibraryImport]` для WinMM и безопасный протокол `waveOutReset` → `waveOutUnprepareHeader` → `waveOutClose`.
- **Сеть (LAN):** в `BattleViewModel` устранён race condition между фоновым обновлением статуса сессии и чтением `IsDisconnected` (`Volatile.Write(ref _isDisconnected, true)` строго после заполнения полей причины отключения; сброс при реванше). Подтверждено **100/100** повторений целевого теста `BattleViewModel_DisconnectAfterFinished_KeepsTurnErrorNullAndExposesDisconnectReason` и **10/10** полных прогонов набора тестов.

---

## 6. Миграция Python-инструментов на C# и самодостаточность среды

В решении теперь присутствуют два автономных CLI-инструмента на .NET 11 (не являются runtime-зависимостями игры и не запускаются автоматически при сборке):

- **`tools/Kageyomi.AudioTool`** (заменяет `prepare_audio_assets.py`): pure-C# WAV-декодер (`PCM 16/24/32-bit`, `float32`, `WAVE_FORMAT_EXTENSIBLE`), `NLayer` (MP3), `NVorbis` (OGG), полифазный Kaiser-sinc ресемплер, нарезка, `cos²` fade-out, команды `prepare`, `check-cc0` (**20/20** встроенных CC0 WAV) и `--check` (**3/3** restricted WAV).
- **`tools/Kageyomi.AssetTool`** (заменяет `prepare_app_icon.py` и `prepare_runtime_assets.py`, на `SkiaSharp 3.119.4` + `SkiaSharp.NativeAssets.Linux`):
  - `icon` — 7-кадровый `.ico` (`16..256 px`), побитово детерминированный SHA-256 (`128 251` байт) и опциональное превью.
  - `runtime` — `--check` (**74/74** записей манифеста, **62/62** правил, 0 проблем), `--dry-run`, `--restore`, восстановление `KeepOriginal`, проверка `alpha bbox` (`VerifyResized`), опциональный `oxipng`-проход.
  - `resize` — масштабирование новых PNG (`Lanczos-3`, `premultiplied`/`straight`) с сохранением ancillary-чанков (`sRGB`, `gAMA`, `cHRM`, `iCCP`, `pHYs`, `sBIT`).
- **Количественное сравнение графики (C# vs эталон Pillow):** `98.59%–99.78%` каналов совпадают в пределах `<= 1/255`, `alpha bbox` совпадает попиксельно (`compass`: PSNR `53.25 dB`, `enso_classic`: `48.70 dB`, `03_hills`: `31.01 dB`, `AppIcon`: `32.30 dB`).
- **Исходники бренда в Git:** `tools/branding/source/KAGEYOMI-K-mark.png`, `KAGEYOMI-logo.png` (~90 КБ) и `tools/assets/runtime-assets.manifest.json` (40 КБ). Git LFS не требуется.
- **Сценарий нового разработчика:** в изолированном клоне без `KAGEYOMI-Asset-Workspace` и Python выполнены все 10 шагов (locked restore, Debug/Release, правка `Core` и `App`, генерация иконки/PNG/WAV, пересборка, запуск и публикация `win-x64` со `smoke-test`: `EXIT=0`, `Status=OK`).

---

## 7. Тестирование, статический анализ и CI/CD

- **Тесты (xUnit v3 + MTP v2, Release):** **584 / 584** (`App`: 425, `Core`: 99, `AudioTool`: 35, `Rendering`: 19, `AssetTool`: 6).
- **Стандартный анализ (`AnalysisLevel=latest`):** `0` ошибок, `0` предупреждений, `0` сообщений (`dotnet format style` и `analyzers --severity info` — exit 0).
- **Расширенный анализ (`AnalysisLevel=latest-recommended`):** **190** уникальных сообщений (`CA1707`: 180 в тестах — конвенция имен xUnit; `CA1001`: 8 задокументированных; `CA1051`: **0**; `CA1711`: 2 xUnit-маркера `[CollectionDefinition]`).
- **CI/CD:** добавление `SkiaSharp.NativeAssets.Linux 3.119.4` обеспечивает запуск `Kageyomi.AssetTool.Tests` на `ubuntu-latest` наряду с `windows-latest` в `.github/workflows/ci.yml`. *(Примечание: запуск GitHub Actions после отправки ветки будет выполнен при создании PR.)*

---

## 8. Итоговая статистика «до / после»

| Метрика | Относительно `804c5a8` | Относительно `merge-base` (`23745e6`) |
| --- | --- | --- |
| Коммиты | **72** | **93** |
| Diff (`git diff --shortstat`) | `249 files changed, 7 677(+), 10 530(-)` (**−2 853**) | `318 files changed, 10 404(+), 28 664(-)` (**−18 260**) |
| `src/` (production) | `151 files, +2 507 / −8 325` (**−5 818**) | — |
| `tests/` | `64 files, +2 222 / −1 198` (**+1 024**) | — |
| `tools/` | `30 files, +4 031 / −2 642` (**+1 389**) | — |
| Проектов `.csproj` | `8 → 11` (+`Bench`, `AssetTool`, `AssetTool.Tests`) | — |
| Записей `PackageVersion` | `10 → 12` | — |
| Отслеживаемых файлов | `447 → 447` | — |
| Размер отслеживаемых файлов | `36,78 МБ → 36,72 МБ` | — |
| C# LOC (`src/` + `tools/`) | **35 570** строк | — |
| C# LOC (`tests/`) | **17 133** строки | — |
| Публикация `win-x64` (regular) | **204,33 МБ**, smoke-test `EXIT=0`, `Status=OK` | — |
| Публикация `win-x64` (single-file) | `KAGEYOMI.exe`: **161,73 МБ** (всего **280,16 МБ**), smoke-test `EXIT=0`, `Status=OK` | — |
| Пробный merge с `origin/develop` (`d883c4e`) | **0 конфликтов**, Release **0/0**, **584/584** тестов | — |

---

## 9. Классификация документации

1. **Актуальная документация в Git (поддерживается для разработчиков):**
   - `README.md`, `CONTRIBUTING.md`, `CHANGELOG.md`, `THIRD_PARTY_NOTICES.md`
   - `docs/ARCHITECTURE.md`, `docs/GAME_DESIGN.md`, `docs/RELEASING.md`, **`docs/REFACTORING_REPORT.md`** (этот документ)
   - `tools/assets/README.md`, `tools/audio/README.md`
2. **Исторические инженерные и промежуточные материалы (оставлены локально вне Git):**
   - `ARCHITECTURAL_SIMPLIFICATION_AUDIT.md`, `TARGET_SIMPLIFIED_ARCHITECTURE.md`, `REFACTORING_ROADMAP.md`, `BEFORE_AFTER_CODE_EXAMPLES.md`, `CSHARP_CODE_QUALITY_REPORT.md`, `EXTENDED_CODE_QUALITY_AUDIT.md`, `FINAL_ZERO_DIAGNOSTICS_REPORT.md`, `ASSET_PIPELINE_MIGRATION_PLAN.md`, `ASSET_PIPELINE_MIGRATION_REPORT.md`, `WAVE15_FINAL_CLOSURE_AND_PR_SUMMARY.md`, `FINAL_PULL_REQUEST_DESCRIPTION.md`, CSV-реестры и прочие отчёты волн.
3. **Внешний необязательный архив (`KAGEYOMI-Asset-Workspace`):** сохранён нетронутым; не требуется для разработки, сборки, тестирования, подготовки новых ресурсов или публикации игры.

---

## 10. Оставшиеся ограничения и компромиссы

- **Три трека с ограниченной лицензией** (`Music/menu_theme.wav`, `Music/battle_theme.wav`, `Stingers/match_victory.wav` — Mahoroba Stock, WAFU Vol.63) нельзя хранить в публичном Git; они легально загружаются локально через `Kageyomi.AudioTool` (или заменяются свободными аналогами).
- **Исторический OpenCV-скрипт `prepare_assets.py`** и 16 сырых листов первичного синтеза главного меню не переносились; редактирование готовых слоёв выполняется напрямую в `src/Kageyomi.App/Assets/MainMenu/` (`1672×941`, RGBA PNG).
- **Форматы FLAC / AIFF** не декодируются встроенным `Kageyomi.AudioTool` (поддерживаются WAV, MP3, OGG); при использовании сторонних FLAC/AIFF требуется предварительная конвертация.
- **Lossless-перепаковка `oxipng`** остаётся опциональным внешним CLI-инструментом и не является обязательной зависимостью.
- **Бенчмарки памяти/FPS и времени старта:** в рамках финального закрытия Волны 15 повторно не перемерялись; профилирование выполняется отдельно через `tools/Kageyomi.Bench`.
