# KAGEYOMI на Windows и Linux x64

## Чистая рабочая копия

Нужны Git и SDK .NET 11.0.101. SDK 11.0.100 выбирает ILLink.Tasks 11.0.0 вместо зафиксированного 11.0.1 (NU1004). Не регенерируйте lock-файлы для обхода ошибки. При установке SDK в ~/.dotnet добавьте в профиль оболочки `export DOTNET_ROOT="$HOME/.dotnet"` и `export PATH="$DOTNET_ROOT:$PATH"`.

На Ubuntu 24.04 установите библиотеки из [инструкции пользователя](../packaging/linux/README.md), а для диагностики и CI также Git, mesa-utils, pulseaudio-utils, x11-utils, xvfb, xauth, desktop-file-utils. Нужен работающий PulseAudio или pipewire-pulse. В WSLg достаточно штатного сервера. Не запускайте второй сервер поверх него. Используйте отдельный клон на ext4 в ~/src/KAGEYOMI. Для локальной ветки с неопубликованными коммитами замените URL путём к Windows-репозиторию и укажите --no-local -b feature/cross-platform-support. Не переносите bin, obj и настройки пользователя.

```bash
git clone https://github.com/PalPalych5/KAGEYOMI.git ~/src/KAGEYOMI
cd ~/src/KAGEYOMI
dotnet restore KAGEYOMI.slnx --locked-mode
dotnet build KAGEYOMI.slnx -c Debug --no-restore
dotnet test --solution KAGEYOMI.slnx -c Debug --no-build
dotnet build KAGEYOMI.slnx -c Release --no-restore
dotnet test --solution KAGEYOMI.slnx -c Release --no-build
dotnet run --project src/Kageyomi.App -c Release --no-build
```

Симуляция находится в src/Kageyomi.Core. Интерфейс Avalonia и его модели находятся в src/Kageyomi.App. После изменений повторите сборку и соответствующие тесты. Подготовка графики и звука описана в [CONTRIBUTING](../CONTRIBUTING.md). Для обычной разработки допускается KGY001 с отсутствующими тремя записями. Для дистрибутива обязательны все три локальных WAV, соответствующие runtime.sha256 в tools/audio/restricted-audio.manifest.json. Не добавляйте их в Git, CI-кэш или архив отдельными файлами. Соблюдайте [условия использования и атрибуцию](../THIRD_PARTY_NOTICES.md).

## Окно и графика

Avalonia выбирает реализацию платформы через UsePlatformDetect. Для Linux проверяйте X11 или XWayland. Наличие WAYLAND_DISPLAY само по себе не доказывает использование нативного Wayland. Для WSLg проверьте `echo "$DISPLAY $PULSE_SERVER"`, `glxinfo -B` и `pactl list short sinks`. Если виден llvmpipe при доступном /dev/dxg, проверьте выбор драйвера только для данного процесса.

```bash
env LD_LIBRARY_PATH=/usr/lib/wsl/lib GALLIUM_DRIVER=d3d12 glxinfo -B
env LD_LIBRARY_PATH=/usr/lib/wsl/lib GALLIUM_DRIVER=d3d12 ./KAGEYOMI
```

Не задавайте эти переменные для всех Linux-систем. На обычной машине выбор драйвера оставьте Mesa. Проверьте масштабирование, полноэкранный режим, возврат к окну, кириллицу, ввод и перезапуск после изменения настроек в пользовательской сессии.

## Звук и жизненный цикл

GameAudioDirector в фоновой задаче открывает IAudioOutput. Репозиторий клипов удерживает декодированный PCM, AudioMixer обрабатывает голоса, паузу, громкость и переходы. Контракт на выходе — два чередующихся канала S16LE, 44 100 Гц. Windows сохраняет WaveOutAudioOutput. Linux загружает системную libpulse-simple.so.0 (в Ubuntu пакет libpulse0). Нативные зависимости PulseAudio не упаковываются в single-file. Для неизвестных платформ остаётся NullAudioOutput. При отсутствии библиотеки или сервера TryStart возвращает false, директор продолжает работу без звука.

PulseAudioOutput запрашивает 40 мс буферизации и формирует по 441 кадру в одном повторно используемом буфере стека. Это целевой размер очереди, не измеренная задержка до динамика. Блокирующая запись задаёт темп отдельного потока. Она не удерживает блокировку микшера. После старта только этот поток освобождает pa_simple в finally. Dispose выставляет флаг остановки без ожидания драйвера. При зависшем сервере освобождение откладывается до возврата записи, при потере сервера автоматического переоткрытия нет. Сервер выбирает устройство и маршрутизирует поток. Для CI задайте KAGEYOMI_REQUIRE_AUDIO_DEVICE=1 после создания виртуального выхода. Тест требует больше одного стартового буфера. Виртуальный выход не подтверждает слышимость.

## Сборка дистрибутива

После locked restore на соответствующей ОС выполните одну из команд.

```bash
dotnet publish src/Kageyomi.App -c Release --no-restore -p:PublishProfile=win-x64 -o publish/stage
bash tools/package-linux.sh
```

На Linux проверьте полученный архив в новом каталоге из корня проекта.

```bash
(cd publish && sha256sum -c *.tar.gz.sha256)
stage=$(mktemp -d)
tar -xzf publish/KAGEYOMI-v*-linux-x64.tar.gz -C "$stage"
desktop-file-validate "$stage/KAGEYOMI/KAGEYOMI.desktop"
bash .github/scripts/smoke-linux.sh "$stage/KAGEYOMI"
"$stage/KAGEYOMI/KAGEYOMI"
```

Для нескольких версий укажите точное имя архива. Среда .NET включена, системные библиотеки остаются обязательными. Для распаковки native-библиотек нужен доступный для записи и загрузки кода каталог. Тест CI без закрытых треков разрешён только в выделенном временном каталоге с явным импортом SmokePublish.targets. Релизная сборка этот файл не импортирует. Архив tar.gz сохраняет режим исполнения и не требует [FUSE для AppImage](https://docs.appimage.org/user-guide/troubleshooting/fuse.html).

## Сеть и приёмка

При проверке Windows ↔ WSL используйте доступный адрес гостя из hostname -I или перенаправление localhost, если оно доступно. Соединения с другой физической машины через NAT проверяются отдельно. Фиксируйте адрес, порт и сторону подключения. Проверьте одинаковые решения, итог боя, согласованный реванш, штатное отключение и новую сессию. При встречном закрытии Linux может возвращать EPIPE при отправке финального уведомления. Только на этом пути SocketError.Shutdown внутри IOException считается штатным завершением.

## Возможный порт macOS

Сохранить IAudioOutput и добавить CoreAudio либо проверенный кроссплатформенный вывод с готовыми библиотеками для Apple Silicon. PulseAudio не является штатной службой macOS. Нужны osx-arm64 и при наличии спроса osx-x64, проверка всех native-зависимостей, .app с Info.plist и иконкой, подпись, notarization и проверка Gatekeeper, Retina, звука, LAN и выхода на реальном Mac.
