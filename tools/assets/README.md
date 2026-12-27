# Графические ресурсы и `tools/Kageyomi.AssetTool`

Автономный инструмент на .NET 11 и `SkiaSharp` (MIT) для подготовки, проверки и масштабирования графических ресурсов KAGEYOMI. Не является runtime-зависимостью игры и **не запускается** автоматически при обычной сборке.

Python и внешнее рабочее пространство `KAGEYOMI-Asset-Workspace` не требуются.

## Основные команды

```powershell
# Проверить все 74 записи манифеста и 62 правила размеров
dotnet run --project tools/Kageyomi.AssetTool -c Release -- runtime --check

# Собрать многокадровую иконку приложения (16..256 px) из tools/branding/source/KAGEYOMI-K-mark.png
dotnet run --project tools/Kageyomi.AssetTool -c Release -- icon `
  --output src/Kageyomi.App/Assets/AppIcon.ico `
  --preview-dir "$env:TEMP\kgy-icon-preview"

# Подготовить/масштабировать отдельный PNG (детерминированный Lanczos-3, сохранение PNG-чанков)
dotnet run --project tools/Kageyomi.AssetTool -c Release -- resize `
  --input path/to/source.png `
  --output src/Kageyomi.App/Assets/Arenas/MyArena/02_layer.png `
  --width 2560 --height 853 --resample premultiplied
```

## Параметры `runtime`

- `--check` — проверяет существование файлов, размеры, байты и SHA-256 всех записей `tools/assets/runtime-assets.manifest.json`.
- `--dry-run` — показывает план rightsizing без изменения файлов.
- `--restore` — восстанавливает оригиналы из `--backup-dir`.
- `--force` — разрешает обработку файлов, изменённых вне конвейера.

## Исходники бренда и главное меню

- `tools/branding/source/KAGEYOMI-K-mark.png` и `tools/branding/source/KAGEYOMI-logo.png` хранятся в основном репозитории.
- Лист васи для фона иконки используется напрямую из `src/Kageyomi.App/Assets/Ui/Paper/washi_sheet_settings.png`.
- Слои главного меню уже находятся в `src/Kageyomi.App/Assets/MainMenu/` в единой системе координат `1672×941` — для их правки достаточно любого графического редактора с сохранением прозрачного PNG (исторический одноразовый OpenCV-скрипт первичного синтеза не требуется).

## Тесты

```powershell
dotnet test --project tests/Kageyomi.AssetTool.Tests/Kageyomi.AssetTool.Tests.csproj -c Release
```
