#!/usr/bin/env bash
# Подключать через source только в шаге тестов на Linux; не использовать сервер рабочего стола или WSLg.
set -euo pipefail
[[ ${GITHUB_ACTIONS:-} == true && ${RUNNER_OS:-} == Linux ]]
runtime=$(mktemp -d)
export PULSE_RUNTIME_PATH="$runtime"
unset PULSE_SERVER

stop_ci_pulse() {
    if [[ -f "$runtime/pid" ]]; then
        pulseaudio --kill
        timeout 10 bash -c 'while [[ -e "$PULSE_RUNTIME_PATH/pid" ]]; do sleep 0.1; done'
    fi
    rm -rf -- "$runtime"
}
trap stop_ci_pulse EXIT

# --start завершается после инициализации; сокет принадлежит только этому заданию.
pulseaudio --start --log-target=stderr --fail=yes --exit-idle-time=-1 -n \
    --load=module-native-protocol-unix --load="module-null-sink sink_name=kageyomi"
export PULSE_SERVER="unix:$runtime/native"
test -f "$runtime/pid"
pactl set-default-sink kageyomi
pactl get-default-sink | grep -Fx kageyomi
export KAGEYOMI_REQUIRE_AUDIO_DEVICE=1
