#!/usr/bin/env -S uv run --script
# /// script
# requires-python = ">=3.12"
# dependencies = [
#   "numpy==2.5.5",
#   "scipy==1.18.1",
#   "soundfile==0.14.0",
#   "imageio-ffmpeg==0.8.2",
# ]
# ///
"""Получает утверждённые треки с ограниченной лицензией из официальных источников
и подготавливает локальные runtime-WAV для сборки KAGEYOMI.

Исходные аудиофайлы Mahoroba Stock и WAFU Sound Works нельзя распространять
через публичный репозиторий, поэтому в Git хранятся только этот скрипт и
restricted-audio.manifest.json (метаданные, лицензии, SHA-256 и правила
подготовки). Сами исходники скачиваются в игнорируемый каталог
`design-workspace/audio/restricted-source`, а готовые WAV-файлы — в
игнорируемые пути `src/Kageyomi.App/Assets/Audio/...`, откуда их забирает
AvaloniaResource при сборке.

Примеры:
  uv run tools/audio/fetch_restricted_audio.py
  uv run tools/audio/fetch_restricted_audio.py --check
  uv run tools/audio/fetch_restricted_audio.py --write-manifest
"""

from __future__ import annotations

import argparse
import hashlib
import http.client
import http.cookiejar
import io
import json
import os
import re
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request
import zipfile
import zlib
from dataclasses import dataclass, replace
from pathlib import Path
from typing import Any, Callable, TypeVar

import imageio_ffmpeg
import numpy as np
import soundfile as sf

import prepare_audio_assets as prep


REPO_ROOT = Path(__file__).resolve().parents[2]
DEFAULT_OUTPUT_DIR = REPO_ROOT / "src" / "Kageyomi.App" / "Assets" / "Audio"
DEFAULT_SOURCE_DIR = REPO_ROOT / "design-workspace" / "audio" / "restricted-source"
DEFAULT_MANIFEST = REPO_ROOT / "tools" / "audio" / "restricted-audio.manifest.json"

DOWNLOAD_MAX_ATTEMPTS = 3
DOWNLOAD_RETRY_BASE_DELAY_SECONDS = 1.0
DOWNLOAD_TIMEOUT_SECONDS = 180
ITCH_DOWNLOAD_TIMEOUT_SECONDS = 300
DOWNLOAD_CHUNK_SIZE = 1024 * 128
HTTP_USER_AGENT = "KAGEYOMI-audio-fetch/1.0 (+https://github.com/PalPalych5/KAGEYOMI)"

MAHOROBA_CREDIT = "音楽：音ノ庵（OTO NO IORI）　https://stock.st-mahoroba.com/"
MAHOROBA_LICENSE = "Mahoroba Stock Free License (credit required; no standalone redistribution)"
MAHOROBA_TERMS_URL = "https://stock.st-mahoroba.com/en/terms-of-use/"
MAHOROBA_TERMS_NOTE = (
    "Разрешается использование в играх (коммерческих и некоммерческих) при указании "
    "авторства; запрещены перераспространение самих аудиофайлов, их продажа и "
    "распространение в виде, допускающем отдельное скачивание трека."
)

WAFU_LICENSE = "WAFU Sound Works Royalty-Free License (no standalone redistribution)"
WAFU_LICENSE_URL = (
    "https://wafusoundworks.itch.io/wafu-vol63-japanese-idle-desktop-pet-music-pack"
)
WAFU_CREDIT = "Music: WAFU Sound Works — https://wafusoundworks.itch.io/"
WAFU_TERMS_NOTE = (
    "Разрешается бессрочное использование в играх и другом ПО, включая коммерческие "
    "проекты, изменение и зацикливание; указание авторства не обязательно. Запрещены "
    "перепродажа/перераспространение/сублицензирование самих аудиофайлов как отдельного "
    "аудио, загрузка на стриминговые платформы и обучение ИИ."
)

SPECS: list[dict[str, Any]] = [
    {
        "output": "Music/menu_theme.wav",
        "kind": "music",
        "distribution": "local-build-only",
        "transform": (
            "Официальный MP3 бесплатной версии, стерео 44.1→22.05 кГц, 2-секундный "
            "equal-power кроссфейд петли, нормализация до RMS −20 dBFS, PCM 16-bit WAV."
        ),
        "source": {
            "kind": "http",
            "title": "杉の朝霧 / Morning mist over cedar trees",
            "author": "音ノ庵 (OTO NO IORI) / Mahoroba Stock",
            "pageUrl": "https://stock.st-mahoroba.com/en/cedar-morning-mist/",
            "downloadUrl": "https://stock.st-mahoroba.com/en/?sdm_process_download=1&download_id=919",
            "fallbackUrls": [
                "https://stock.st-mahoroba.com/wp-content/uploads/2026/11/%E6%9D%89%E3%81%AE%E6%9C%9D%E9%9C%A7.mp3"
            ],
            "fileName": "mahoroba_morning_mist.mp3",
            "format": "mp3",
            "bytes": 4918334,
            "sha256": "b50b883252dcb1fa798bb7eb40f814563958e7a5d228a479af481778d3e6945d",
            "license": MAHOROBA_LICENSE,
            "licenseUrl": MAHOROBA_TERMS_URL,
            "credit": MAHOROBA_CREDIT,
            "termsNote": MAHOROBA_TERMS_NOTE,
        },
        "prep": {
            "type": "music_loop",
            "channels": 2,
            "sampleRate": 22050,
            "loopFadeSeconds": 2.0,
            "targetRmsDb": -20.0,
            "maxPeakDb": -1.5,
        },
    },
    {
        "output": "Music/battle_theme.wav",
        "kind": "music",
        "distribution": "local-build-only",
        "transform": (
            "Официальный MP3 бесплатной версии, стерео 44.1→22.05 кГц, 1.5-секундный "
            "equal-power кроссфейд петли, нормализация до RMS −20 dBFS, PCM 16-bit WAV."
        ),
        "source": {
            "kind": "http",
            "title": "陰陽対峙 / Yin and Yang Confrontation",
            "author": "音ノ庵 (OTO NO IORI) / Mahoroba Stock",
            "pageUrl": "https://stock.st-mahoroba.com/en/inyo-taiji/",
            "downloadUrl": "https://stock.st-mahoroba.com/en/?sdm_process_download=1&download_id=494",
            "fallbackUrls": [
                "https://stock.st-mahoroba.com/wp-content/uploads/2026/11/%E9%99%B0%E9%99%BD%E5%AF%BE%E5%B3%99.mp3"
            ],
            "fileName": "mahoroba_yinyang_confrontation.mp3",
            "format": "mp3",
            "bytes": 6339604,
            "sha256": "205242b475510421fd1eea2fd5fc58ea763d4a37bdb483f3dfa5031115bf7720",
            "license": MAHOROBA_LICENSE,
            "licenseUrl": MAHOROBA_TERMS_URL,
            "credit": MAHOROBA_CREDIT,
            "termsNote": MAHOROBA_TERMS_NOTE,
        },
        "prep": {
            "type": "music_loop",
            "channels": 2,
            "sampleRate": 22050,
            "loopFadeSeconds": 1.5,
            "targetRmsDb": -20.0,
            "maxPeakDb": -1.5,
        },
    },
    {
        "output": "Stingers/match_victory.wav",
        "kind": "sfx",
        "distribution": "local-build-only",
        "transform": (
            "Декодирование OGG через FFmpeg (f32le, imageio-ffmpeg 0.8.2) для одинакового "
            "результата на Windows и Linux; моно 48→44.1 кГц, обрезка тишины, "
            "короткие краевые фейды, пик −3 dBFS, PCM 16-bit WAV."
        ),
        "source": {
            "kind": "itch_free_pack",
            "title": "Otsukare (WAFU Vol.63 — Stay As Long As You Like)",
            "author": "WAFU Sound Works",
            "pageUrl": WAFU_LICENSE_URL,
            "downloadUrl": WAFU_LICENSE_URL,
            "packUrl": "https://wafusoundworks.itch.io/wafu-vol63-japanese-idle-desktop-pet-music-pack",
            "fileName": "wafu_vol63_ogg.zip",
            "archiveBytes": 116201572,
            "archiveMember": "OGG/Stingers/Cue_Otsukare_01.ogg",
            "archiveMemberBytes": 81609,
            "sha256": "ac4eb7231b33784d9db5b72c901d56496b816f630b29c02b193b2cd4e5d37175",
            "license": WAFU_LICENSE,
            "licenseUrl": WAFU_LICENSE_URL,
            "credit": WAFU_CREDIT,
            "termsNote": WAFU_TERMS_NOTE,
        },
        "prep": {
            "type": "sfx",
            "channels": 1,
            "sampleRate": 44100,
            "peakDb": -3.0,
        },
    },
]


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def download_bytes(url: str, *, timeout: int = 120) -> bytes:
    request = urllib.request.Request(
        url,
        headers={
            "User-Agent": "KAGEYOMI-audio-fetch/1.0 (+https://github.com/PalPalych5/KAGEYOMI)",
        },
    )
    with urllib.request.urlopen(request, timeout=timeout) as response:
        return response.read()


@dataclass(frozen=True)
class FetchDiagnostics:
    attempt: int
    status: int | None = None
    final_url: str | None = None
    content_type: str | None = None
    content_length: int | None = None
    size: int | None = None
    sha256: str | None = None
    expected_sha256: str | None = None
    archive_member: str | None = None
    archive_member_size: int | None = None
    archive_member_sha256: str | None = None
    content_summary: str | None = None


class FetchFailure(RuntimeError):
    def __init__(
        self,
        reason: str,
        diagnostics: FetchDiagnostics,
        *,
        retryable: bool = True,
    ) -> None:
        super().__init__(reason)
        self.reason = reason
        self.diagnostics = diagnostics
        self.retryable = retryable

    def describe(self) -> str:
        details: list[str] = []
        diagnostics = self.diagnostics
        if diagnostics.status is not None:
            details.append(f"status={diagnostics.status}")
        if diagnostics.final_url:
            details.append(f"final_url={_redact_url(diagnostics.final_url)}")
        if diagnostics.content_type is not None:
            content_type = _sanitize_log_value(diagnostics.content_type)
            details.append(f"content_type={content_type or '<empty>'}")
        if diagnostics.content_length is not None:
            details.append(f"content_length={diagnostics.content_length}")
        if diagnostics.size is not None:
            details.append(f"size={diagnostics.size}")
        if diagnostics.sha256:
            details.append(f"sha256={diagnostics.sha256}")
        if diagnostics.expected_sha256:
            details.append(f"expected_sha256={diagnostics.expected_sha256}")
        if diagnostics.archive_member:
            details.append(
                f"member={_sanitize_log_value(diagnostics.archive_member)}"
            )
        if diagnostics.archive_member_size is not None:
            details.append(f"member_size={diagnostics.archive_member_size}")
        if diagnostics.archive_member_sha256:
            details.append(f"member_sha256={diagnostics.archive_member_sha256}")
        if diagnostics.content_summary:
            details.append(
                f"summary={_sanitize_log_value(diagnostics.content_summary)}"
            )
        suffix = f"; {', '.join(details)}" if details else ""
        return f"{self.reason}{suffix}"


AttemptResult = TypeVar("AttemptResult")


def _sanitize_log_value(value: str, *, limit: int = 240) -> str:
    sanitized = re.sub(r"[\x00-\x1f\x7f]+", " ", value).strip()
    if len(sanitized) > limit:
        return sanitized[: limit - 3] + "..."
    return sanitized


def _redact_url(url: str) -> str:
    try:
        parts = urllib.parse.urlsplit(url)
    except ValueError:
        return _sanitize_log_value(url)
    netloc = parts.netloc.rsplit("@", 1)[-1]
    query = parts.query
    if query:
        try:
            pairs = urllib.parse.parse_qsl(query, keep_blank_values=True)
        except ValueError:
            pairs = [("", "")]
        sensitive_markers = (
            "token",
            "secret",
            "signature",
            "credential",
            "password",
            "session",
            "auth",
            "key",
        )
        if any(
            name.lower().startswith("x-amz-")
            or any(marker in name.lower() for marker in sensitive_markers)
            or len(value) > 80
            for name, value in pairs
        ):
            query = "<redacted>"
    return urllib.parse.urlunsplit((parts.scheme, netloc, parts.path, query, ""))


def _summarize_html_file(path: Path, *, limit: int = 180) -> str | None:
    try:
        with path.open("rb") as stream:
            data = stream.read(64 * 1024)
    except OSError:
        return None
    if not data:
        return None
    head = data[:1024].lstrip().lower()
    if b"<html" not in head and not head.startswith(b"<!doctype html"):
        return None
    text = data.decode("utf-8", "replace")
    title_match = re.search(r"<title[^>]*>(.*?)</title>", text, re.I | re.S)
    title = (
        _sanitize_log_value(re.sub(r"<[^>]+>", " ", title_match.group(1)))
        if title_match
        else ""
    )
    body = re.sub(
        r"<(script|style|noscript)\b[^>]*>.*?</\1>",
        " ",
        text,
        flags=re.I | re.S,
    )
    body = _sanitize_log_value(re.sub(r"<[^>]+>", " ", body))
    summary = f"title={title}; text={body}" if title else f"text={body}"
    return _sanitize_log_value(summary, limit=limit) or None


def _parse_content_length(headers: Any) -> int | None:
    if headers is None:
        return None
    value = headers.get("Content-Length")
    if value is None:
        return None
    try:
        length = int(str(value).strip())
    except (TypeError, ValueError):
        return None
    return length if length >= 0 else None


def _status_is_retryable(status: int) -> bool:
    return status in {408, 425, 429} or 500 <= status <= 599


def _new_temp_path(destination: Path) -> Path:
    destination.parent.mkdir(parents=True, exist_ok=True)
    fd, name = tempfile.mkstemp(
        prefix=f".{destination.name}.",
        suffix=".part",
        dir=destination.parent,
    )
    os.close(fd)
    return Path(name)


def _publish_temp_file(temp_path: Path, destination: Path) -> None:
    try:
        os.replace(temp_path, destination)
    finally:
        temp_path.unlink(missing_ok=True)


def _run_with_retries(
    operation: str,
    attempt_fn: Callable[[int], AttemptResult],
) -> AttemptResult:
    last_failure: FetchFailure | None = None
    attempts_made = 0
    for attempt in range(1, DOWNLOAD_MAX_ATTEMPTS + 1):
        attempts_made = attempt
        try:
            result = attempt_fn(attempt)
            if attempt > 1:
                print(
                    f"Attempt {attempt}/{DOWNLOAD_MAX_ATTEMPTS} succeeded for {operation}.",
                    file=sys.stderr,
                )
            return result
        except FetchFailure as failure:
            last_failure = failure
            print(
                f"Attempt {attempt}/{DOWNLOAD_MAX_ATTEMPTS} failed for {operation}: "
                f"{failure.describe()}",
                file=sys.stderr,
            )
            if not failure.retryable or attempt >= DOWNLOAD_MAX_ATTEMPTS:
                break
            delay = DOWNLOAD_RETRY_BASE_DELAY_SECONDS * (2 ** (attempt - 1))
            print(f"Retrying {operation} in {delay:.1f}s ...", file=sys.stderr)
            time.sleep(delay)
    assert last_failure is not None
    raise RuntimeError(
        f"Failed to fetch {operation} after {attempts_made} attempt(s): "
        f"{last_failure.describe()}"
    ) from last_failure


def _download_url_to_file(
    url: str,
    destination: Path,
    *,
    timeout: float,
    attempt: int,
) -> FetchDiagnostics:
    diagnostics = FetchDiagnostics(attempt=attempt, final_url=url)
    digest = hashlib.sha256()
    bytes_read = 0
    request = urllib.request.Request(
        url,
        headers={"User-Agent": HTTP_USER_AGENT},
    )
    try:
        with urllib.request.urlopen(request, timeout=timeout) as response:
            status = getattr(response, "status", None)
            if status is None:
                status = response.getcode()
            diagnostics = replace(
                diagnostics,
                status=status,
                final_url=response.geturl(),
                content_type=response.headers.get("Content-Type"),
                content_length=_parse_content_length(response.headers),
            )
            if status != 200:
                raise FetchFailure(f"unexpected HTTP status {status}", diagnostics)
            with destination.open("wb") as out:
                while True:
                    chunk = response.read(DOWNLOAD_CHUNK_SIZE)
                    if not chunk:
                        break
                    out.write(chunk)
                    digest.update(chunk)
                    bytes_read += len(chunk)
                out.flush()
                os.fsync(out.fileno())
            summary = _summarize_html_file(destination)
            diagnostics = replace(
                diagnostics,
                size=bytes_read,
                sha256=digest.hexdigest(),
                content_summary=summary,
            )
            return diagnostics
    except FetchFailure:
        raise
    except urllib.error.HTTPError as error:
        headers = error.headers
        diagnostics = replace(
            diagnostics,
            status=error.code,
            final_url=error.geturl(),
            content_type=headers.get("Content-Type") if headers is not None else None,
            content_length=_parse_content_length(headers),
            size=bytes_read if bytes_read else None,
            sha256=digest.hexdigest() if bytes_read else None,
        )
        try:
            error.close()
        except Exception:
            pass
        raise FetchFailure(
            f"HTTP status {error.code}: {_sanitize_log_value(str(error.reason))}",
            diagnostics,
            retryable=_status_is_retryable(error.code),
        ) from error
    except urllib.error.URLError as error:
        reason = getattr(error, "reason", error)
        diagnostics = replace(
            diagnostics,
            final_url=getattr(error, "url", None) or url,
            size=bytes_read if bytes_read else None,
            sha256=digest.hexdigest() if bytes_read else None,
        )
        raise FetchFailure(
            f"network error: "
            f"{_sanitize_log_value(f'{type(reason).__name__}: {reason}')}",
            diagnostics,
            retryable=True,
        ) from error
    except (http.client.HTTPException, TimeoutError, ConnectionError) as error:
        diagnostics = replace(
            diagnostics,
            size=bytes_read if bytes_read else None,
            sha256=digest.hexdigest() if bytes_read else None,
        )
        raise FetchFailure(
            f"network error: "
            f"{_sanitize_log_value(f'{type(error).__name__}: {error}')}",
            diagnostics,
            retryable=True,
        ) from error


def _validate_response_metadata(
    diagnostics: FetchDiagnostics,
    *,
    expected_bytes: int | None = None,
) -> None:
    if (
        diagnostics.content_length is not None
        and diagnostics.size is not None
        and diagnostics.size != diagnostics.content_length
    ):
        raise FetchFailure(
            f"Content-Length mismatch: declared {diagnostics.content_length}, "
            f"received {diagnostics.size}",
            diagnostics,
        )
    if expected_bytes is not None and diagnostics.size != expected_bytes:
        raise FetchFailure(
            f"unexpected size: expected {expected_bytes}, got {diagnostics.size}",
            diagnostics,
        )


def _validate_mp3_file(path: Path, diagnostics: FetchDiagnostics) -> None:
    try:
        info = sf.info(str(path))
    except Exception as error:
        raise FetchFailure(
            f"downloaded resource is not a valid MP3: "
            f"{_sanitize_log_value(f'{type(error).__name__}: {error}')}",
            diagnostics,
        ) from error
    if (
        "MP3" not in str(info.format).upper()
        or info.channels <= 0
        or info.samplerate <= 0
        or info.frames <= 0
    ):
        raise FetchFailure(
            "downloaded resource has unexpected audio format: "
            f"format={info.format}, channels={info.channels}, "
            f"sample_rate={info.samplerate}",
            diagnostics,
        )


def _validate_source_format(
    path: Path,
    diagnostics: FetchDiagnostics,
    source: dict[str, Any],
) -> None:
    source_format = str(
        source.get("format")
        or Path(str(source.get("fileName", ""))).suffix.lstrip(".")
    ).lower()
    if source_format == "mp3":
        _validate_mp3_file(path, diagnostics)
        return
    raise ValueError(f"Unsupported source format: {source_format!r}")


def _cached_http_source_status(
    path: Path,
    source: dict[str, Any],
) -> tuple[bool, str]:
    actual_sha = sha256_file(path)
    actual_size = path.stat().st_size
    expected_bytes = source.get("bytes")
    if actual_sha != source["sha256"]:
        return False, f"size={actual_size}, sha256={actual_sha}"
    if expected_bytes is not None and actual_size != expected_bytes:
        return False, f"size={actual_size}, expected_size={expected_bytes}"
    return True, ""


def ensure_http_source(
    entry: dict[str, Any],
    source_dir: Path,
    *,
    timeout: float = DOWNLOAD_TIMEOUT_SECONDS,
) -> Path:
    source = entry["source"]
    destination = source_dir / source["fileName"]
    expected = source["sha256"]
    expected_bytes = source.get("bytes")
    if destination.is_file():
        cached_ok, cached_details = _cached_http_source_status(destination, source)
        if cached_ok:
            return destination
        print(
            f"Cached source {destination.name} is invalid ({cached_details}); "
            "redownloading.",
            file=sys.stderr,
        )
    primary_url = source["downloadUrl"]
    fallback_urls: list[str] = []
    for candidate in source.get("fallbackUrls", []) or []:
        if (
            isinstance(candidate, str)
            and candidate
            and candidate != primary_url
            and candidate not in fallback_urls
        ):
            fallback_urls.append(candidate)
    source_urls = [primary_url, *fallback_urls]
    print(
        f"Downloading {source['title']} from "
        f"{_redact_url(primary_url)} ..."
    )
    operation = str(entry.get("output") or source["fileName"])

    for source_index, source_url in enumerate(source_urls):
        if source_index > 0:
            print(
                f"Primary source failed for {operation}; trying fallback source "
                f"{source_index}/{len(fallback_urls)}: "
                f"{_redact_url(source_url)} ...",
                file=sys.stderr,
            )

        def attempt(attempt_number: int, url: str = source_url) -> Path:
            temp_path = _new_temp_path(destination)
            try:
                diagnostics = _download_url_to_file(
                    url,
                    temp_path,
                    timeout=timeout,
                    attempt=attempt_number,
                )
                _validate_response_metadata(
                    diagnostics,
                    expected_bytes=expected_bytes,
                )
                _validate_source_format(temp_path, diagnostics, source)
                if diagnostics.sha256 != expected:
                    raise FetchFailure(
                        "SHA-256 mismatch",
                        replace(diagnostics, expected_sha256=expected),
                    )
                return temp_path
            except BaseException:
                temp_path.unlink(missing_ok=True)
                raise

        try:
            temp_path = _run_with_retries(operation, attempt)
            _publish_temp_file(temp_path, destination)
            if source_index > 0:
                print(
                    f"Fallback source succeeded for {operation}: "
                    f"final_url={_redact_url(source_url)}",
                    file=sys.stderr,
                )
            return destination
        except RuntimeError:
            if source_index >= len(source_urls) - 1:
                raise
    raise AssertionError("Unreachable")


class ItchResponseError(RuntimeError):
    """Ожидаемая ошибка структуры ответа itch.io, допускающая повтор загрузки."""


_ITCH_MIRROR_HOST = re.compile(
    r"^itchio-mirror\.[a-z0-9]+\.r2\.cloudflarestorage\.com$"
)


def _is_allowed_itch_host(hostname: str) -> bool:
    host = hostname.rstrip(".").lower()
    if host == "itch.io" or host.endswith(".itch.io"):
        return True
    if host == "itch.zone" or host.endswith(".itch.zone"):
        return True
    return _ITCH_MIRROR_HOST.fullmatch(host) is not None


def _extract_itch_url(response: Any, *, stage: str, attempt: int) -> str:
    diagnostics = FetchDiagnostics(attempt=attempt)
    if not isinstance(response, dict):
        raise FetchFailure(
            f"itch.io {stage} response is not a JSON object",
            diagnostics,
            retryable=True,
        )
    if "url" not in response:
        raise FetchFailure(
            f"itch.io {stage} response is missing 'url'",
            diagnostics,
            retryable=True,
        )
    value = response["url"]
    if not isinstance(value, str) or not value.strip():
        raise FetchFailure(
            f"itch.io {stage} response has empty or non-string 'url'",
            diagnostics,
            retryable=True,
        )
    url = value.strip()
    if any(character.isspace() or ord(character) < 0x20 or ord(character) == 0x7F for character in url):
        raise FetchFailure(
            f"itch.io {stage} response has invalid 'url'",
            diagnostics,
            retryable=True,
        )
    try:
        parts = urllib.parse.urlsplit(url)
        _ = parts.port
    except ValueError:
        raise FetchFailure(
            f"itch.io {stage} response has invalid 'url'",
            diagnostics,
            retryable=True,
        ) from None
    host = (parts.hostname or "").rstrip(".").lower()
    if (
        parts.scheme.lower() not in {"http", "https"}
        or not host
        or parts.username is not None
        or parts.password is not None
        or not _is_allowed_itch_host(host)
    ):
        raise FetchFailure(
            f"itch.io {stage} response has invalid or untrusted 'url'",
            diagnostics,
            retryable=True,
        )
    return url


def _open_itch_session(pack_url: str) -> tuple[urllib.request.OpenerDirector, str, str]:
    cookie_jar = http.cookiejar.CookieJar()
    opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(cookie_jar))
    opener.addheaders = [
        (
            "User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) KAGEYOMI-audio-fetch/1.0",
        )
    ]
    purchase_url = pack_url.rstrip("/") + "/purchase"
    with opener.open(purchase_url, timeout=60) as response:
        purchase_html = response.read().decode("utf-8", "replace")
    csrf_match = re.search(r'name="csrf_token"[^>]*value="([^"]+)"', purchase_html)
    if csrf_match is None:
        csrf_match = re.search(r'value="([^"]+)"[^>]*name="csrf_token"', purchase_html)
    if csrf_match is None:
        raise ItchResponseError("itch.io CSRF token not found")
    return opener, purchase_url, csrf_match.group(1)


def _itch_post_json(
    opener: urllib.request.OpenerDirector,
    url: str,
    csrf_token: str,
    *,
    referer: str,
) -> Any:
    data = urllib.parse.urlencode({"csrf_token": csrf_token}).encode("ascii")
    request = urllib.request.Request(
        url,
        data=data,
        method="POST",
        headers={
            "Content-Type": "application/x-www-form-urlencoded",
            "Referer": referer,
            "Origin": "https://wafusoundworks.itch.io",
        },
    )
    with opener.open(request, timeout=60) as response:
        return json.loads(response.read().decode("utf-8"))


def download_itch_pack(
    entry: dict[str, Any],
    destination: Path,
    *,
    attempt: int = 1,
    timeout: float = ITCH_DOWNLOAD_TIMEOUT_SECONDS,
) -> FetchDiagnostics:
    source = entry["source"]
    pack_url = source["packUrl"].rstrip("/")
    opener, purchase_url, csrf_token = _open_itch_session(pack_url)

    download_url_response = _itch_post_json(
        opener,
        pack_url + "/download_url",
        csrf_token,
        referer=purchase_url,
    )
    download_page_url = _extract_itch_url(
        download_url_response,
        stage="download_url",
        attempt=attempt,
    )
    with opener.open(download_page_url, timeout=60) as response:
        download_html = response.read().decode("utf-8", "replace")

    # На странице загрузок у каждого вложения есть data-upload_id и имя файла.
    upload_id: str | None = None
    for block in re.findall(r'<div class="upload">.*?</div>\s*</div>', download_html, re.S):
        if "WAFU_Vol63_OGG.zip" not in block:
            continue
        match = re.search(r'data-upload_id="(\d+)"', block)
        if match:
            upload_id = match.group(1)
            break
    if upload_id is None:
        match = re.search(
            r'data-upload_id="(\d+)"[^>]*>.*?WAFU_Vol63_OGG\.zip',
            download_html,
            re.S,
        )
        if match:
            upload_id = match.group(1)
    if upload_id is None:
        raise ItchResponseError(
            "WAFU_Vol63_OGG.zip upload not found on itch.io download page"
        )

    file_response = _itch_post_json(
        opener,
        pack_url + f"/file/{upload_id}?source=game_download",
        csrf_token,
        referer=download_page_url,
    )
    signed_url = _extract_itch_url(
        file_response,
        stage="file",
        attempt=attempt,
    )
    return _download_url_to_file(
        signed_url,
        destination,
        timeout=timeout,
        attempt=attempt,
    )


def _itch_failure_from_exception(
    error: Exception,
    attempt: int,
) -> FetchFailure:
    if isinstance(error, FetchFailure):
        return error
    if isinstance(error, urllib.error.HTTPError):
        headers = error.headers
        diagnostics = FetchDiagnostics(
            attempt=attempt,
            status=error.code,
            final_url=error.geturl(),
            content_type=headers.get("Content-Type") if headers is not None else None,
            content_length=_parse_content_length(headers),
        )
        try:
            error.close()
        except Exception:
            pass
        return FetchFailure(
            f"HTTP status {error.code}: {_sanitize_log_value(str(error.reason))}",
            diagnostics,
            retryable=_status_is_retryable(error.code),
        )
    if isinstance(error, urllib.error.URLError):
        reason = getattr(error, "reason", error)
        diagnostics = FetchDiagnostics(
            attempt=attempt,
            final_url=getattr(error, "url", None),
        )
        return FetchFailure(
            f"network error: "
            f"{_sanitize_log_value(f'{type(reason).__name__}: {reason}')}",
            diagnostics,
            retryable=True,
        )
    if isinstance(error, (http.client.HTTPException, TimeoutError, ConnectionError)):
        return FetchFailure(
            f"network error: "
            f"{_sanitize_log_value(f'{type(error).__name__}: {error}')}",
            FetchDiagnostics(attempt=attempt),
            retryable=True,
        )
    if isinstance(
        error,
        (
            json.JSONDecodeError,
            UnicodeDecodeError,
            ItchResponseError,
        ),
    ):
        return FetchFailure(
            f"itch.io response error: "
            f"{_sanitize_log_value(f'{type(error).__name__}: {error}')}",
            FetchDiagnostics(attempt=attempt),
            retryable=True,
        )
    raise error


def _describe_archive_error(error: Exception) -> str:
    name = "zlib.error" if isinstance(error, zlib.error) else type(error).__name__
    return _sanitize_log_value(f"{name}: {error}")


def _validate_itch_archive(
    path: Path,
    diagnostics: FetchDiagnostics,
    source: dict[str, Any],
) -> None:
    expected_member = source["archiveMember"]
    expected_sha = source["sha256"]
    _validate_response_metadata(
        diagnostics,
        expected_bytes=source.get("archiveBytes"),
    )
    try:
        with zipfile.ZipFile(path) as archive:
            member_bytes = archive.read(expected_member)
    except (zipfile.BadZipFile, zlib.error, KeyError, RuntimeError, OSError) as error:
        raise FetchFailure(
            f"downloaded resource is not a valid ZIP archive with member "
            f"{expected_member!r}: {_describe_archive_error(error)}",
            replace(diagnostics, archive_member=expected_member),
        ) from error

    member_size = len(member_bytes)
    member_sha = sha256_bytes(member_bytes)
    diagnostics = replace(
        diagnostics,
        archive_member=expected_member,
        archive_member_size=member_size,
        archive_member_sha256=member_sha,
        expected_sha256=expected_sha,
    )
    expected_member_bytes = source.get("archiveMemberBytes")
    if expected_member_bytes is not None and member_size != expected_member_bytes:
        raise FetchFailure(
            f"unexpected archive member size: expected {expected_member_bytes}, "
            f"got {member_size}",
            diagnostics,
        )
    if not member_bytes.startswith(b"OggS"):
        raise FetchFailure(
            "downloaded archive member is not an OGG stream",
            diagnostics,
        )
    try:
        info = sf.info(io.BytesIO(member_bytes))
    except Exception as error:
        raise FetchFailure(
            f"downloaded archive member is not a valid OGG resource: "
            f"{_sanitize_log_value(f'{type(error).__name__}: {error}')}",
            diagnostics,
        ) from error
    if (
        "OGG" not in str(info.format).upper()
        or info.channels <= 0
        or info.samplerate <= 0
        or info.frames <= 0
    ):
        raise FetchFailure(
            "downloaded archive member has unexpected audio format: "
            f"format={info.format}, channels={info.channels}, "
            f"sample_rate={info.samplerate}",
            diagnostics,
        )
    if member_sha != expected_sha:
        raise FetchFailure("SHA-256 mismatch for archive member", diagnostics)


def _cached_itch_source_status(
    path: Path,
    source: dict[str, Any],
) -> tuple[bool, str]:
    expected_archive_bytes = source.get("archiveBytes")
    actual_size = path.stat().st_size
    if expected_archive_bytes is not None and actual_size != expected_archive_bytes:
        return False, f"size={actual_size}, expected_size={expected_archive_bytes}"
    member = source["archiveMember"]
    try:
        with zipfile.ZipFile(path) as archive:
            member_bytes = archive.read(member)
    except (zipfile.BadZipFile, zlib.error, KeyError, RuntimeError, OSError) as error:
        return False, _describe_archive_error(error)
    member_size = len(member_bytes)
    member_sha = sha256_bytes(member_bytes)
    expected_member_bytes = source.get("archiveMemberBytes")
    if expected_member_bytes is not None and member_size != expected_member_bytes:
        return False, f"member_size={member_size}, expected_size={expected_member_bytes}"
    if member_sha != source["sha256"]:
        return False, f"member_size={member_size}, member_sha256={member_sha}"
    return True, ""


def ensure_itch_source(
    entry: dict[str, Any],
    source_dir: Path,
    *,
    timeout: float = ITCH_DOWNLOAD_TIMEOUT_SECONDS,
) -> Path:
    source = entry["source"]
    destination = source_dir / source["fileName"]
    if destination.is_file():
        cached_ok, cached_details = _cached_itch_source_status(destination, source)
        if cached_ok:
            return destination
        print(
            f"Cached archive {destination.name} is invalid ({cached_details}); "
            "redownloading.",
            file=sys.stderr,
        )

    print(f"Downloading {source['fileName']} from itch.io ...")
    operation = str(entry.get("output") or source["fileName"])

    def attempt(attempt_number: int) -> Path:
        temp_path = _new_temp_path(destination)
        try:
            try:
                diagnostics = download_itch_pack(
                    entry,
                    temp_path,
                    attempt=attempt_number,
                    timeout=timeout,
                )
            except FetchFailure:
                raise
            except (
                ItchResponseError,
                urllib.error.HTTPError,
                urllib.error.URLError,
                http.client.HTTPException,
                TimeoutError,
                ConnectionError,
                json.JSONDecodeError,
                UnicodeDecodeError,
            ) as error:
                raise _itch_failure_from_exception(error, attempt_number) from error
            _validate_itch_archive(temp_path, diagnostics, source)
            return temp_path
        except BaseException:
            temp_path.unlink(missing_ok=True)
            raise

    temp_path = _run_with_retries(operation, attempt)
    _publish_temp_file(temp_path, destination)
    return destination


def decode_ogg_with_ffmpeg(payload: bytes) -> tuple[np.ndarray, int]:
    """Декодирует OGG Vorbis через FFmpeg в f32le.

    libsndfile/Vorbis в колёсах Windows и Linux даёт различия порядка 1e-7
    в декодированных сэмплах из-за различий сборки/оптимизации float-кода,
    что после нормализации меняет отдельные PCM-сэмплы и SHA-256. FFmpeg из
    закреплённого imageio-ffmpeg даёт побайтово одинаковый поток f32le на
    обеих платформах; дальнейшая обработка остаётся прежней.
    """
    info = sf.info(io.BytesIO(payload))
    ffmpeg = imageio_ffmpeg.get_ffmpeg_exe()
    with tempfile.TemporaryDirectory() as temp_dir:
        source_path = Path(temp_dir) / "source.ogg"
        source_path.write_bytes(payload)
        result = subprocess.run(
            [
                ffmpeg,
                "-v",
                "error",
                "-nostdin",
                "-i",
                str(source_path),
                "-f",
                "f32le",
                "-c:a",
                "pcm_f32le",
                "-",
            ],
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            check=False,
        )
    if result.returncode != 0:
        raise RuntimeError(
            f"FFmpeg failed to decode OGG source: {result.stderr.decode('utf-8', 'replace')}"
        )
    raw = np.frombuffer(result.stdout, dtype="<f4")
    if info.channels <= 0 or raw.size % info.channels != 0:
        raise RuntimeError("Unexpected FFmpeg PCM layout while decoding OGG source")
    data = raw.reshape(-1, info.channels).astype(np.float64)
    if len(data) != info.frames:
        raise RuntimeError(
            f"FFmpeg decoded {len(data)} frames, expected {info.frames} from OGG header"
        )
    return data, int(info.samplerate)


def read_source(entry: dict[str, Any], source_path: Path) -> tuple[np.ndarray, int]:
    source = entry["source"]
    if source["kind"] == "itch_free_pack":
        with zipfile.ZipFile(source_path) as archive:
            payload = archive.read(source["archiveMember"])
        return decode_ogg_with_ffmpeg(payload)
    return prep.read_audio(source_path)


def prepare_entry(entry: dict[str, Any], source_path: Path, output_dir: Path) -> dict[str, Any]:
    prep_spec = entry["prep"]
    data, rate = read_source(entry, source_path)
    data = prep.convert_channels(data, prep_spec["channels"])
    data = prep.resample(data, rate, prep_spec["sampleRate"])
    rate = prep_spec["sampleRate"]

    if prep_spec["type"] == "music_loop":
        data = prep.apply_loop_crossfade(data, rate, prep_spec["loopFadeSeconds"])
        data = prep.normalize(
            data,
            target_rms_db=prep_spec["targetRmsDb"],
            peak_target_db=None,
            max_peak_db=prep_spec["maxPeakDb"],
        )
    elif prep_spec["type"] == "sfx":
        data = prep.trim_silence(data, rate)
        data = prep.apply_edge_fades(data, rate)
        data = prep.normalize(
            data,
            target_rms_db=None,
            peak_target_db=prep_spec["peakDb"],
            max_peak_db=-1.0,
        )
    else:
        raise RuntimeError(f"Unknown preparation type: {prep_spec['type']}")

    output_path = output_dir / entry["output"]
    prep.write_atomic(output_path, data, rate)
    written, written_rate = sf.read(output_path, always_2d=True, dtype="float64")
    return {
        "output": entry["output"],
        "kind": entry["kind"],
        "distribution": entry["distribution"],
        "transform": entry["transform"],
        "source": entry["source"],
        "runtime": {
            "bytes": output_path.stat().st_size,
            "sha256": sha256_file(output_path),
            "durationSeconds": round(len(written) / written_rate, 6),
            "sampleRate": written_rate,
            "channels": int(written.shape[1]),
            "subtype": "PCM_16",
            "rmsDb": round(prep.rms_db(written), 2),
            "peakDb": round(prep.peak_db(written), 2),
        },
    }


def verify_output(entry: dict[str, Any], output_dir: Path) -> None:
    runtime = entry["runtime"]
    output_path = output_dir / entry["output"]
    if not output_path.is_file():
        raise RuntimeError(
            f"Missing restricted audio asset {entry['output']}. "
            "Run: uv run tools/audio/fetch_restricted_audio.py"
        )
    actual_bytes = output_path.stat().st_size
    actual_sha = sha256_file(output_path)
    if actual_bytes != runtime["bytes"] or actual_sha != runtime["sha256"]:
        raise RuntimeError(
            f"Restricted audio asset {entry['output']} does not match manifest: "
            f"expected {runtime['bytes']} bytes / {runtime['sha256']}, "
            f"got {actual_bytes} bytes / {actual_sha}. "
            "Regenerate with: uv run tools/audio/fetch_restricted_audio.py"
        )


def main(argv: list[str] | None = None) -> int:
    for stream in (sys.stdout, sys.stderr):
        if hasattr(stream, "reconfigure"):
            stream.reconfigure(encoding="utf-8", errors="replace")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source-dir", type=Path, default=DEFAULT_SOURCE_DIR)
    parser.add_argument("--output-dir", type=Path, default=DEFAULT_OUTPUT_DIR)
    parser.add_argument("--manifest", type=Path, default=DEFAULT_MANIFEST)
    parser.add_argument("--check", action="store_true", help="Only verify generated assets")
    parser.add_argument(
        "--write-manifest",
        action="store_true",
        help="Regenerate metadata manifest and expected runtime hashes",
    )
    args = parser.parse_args(argv)

    if args.check:
        manifest = json.loads(args.manifest.read_text(encoding="utf-8"))
        for entry in manifest["assets"]:
            verify_output(entry, args.output_dir)
            print(f"OK {entry['output']}")
        return 0

    records: list[dict[str, Any]] = []
    for spec in SPECS:
        source = spec["source"]
        if source["kind"] == "http":
            source_path = ensure_http_source(spec, args.source_dir)
        elif source["kind"] == "itch_free_pack":
            source_path = ensure_itch_source(spec, args.source_dir)
        else:
            raise RuntimeError(f"Unknown source kind: {source['kind']}")
        record = prepare_entry(spec, source_path, args.output_dir)
        records.append(record)
        print(
            f"{record['output']:32s} {record['runtime']['durationSeconds']:7.2f}s "
            f"{record['runtime']['sampleRate']} Hz ch{record['runtime']['channels']} "
            f"rms={record['runtime']['rmsDb']:6.1f} peak={record['runtime']['peakDb']:6.1f} "
            f"sha256={record['runtime']['sha256']}"
        )

    if args.write_manifest:
        manifest = {
            "schema": 1,
            "generator": "tools/audio/fetch_restricted_audio.py",
            "assets": records,
        }
        args.manifest.parent.mkdir(parents=True, exist_ok=True)
        args.manifest.write_text(
            json.dumps(manifest, ensure_ascii=False, indent=2) + "\n",
            encoding="utf-8",
        )
        print(f"Wrote {args.manifest}")
        return 0

    manifest = json.loads(args.manifest.read_text(encoding="utf-8"))
    expected_by_output = {entry["output"]: entry for entry in manifest["assets"]}
    if len(expected_by_output) != len(records):
        raise RuntimeError(
            f"Manifest defines {len(expected_by_output)} assets, but script prepared {len(records)}."
        )
    for record in records:
        output = record["output"]
        if output not in expected_by_output:
            raise RuntimeError(f"Manifest has no entry for {output}")
        expected_runtime = expected_by_output[output]["runtime"]
        actual_runtime = record["runtime"]
        if (
            expected_runtime["bytes"] != actual_runtime["bytes"]
            or expected_runtime["sha256"] != actual_runtime["sha256"]
        ):
            raise RuntimeError(
                f"Prepared {output} does not match manifest: expected "
                f"{expected_runtime['bytes']} bytes / {expected_runtime['sha256']}, got "
                f"{actual_runtime['bytes']} bytes / {actual_runtime['sha256']}. "
                "If the approved source or preparation changed intentionally, regenerate the "
                "manifest with --write-manifest."
            )
        verify_output(expected_by_output[output], args.output_dir)
    print(f"Verified {len(records)} restricted audio assets.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
