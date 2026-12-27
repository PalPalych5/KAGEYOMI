# KAGEYOMI для Linux x64

Распакуйте архив в доступную для запуска папку и выполните `./KAGEYOMI`
в каталоге с этим файлом. Среда .NET входит в поставку. Для распаковки
нативных библиотек требуется доступная для записи папка `$HOME/.net`.

Нужен графический сеанс X11 или Wayland с XWayland. Для звука используйте
PulseAudio или совместимый сервер PipeWire. В Ubuntu 24.04 необходимые
клиентские библиотеки можно установить командой

```sh
sudo apt install libicu74 libssl3t64 libfontconfig1 libice6 libsm6 libx11-6 libxext6 libxrender1 libxrandr2 libxi6 libxcursor1 libgl1 libgl1-mesa-dri libpulse0 fonts-dejavu-core
```

Для добавления игры в меню приложений выполните в этом каталоге

```sh
install -Dm755 KAGEYOMI "$HOME/.local/bin/KAGEYOMI"
install -Dm644 KAGEYOMI.png "$HOME/.local/share/icons/hicolor/256x256/apps/KAGEYOMI.png"
install -Dm644 KAGEYOMI.desktop "$HOME/.local/share/applications/KAGEYOMI.desktop"
install -Dm644 THIRD_PARTY_NOTICES.md "$HOME/.local/share/doc/KAGEYOMI/THIRD_PARTY_NOTICES.md"
```

Убедитесь, что `$HOME/.local/bin` входит в `PATH` графического сеанса.
После первого создания этой папки в Ubuntu может потребоваться повторный вход.

Проверка Linux x64 выполнена в CI, WSL2/WSLg (Ubuntu 24.04) и Xvfb;
полная приёмка на нативном десктопе Linux ещё не выполнена.
