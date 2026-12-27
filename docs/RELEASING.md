# Версионирование и выпуск релизов

## Схема версионирования

Версия приложения KAGEYOMI следует [Semantic Versioning 2.0.0](https://semver.org/lang/ru/) (`MAJOR.MINOR.PATCH[-PRERELEASE]`).

- **Единый источник версии**: файл [`Directory.Build.props`](../Directory.Build.props) в корне репозитория (`VersionPrefix` и `VersionSuffix`).
- `AssemblyVersion` и `FileVersion` формируются как `$(VersionPrefix).0`.
- `InformationalVersion` (`ProductVersion` в свойствах `KAGEYOMI.exe`) формируется как `$(VersionPrefix)` либо `$(VersionPrefix)-$(VersionSuffix)`.
- Отдельные `.csproj`-файлы не дублируют номер версии.
- **Git-тег**: `v<версия>` (например, `v1.0.0`).
- **Pre-release vs Release**: версии `0.x.y` и любые версии с суффиксом предварительного выпуска (например, `-alpha.1`, `-beta.1`, `-rc.1`) автоматически публикуются как GitHub **Pre-release**. Стабильные версии начинаются с `1.0.0` без суффикса.

### Независимость от версий протокола и правил

Версия приложения **не связана** автоматически с:

- `NetworkProtocolConstants.ProtocolVersion` (`src/Kageyomi.Core/Multiplayer/NetworkContracts.cs`) — версия сетевого протокола LAN;
- `RulesetVersion` (`src/Kageyomi.Core/Multiplayer/NetworkContracts.cs`, `src/Kageyomi.Core/Results/MatchRecord.cs`) — версия правил симуляции.

Изменение версии приложения не должно менять эти значения, и наоборот — обновление `ProtocolVersion` или `RulesetVersion` выполняется только при несовместимом изменении протокола или правил боя.

## Модель ветвления

- `main` — опубликованные версии (только Merge Commit из `develop` или экстренные релизы).
- `develop` — основная интеграционная ветка разработки.
- `feature/*` — ветки отдельных задач.
- `release/vX.Y.Z` — временные ветки подготовки конкретного релиза, создаваемые от `develop`.

**Не используйте Squash Merge** при объединении `develop` в `main` — необходимо сохранять историю разработки. Опубликованная история не переписывается.

## Порядок выпуска новой версии

1. Создайте ветку `release/vX.Y.Z` от актуального `develop`. Если `main` содержит коммиты предыдущего релиза, которых ещё нет в `develop` (например, изменения `CHANGELOG.md` и `Directory.Build.props`), влейте `origin/main` в ветку релиза merge-коммитом, не переписывая историю.
2. Подготовьте версию:
   - обновите `VersionPrefix` (и при необходимости `VersionSuffix`) в `Directory.Build.props`;
   - перенесите изменения в `CHANGELOG.md` в секцию `## [X.Y.Z] - YYYY-MM-DD` и обновите ссылки сравнения внизу файла;
   - при необходимости актуализируйте `README.md` и `THIRD_PARTY_NOTICES.md`.
3. Выполните локальную проверку сборки, тестов и single-file публикации:
   ```powershell
   # 1. Получить локальные аудиоресурсы с ограниченной лицензией (не коммитятся)
   dotnet restore KAGEYOMI.slnx --locked-mode -p:ContinuousIntegrationBuild=true
   dotnet run --project tools/Kageyomi.AudioTool -c Release --no-restore
   # 2. Сборка, тесты и single-file публикация
   dotnet build KAGEYOMI.slnx --configuration Release --no-restore -p:RequireRestrictedAudio=true
   dotnet test KAGEYOMI.slnx --configuration Release --no-build
   dotnet publish src/Kageyomi.App/Kageyomi.App.csproj -p:PublishProfile=win-x64 --no-restore -p:ContinuousIntegrationBuild=true -o publish/stage
   ```
   Убедитесь, что в выходном каталоге находится ровно один файл `KAGEYOMI.exe` (без `.pdb` и `*Tests*`), а при запуске вне репозитория он имеет корректную версию в `VersionInfo`.
4. Отправьте `release/vX.Y.Z` в `origin` и откройте Release PR из `release/vX.Y.Z` непосредственно в `main` (промежуточное объединение в `develop` не требуется).
5. После прохождения CI и ревью объедините Release PR в `main` через **Merge Commit** (не Squash Merge).
6. На итоговом коммите `main` создайте аннотированный тег и отправьте его:
   ```powershell
   git checkout main
   git pull --ff-only origin main
   git tag -a vX.Y.Z -m "KAGEYOMI vX.Y.Z"
   git push origin vX.Y.Z
   ```
7. Дождитесь автоматической публикации GitHub Release workflow `.github/workflows/release.yml`:
   - сверит тег с версией в `Directory.Build.props`;
   - соберёт решение и запустит все тесты в `Release`;
   - соберёт Linux x64 через `bash tools/package-linux.sh`, проверит ELF, ярлык, контрольную сумму и запуск распакованной игры через Xvfb. В релиз входят также `KAGEYOMI-vX.Y.Z-linux-x64.tar.gz` и его `.sha256`. См. [порядок локальной проверки](CROSS_PLATFORM_SUPPORT.md).
   - опубликует автономный single-file `win-x64` (`KAGEYOMI.exe`), проверит, что он единственный файл в каталоге публикации (без `.pdb` и тестов), и сверит версию в `VersionInfo`;
   - подготовит артефакты `KAGEYOMI-vX.Y.Z-win-x64.exe`, `KAGEYOMI-vX.Y.Z-win-x64.exe.sha256` и `THIRD_PARTY_NOTICES.md` (имя формируется динамически из версии приложения);
   - создаст GitHub Release (или Pre-release для `0.x.y` / версий с суффиксом) с заметками из `CHANGELOG.md`.
8. Выполните обратную синхронизацию `main` в `develop`:
   ```powershell
   git checkout develop
   git merge origin/main
   git push origin develop
   ```
   (Если в `develop` не было новых коммитов — `git merge --ff-only origin/main`.)
9. Удалите завершённую ветку `release/vX.Y.Z` локально и в `origin`:
   ```powershell
   git branch -d release/vX.Y.Z
   git push origin --delete release/vX.Y.Z
   ```

## Ручная проверка workflow

Workflow `.github/workflows/release.yml` также поддерживает запуск через `workflow_dispatch`: в этом режиме выполняется сборка, тестирование, проверка и упаковка артефакта без создания GitHub Release.
