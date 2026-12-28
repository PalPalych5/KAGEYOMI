# Версионирование и выпуск релизов

## Схема версионирования

Версия приложения KAGEYOMI следует [Semantic Versioning 2.0.0](https://semver.org/lang/ru/) (`MAJOR.MINOR.PATCH[-PRERELEASE]`).

- **Единый источник версии**: файл [`Directory.Build.props`](../Directory.Build.props) в корне репозитория (`VersionPrefix` и `VersionSuffix`).
- `AssemblyVersion` и `FileVersion` формируются как `$(VersionPrefix).0`.
- `InformationalVersion` (`ProductVersion` в свойствах `KAGEYOMI.exe`) формируется как `$(VersionPrefix)` либо `$(VersionPrefix)-$(VersionSuffix)`.
- **Git-тег**: `v<версия>` (например, `v1.1.0`).
- **Pre-release vs Release**: версии `0.x.y` и любые версии с суффиксом предварительного выпуска публикуются как GitHub **Pre-release**.
- Версия приложения независима от `ProtocolVersion` и `RulesetVersion` в `src/Kageyomi.Core`.

## Модель ветвления

Используется следующая модель ветвления:

- `main` — ветка стабильной версии, готовая к выпуску.
- `develop` — постоянная ветка интеграции и предрелизной стабилизации.
- `feature/*`, `fix/*`, `refactor/*` — рабочие ветки под конкретную задачу, ответвляются от `develop` и вливаются в `develop` через Pull Request (Merge Commit).
- `release/vX.Y.Z` — релизные ветки при необходимости создаются из `develop` для финальной подготовки выпуска и вливаются в `main` (с последующей синхронизацией `develop`).
- Аннотированные теги `vX.Y.Z` ставятся непосредственно на итоговом коммите `main`.

## Порядок выпуска новой версии

1. Создайте релизную ветку `release/vX.Y.Z` от актуального `develop` (либо подготовьте изменения через рабочую ветку, влитую в `develop`):
   - обновите `VersionPrefix` (и при необходимости `VersionSuffix`) в `Directory.Build.props`;
   - перенесите изменения в `CHANGELOG.md` в секцию `## [X.Y.Z] - YYYY-MM-DD` и обновите ссылки сравнения внизу файла;
   - при необходимости актуализируйте `README.md` и `THIRD_PARTY_NOTICES.md`.
2. Выполните локальную проверку сборки, тестов и публикации (подробнее о Windows и Linux — в [CONTRIBUTING.md](../CONTRIBUTING.md)):
   ```bash
   dotnet restore KAGEYOMI.slnx --locked-mode -p:ContinuousIntegrationBuild=true
   dotnet run --project tools/Kageyomi.AudioTool -c Release --no-restore
   dotnet build KAGEYOMI.slnx --configuration Release --no-restore -p:RequireRestrictedAudio=true
   dotnet test --solution KAGEYOMI.slnx --configuration Release --no-build
   ```
3. Отправьте ветку в `origin` и откройте Pull Request в `main` (для обычных задач Pull Request открываются в `develop`).
4. Дождитесь зелёного прогона `CI` (Windows + Linux, Debug + Release, smoke-тесты) и, при необходимости, запустите вручную `Strict Audio Verification` (`workflow_dispatch`).
5. Влейте Pull Request в `main` через **Merge Commit**.
6. На итоговом коммите `main` создайте аннотированный тег и отправьте его:
   ```bash
   git checkout main
   git pull --ff-only origin main
   git tag -a vX.Y.Z -m "KAGEYOMI vX.Y.Z"
   git push origin vX.Y.Z
   ```
7. Workflow `.github/workflows/release.yml` автоматически:
   - сверит тег с `Directory.Build.props`;
   - соберёт решение и запустит тесты в `Release` с тремя ограниченными WAV;
   - соберёт и проверит `KAGEYOMI-vX.Y.Z-win-x64.exe` (`ProductVersion`, `FileVersion`, отсутствие `.pdb` и тестов, smoke-тест);
   - соберёт и проверит `KAGEYOMI-vX.Y.Z-linux-x64.tar.gz` (`tools/package-linux.sh`, `desktop-file-validate`, SHA-256, Xvfb smoke-тест);
   - создаст GitHub Release с артефактами Windows, Linux, их `.sha256`, `THIRD_PARTY_NOTICES.md` и заметками из `CHANGELOG.md`.
8. При необходимости синхронизируйте `develop` с `main` и удалите завершённую ветку задачи или релиза.

## Ручная проверка workflow

Workflow `.github/workflows/release.yml` поддерживает `workflow_dispatch`: в этом режиме выполняются сборка, тестирование, проверка и упаковка артефактов без создания GitHub Release.
