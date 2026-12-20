# KAGEYOMI

Пошаговый 2D-файтинг тактического формата с покадровой симуляцией боя. Написан на C# и Avalonia UI.

Текущая реализация — рабочий локальный цикл матча: главное меню, подготовка участников, бой (ходы `Шаг` и `Ожидание`) с HUD и передачей управления за одним компьютером, пауза, настройки, справочник «Как играть» и экран результатов с реваншем. Экраны LAN-матча и валидация адреса/порта подключены к сетевому слою (`ILanMatchConnector`). Боевые приёмы, прогноз в интерфейсе боя и полноценный повтор развиваются отдельными изменениями.

Решение — `KAGEYOMI.slnx`, исполняемый файл приложения — `KAGEYOMI.exe`. При первом запуске настройки из `%LOCALAPPDATA%\YomiLite\settings.json` копируются в `%LOCALAPPDATA%\Kageyomi\settings.json`; исходный файл сохраняется. В `settings.json` хранятся режим экрана, разметка арены, подписи действий и пять каналов громкости.

## Сборка, запуск и тесты

```powershell
dotnet build KAGEYOMI.slnx --configuration Release
dotnet run --project src/Kageyomi.App/Kageyomi.App.csproj --configuration Release
dotnet test KAGEYOMI.slnx --configuration Release
```

Диагностические режимы запускаются через аргументы приложения (результаты пишутся в указанный каталог): `--capture-menu`, `--capture-game-screens`, `--capture-lan-screens`, `--capture-settings`, `--verify-overlays`, `--verify-setup-live`. Диагностика использует отдельный временный файл настроек и возвращает код 1 при ошибке проверки.
