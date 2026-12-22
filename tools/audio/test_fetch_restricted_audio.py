from __future__ import annotations

import base64
import contextlib
import hashlib
import io
import json
import socket
import sys
import tempfile
import threading
import unittest
import urllib.request
import zipfile
import zlib
from contextlib import redirect_stderr, redirect_stdout
from dataclasses import dataclass, field
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from unittest import mock

AUDIO_TOOLS_DIR = Path(__file__).resolve().parent
if str(AUDIO_TOOLS_DIR) not in sys.path:
    sys.path.insert(0, str(AUDIO_TOOLS_DIR))

import fetch_restricted_audio as fetch  # noqa: E402


# Минимальный валидный MP3 (0.08 с, 8 кГц, mono, 16 кбит/с), не являющийся
# ограниченным аудиоресурсом проекта.
VALID_MP3 = base64.b64decode(
    "SUQzBAAAAAAAIlRTU0UAAAAOAAADTGF2ZjYzLjEuMTAyAAAAAAAAAAAAAAD/4zjAAAAAAAAAAAAASW5mbwAAAA8A"
    "AAAEAAADGAB0dHR0dHR0dHR0dHR0dHR0dHR0dHR0dHSioqKioqKioqKioqKioqKioqKioqKioqKi0dHR0dHR0dHR"
    "0dHR0dHR0dHR0dHR0dHR0f////////////////////////////////8AAAAATGF2YzYzLjEuAAAAAAAAAAAAAAAA"
    "JARAAAAAAAAAAxjt/kgQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAD/4yjE"
    "AB0wqohfTwAAC5tyUAB+/fv379/e9IDx48ePKUu/fv37/fhskEv4X4DuAtgQwwzjrejx48BCsHz+UOfKB/o9+sHD"
    "mIAffWDgYyAPvrAhzQD/KO78HwcBAEAQBAHwfB8HwICAIAgGAfB8H5QEAxv/8HwfAgIAgCDgOD4PvqBBACEYbEgY"
    "ErU0NTP///3/4yjEDh/iOpx5mkAA/sZdmJO1//+H3qdTJ0ThDAMK+wcMQ3luXm4Yqxg6AqAqULC3/4ByDDHsQQag"
    "1KFhZRX//wJhwYEAdniOKCpQsLKpMM3///RhdnpRj3KrDNKrs3///55FGPY9KHB8SnT3/wIg+BEHwJ//+g+BEHwI"
    "g+BFgFANF4wGAwGA4BdOG5Jf47z/4yjEESG7Mv5ZjYECdAmojH+47gtQ3dfgEwj8T6I5HAO5Fktf4ckLjFhEcjgG"
    "SFJEH//8dos0gg7hlifJEcknCS///xyifJEgJcJIgRfLRAS4W////yBF8tEBLhbIEZlQipgVyaM/////IgMqQwiY"
    "yxHkQGVIwiYyxHkQGVJQg4yxKkxBTUUzLjEwMKqqqqr/4yjEDQAAA0gBwAAAqqqqqqqqqqqqqqqqqqqqqqqqqqqq"
    "qqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqq"
    "qqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqo="
)
VALID_SHA = hashlib.sha256(VALID_MP3).hexdigest()
VALID_SIZE = len(VALID_MP3)


# Минимальный валидный OGG Vorbis для тестов архива itch.io.
VALID_OGG = base64.b64decode(
    "T2dnUwACAAAAAAAAAAAcLD11AAAAAKdDhfUBHgF2b3JiaXMAAAAAAUAfAAAAAAAAcGIAAAAAAACZAU9nZ1MAAAAAAAAAAAAA"
    "HCw9dQEAAACf59BWC1r///////////+1A3ZvcmJpczQAAABYaXBoLk9yZyBsaWJWb3JiaXMgSSAyMDIwMDcwNCAoUmVkdWNp"
    "bmcgRW52aXJvbm1lbnQpAQAAABIAAABFTkNPREVSPWxpYnNuZGZpbGUBBXZvcmJpcxJCQ1YBAAABAAxSFCElGVNKYwiVUlIp"
    "BR1jUFtHHWPUOUYhZBBTiEkZpXtPKpVYSsgRUlgpRR1TTFNJlVKWKUUdYxRTSCFT1jFloXMUS4ZJCSVsTa50FkvomWOWMUYd"
    "Y85aSp1j1jFFHWNSUkmhcxg6ZiVkFDpGxehifDA6laJCKL7H3lLpLYWKW4q91xpT6y2EGEtpwQhhc+211dxKasUYY4wxxsXi"
    "UyiC0JBVAAABAABABAFCQ1YBAAoAAMJQDEVRgNCQVQBABgCAABRFcRTHcRxHkiTLAkJDVgEAQAAAAgAAKI7hKJIjSZJkWZZl"
    "WZameZaouaov+64u667t6roOhIasBADIAAAYhiGH3knMkFOQSSYpVcw5CKH1DjnlFGTSUsaYYoxRzpBTDDEFMYbQKYUQ1E45"
    "pQwiCENInWTOIEs96OBi5zgQGrIiAIgCAACMQYwhxpBzDEoGIXKOScggRM45KZ2UTEoorbSWSQktldYi55yUTkompbQWUsuk"
    "lNZCKwUAAAQ4AAAEWAiFhqwIAKIAABCDkFJIKcSUYk4xh5RSjinHkFLMOcWYcowx6CBUzDHIHIRIKcUYc0455iBkDCrmHIQM"
    "MgEAAAEOAAABFkKhISsCgDgBAIMkaZqlaaJoaZooeqaoqqIoqqrleabpmaaqeqKpqqaquq6pqq5seZ5peqaoqp4pqqqpqq5r"
    "qqrriqpqy6ar2rbpqrbsyrJuu7Ks256qyrapurJuqq5tu7Js664s27rkearqmabreqbpuqrr2rLqurLtmabriqor26bryrLr"
    "yratyrKua6bpuqKr2q6purLtyq5tu7Ks+6br6rbqyrquyrLu27au+7KtC7vourauyq6uq7Ks67It67Zs20LJ81TVM03X9UzT"
    "dVXXtW3VdW1bM03XNV1XlkXVdWXVlXVddWVb90zTdU1XlWXTVWVZlWXddmVXl0XXtW1Vln1ddWVfl23d92VZ133TdXVblWXb"
    "V2VZ92Vd94VZt33dU1VbN11X103X1X1b131htm3fF11X11XZ1oVVlnXf1n1lmHWdMLqurqu27OuqLOu+ruvGMOu6MKy6bfyu"
    "rQvDq+vGseu+rty+j2rbvvDqtjG8um4cu7Abv+37xrGpqm2brqvrpivrumzrvm/runGMrqvrqiz7uurKvm/ruvDrvi8Mo+vq"
    "uirLurDasq/Lui4Mu64bw2rbwu7aunDMsi4Mt+8rx68LQ9W2heHVdaOr28ZvC8PSN3a+AACAAQcAgAATykChISsCgDgBAAYh"
    "CBVjECrGIIQQUgohpFQxBiFjDkrGHJQQSkkhlNIqxiBkjknIHJMQSmiplNBKKKWlUEpLoZTWUmotptRaDKG0FEpprZTSWmop"
    "ttRSbBVjEDLnpGSOSSiltFZKaSlzTErGoKQOQiqlpNJKSa1lzknJoKPSOUippNJSSam1UEproZTWSkqxpdJKba3FGkppLaTS"
    "WkmptdRSba21WiPGIGSMQcmck1JKSamU0lrmnJQOOiqZg5JKKamVklKsmJPSQSglg4xKSaW1kkoroZTWSkqxhVJaa63VmFJL"
    "NZSSWkmpxVBKa621GlMrNYVQUgultBZKaa21VmtqLbZQQmuhpBZLKjG1FmNtrcUYSmmtpBJbKanFFluNrbVYU0s1lpJibK3V"
    "2EotOdZaa0ot1tJSjK21mFtMucVYaw0ltBZKaa2U0lpKrcXWWq2hlNZKKrGVklpsrdXYWow1lNJiKSm1kEpsrbVYW2w1ppZi"
    "bLHVWFKLMcZYc0u11ZRai621WEsrNcYYa2415VIAAMCAAwBAgAlloNCQlQBAFAAAYAxjjEFoFHLMOSmNUs45JyVzDkIIKWXO"
    "QQghpc45CKW01DkHoZSUQikppRRbKCWl1losAACgwAEAIMAGTYnFAQoNWQkARAEAIMYoxRiExiClGIPQGKMUYxAqpRhzDkKl"
    "FGPOQcgYc85BKRljzkEnJYQQQimlhBBCKKWUAgAAChwAAAJs0JRYHKDQkBUBQBQAAGAMYgwxhiB0UjopEYRMSielkRJaCyll"
    "lkqKJcbMWomtxNhICa2F1jJrJcbSYkatxFhiKgAA7MABAOzAQig0ZCUAkAcAQBijFGPOOWcQYsw5CCE0CDHmHIQQKsaccw5C"
    "CBVjzjkHIYTOOecghBBC55xzEEIIoYMQQgillNJBCCGEUkrpIIQQQimldBBCCKGUUgoAACpwAAAIsFFkc4KRoEJDVgIAeQAA"
    "gDFKOSclpUYpxiCkFFujFGMQUmqtYgxCSq3FWDEGIaXWYuwgpNRajLV2EFJqLcZaQ0qtxVhrziGl1mKsNdfUWoy15tx7ai3G"
    "WnPOuQAA3AUHALADG0U2JxgJKjRkJQCQBwBAIKQUY4w5h5RijDHnnENKMcaYc84pxhhzzjnnFGOMOeecc4wx55xzzjnGmHPO"
    "Oeecc84556CDkDnnnHPQQeicc845CCF0zjnnHIQQCgAAKnAAAAiwUWRzgpGgQkNWAgDhAACAMZRSSimllFJKqKOUUkoppZRS"
    "AiGllFJKKaWUUkoppZRSSimllFJKKaWUUkoppZRSSimllFJKKaWUUkoppZRSSimllFJKKaWUUkoppZRSSimllFJKKaWUUkop"
    "pZRSSimllFJKKaWUUkoppZRSSimllFJKKaWUUkoppZRSSimVUkoppZRSSimllFJKKaUAIN8KBwD/BxtnWEk6KxwNLjRkJQAQ"
    "DgAAGMMYhIw5JyWlhjEIpXROSkklNYxBKKVzElJKKYPQWmqlpNJSShmElGILIZWUWgqltFZrKam1lFIoKcUaS0qppdYy5ySk"
    "klpLrbaYOQelpNZaaq3FEEJKsbXWUmuxdVJSSa211lptLaSUWmstxtZibCWlllprqcXWWkyptRZbSy3G1mJLrcXYYosxxhoL"
    "AOBucACASLBxhpWks8LR4EJDVgIAIQEABDJKOeecgxBCCCFSijHnoIMQQgghREox5pyDEEIIIYSMMecghBBCCKGUkDHmHIQQ"
    "QgghhFI65yCEUEoJpZRSSucchBBCCKWUUkoJIYQQQiillFJKKSGEEEoppZRSSiklhBBCKKWUUkoppYQQQiillFJKKaWUEEIo"
    "pZRSSimllBJCCKGUUkoppZRSQgillFJKKaWUUkooIYRSSimllFJKCSWUUkoppZRSSikhlFJKKaWUUkoppQAAgAMHAIAAI+gk"
    "o8oibDThwgMQAAAAAgACTACBAYKCUQgChBEIAAAAAAAIAPgAAEgKgIiIaOYMDhASFBYYGhweICIkAAAAAAAAAAAAAAAABE9n"
    "Z1MABIACAAAAAAAAHCw9dQIAAADzR4ZmBBcVFSqCkplZ4RUA/NNkAAAgpEh4pdydXk89EYqTmXM3XgHAd1UAAACAkMK5yB7S"
    "AIaTmfXGKwBQFQAAAKZZzBrNljZDB3LIUGPBKwDMe/cBCAYAQtToaHXMK3t8MwG7x5iNx+NxZmZm5qOf5EmeBA=="
)
ITCH_MEMBER = "OGG/Stingers/Cue_Otsukare_01.ogg"


@dataclass
class HttpResponse:
    status: int = 200
    body: bytes = b""
    headers: dict[str, str] = field(default_factory=dict)
    send_content_length: bool = True
    truncate_at: int | None = None
    drop_connection: bool = False


class LocalHttpServer:
    def __init__(self, responses: list[HttpResponse]) -> None:
        self._responses = list(responses)
        self._lock = threading.Lock()
        self.requests: list[str] = []
        owner = self

        class Handler(BaseHTTPRequestHandler):
            protocol_version = "HTTP/1.1"

            def log_message(self, format: str, *args: object) -> None:
                pass

            def do_GET(self) -> None:
                with owner._lock:
                    owner.requests.append(self.path)
                    if len(owner._responses) > 1:
                        response = owner._responses.pop(0)
                    else:
                        response = owner._responses[0]

                if response.drop_connection:
                    self.close_connection = True
                    try:
                        self.connection.shutdown(socket.SHUT_RDWR)
                    except OSError:
                        pass
                    return

                self.send_response(response.status)
                headers = dict(response.headers)
                if response.send_content_length and "Content-Length" not in headers:
                    headers["Content-Length"] = str(len(response.body))
                if not response.send_content_length:
                    headers.setdefault("Connection", "close")
                    self.close_connection = True
                for name, value in headers.items():
                    self.send_header(name, value)
                self.end_headers()

                if response.truncate_at is not None:
                    self.wfile.write(response.body[: response.truncate_at])
                    self.wfile.flush()
                    self.close_connection = True
                    return

                try:
                    self.wfile.write(response.body)
                    self.wfile.flush()
                except (BrokenPipeError, ConnectionResetError):
                    pass

        self._server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self._server.daemon_threads = True
        self._thread = threading.Thread(
            target=self._server.serve_forever,
            kwargs={"poll_interval": 0.01},
            daemon=True,
        )
        self._thread.start()

    @property
    def base_url(self) -> str:
        host, port = self._server.server_address[:2]
        return f"http://{host}:{port}"

    def url(self, path: str) -> str:
        return self.base_url + path

    def close(self) -> None:
        self._server.shutdown()
        self._server.server_close()
        self._thread.join(timeout=2)

    def __enter__(self) -> LocalHttpServer:
        return self

    def __exit__(self, exc_type: object, exc: object, tb: object) -> None:
        self.close()


def make_entry(
    url: str,
    *,
    sha256: str = VALID_SHA,
    size: int | None = VALID_SIZE,
    include_size: bool = True,
    include_format: bool = True,
    file_name: str = "test_source.mp3",
) -> dict[str, object]:
    source: dict[str, object] = {
        "kind": "http",
        "title": "Test source",
        "pageUrl": "https://example.invalid/test",
        "downloadUrl": url,
        "fileName": file_name,
        "sha256": sha256,
    }
    if include_format:
        source["format"] = "mp3"
    if include_size:
        source["bytes"] = size
    return {
        "output": "Music/test_theme.wav",
        "kind": "music",
        "distribution": "local-build-only",
        "source": source,
        "prep": {},
    }


def make_itch_archive(member_bytes: bytes = VALID_OGG) -> bytes:
    buffer = io.BytesIO()
    with zipfile.ZipFile(buffer, "w", zipfile.ZIP_DEFLATED) as archive:
        archive.writestr(ITCH_MEMBER, member_bytes)
    return buffer.getvalue()


VALID_ITCH_ZIP = make_itch_archive()


def corrupt_deflate_archive(archive_bytes: bytes) -> bytes:
    with zipfile.ZipFile(io.BytesIO(archive_bytes)) as archive:
        info = archive.getinfo(ITCH_MEMBER)
    offset = info.header_offset
    local_header = archive_bytes[offset : offset + 30]
    assert local_header[:4] == b"PK\x03\x04"
    name_length = int.from_bytes(local_header[26:28], "little")
    extra_length = int.from_bytes(local_header[28:30], "little")
    data_start = offset + 30 + name_length + extra_length
    data_end = data_start + info.compress_size
    corrupted = bytearray(archive_bytes)
    for index in range(data_start, data_end):
        corrupted[index] ^= 0xFF
    return bytes(corrupted)


CORRUPT_ITCH_ZIP = corrupt_deflate_archive(VALID_ITCH_ZIP)


def make_itch_entry(file_name: str = "test_pack.zip") -> dict[str, object]:
    return {
        "output": "Stingers/match_victory.wav",
        "kind": "sfx",
        "distribution": "local-build-only",
        "source": {
            "kind": "itch_free_pack",
            "title": "Test pack",
            "pageUrl": "https://wafusoundworks.itch.io/test-pack",
            "downloadUrl": "https://wafusoundworks.itch.io/test-pack",
            "packUrl": "https://wafusoundworks.itch.io/test-pack",
            "fileName": file_name,
            "archiveBytes": len(VALID_ITCH_ZIP),
            "archiveMember": ITCH_MEMBER,
            "archiveMemberBytes": len(VALID_OGG),
            "sha256": hashlib.sha256(VALID_OGG).hexdigest(),
        },
        "prep": {},
    }


ITCH_DOWNLOAD_PAGE = (
    b'<div class="upload"><div class="upload_inner">'
    b'WAFU_Vol63_OGG.zip<a data-upload_id="12345">Download</a>'
    b"</div></div>"
)
VALID_ITCH_DOWNLOAD_PAGE_JSON = json.dumps(
    {"url": "https://wafusoundworks.itch.io/download/test-pack"}
).encode("utf-8")
VALID_ITCH_SIGNED_URL = (
    "https://itchio-mirror.cb031a832f44726753d6267436f3b414."
    "r2.cloudflarestorage.com/upload2/game/5353860/20506758"
    "?X-Amz-Algorithm=AWS4-HMAC-SHA256"
    "&X-Amz-Signature=top-secret-signature"
)
VALID_ITCH_FILE_JSON = json.dumps({"url": VALID_ITCH_SIGNED_URL}).encode("utf-8")


class FakeItchResponse:
    def __init__(self, payload: bytes) -> None:
        self._payload = payload

    def __enter__(self) -> FakeItchResponse:
        return self

    def __exit__(self, exc_type: object, exc: object, tb: object) -> None:
        pass

    def read(self, amount: int = -1) -> bytes:
        if amount is None or amount < 0:
            return self._payload
        return self._payload[:amount]


class ScriptedItchPlan:
    def __init__(
        self,
        *,
        first_responses: list[bytes],
        second_responses: list[bytes] | None = None,
        archive_responses: list[bytes] | None = None,
    ) -> None:
        self.first_responses = list(first_responses)
        self.second_responses = list(second_responses or [VALID_ITCH_FILE_JSON])
        self.archive_responses = list(archive_responses or [VALID_ITCH_ZIP])
        self.first_requests = 0
        self.second_requests = 0
        self.download_page_requests = 0
        self.archive_urls: list[str] = []

    @staticmethod
    def _next(items: list[bytes], name: str) -> bytes:
        if not items:
            raise AssertionError(f"No scripted itch.io response left for {name}")
        if len(items) == 1:
            return items[0]
        return items.pop(0)

    def next_first(self) -> bytes:
        self.first_requests += 1
        return self._next(self.first_responses, "first JSON")

    def next_second(self) -> bytes:
        self.second_requests += 1
        return self._next(self.second_responses, "second JSON")

    def next_archive(self) -> bytes:
        return self._next(self.archive_responses, "archive download")


class ScriptedItchOpener:
    def __init__(self, plan: ScriptedItchPlan) -> None:
        self.plan = plan

    def open(self, request: object, timeout: float = 60) -> FakeItchResponse:
        if isinstance(request, urllib.request.Request):
            url = request.full_url
            method = request.get_method()
        else:
            url = str(request)
            method = "GET"
        if method == "POST" and url.endswith("/download_url"):
            return FakeItchResponse(self.plan.next_first())
        if method == "POST" and "/file/" in url:
            return FakeItchResponse(self.plan.next_second())
        self.plan.download_page_requests += 1
        return FakeItchResponse(ITCH_DOWNLOAD_PAGE)


class FetchRestrictedAudioTests(unittest.TestCase):
    def setUp(self) -> None:
        self._temp_dir = tempfile.TemporaryDirectory()
        self.source_dir = Path(self._temp_dir.name) / "restricted-source"
        self.sleep_patch = mock.patch.object(fetch.time, "sleep")
        self.sleep = self.sleep_patch.start()
        self.stdout = io.StringIO()
        self.stderr = io.StringIO()
        self._redirect_stdout = contextlib.redirect_stdout(self.stdout)
        self._redirect_stderr = contextlib.redirect_stderr(self.stderr)
        self._redirect_stdout.__enter__()
        self._redirect_stderr.__enter__()

    def tearDown(self) -> None:
        self._redirect_stderr.__exit__(None, None, None)
        self._redirect_stdout.__exit__(None, None, None)
        self.sleep_patch.stop()
        self._temp_dir.cleanup()

    def _delays(self) -> list[float]:
        return [call.args[0] for call in self.sleep.call_args_list]

    def _logs(self) -> str:
        return self.stdout.getvalue() + "\n" + self.stderr.getvalue()

    def _reset_capture(self) -> None:
        self.stdout.seek(0)
        self.stdout.truncate()
        self.stderr.seek(0)
        self.stderr.truncate()
        self.sleep.reset_mock()

    @contextlib.contextmanager
    def _itch_environment(self, plan: ScriptedItchPlan):
        opener = ScriptedItchOpener(plan)

        def fake_download(
            url: str,
            destination: Path,
            *,
            timeout: float,
            attempt: int,
        ) -> fetch.FetchDiagnostics:
            plan.archive_urls.append(url)
            data = plan.next_archive()
            destination.write_bytes(data)
            return fetch.FetchDiagnostics(
                attempt=attempt,
                status=200,
                final_url=url,
                content_type="application/zip",
                content_length=len(data),
                size=len(data),
                sha256=hashlib.sha256(data).hexdigest(),
            )

        with mock.patch.object(
            fetch,
            "_open_itch_session",
            return_value=(
                opener,
                "https://wafusoundworks.itch.io/test-pack/purchase",
                "csrf-token",
            ),
        ), mock.patch.object(
            fetch,
            "_download_url_to_file",
            side_effect=fake_download,
        ):
            yield plan

    def test_html_payload_is_rejected_as_invalid_format_and_attempts_are_exhausted(
        self,
    ) -> None:
        html = b"<!DOCTYPE html><html><body>not audio</body></html>"
        response = HttpResponse(
            status=200,
            body=html,
            headers={"Content-Type": "audio/mpeg"},
        )
        with LocalHttpServer([response]) as server:
            entry = make_entry(
                server.url("/download?id=1"),
                size=len(html),
            )
            with self.assertRaises(RuntimeError) as caught:
                fetch.ensure_http_source(entry, self.source_dir)

        self.assertEqual(3, len(server.requests))
        self.assertEqual([1.0, 2.0], self._delays())
        message = str(caught.exception)
        self.assertIn("after 3 attempt(s)", message)
        self.assertIn("not a valid MP3", message)
        logs = self._logs()
        self.assertIn("Attempt 1/3 failed", logs)
        self.assertIn("Attempt 3/3 failed", logs)
        self.assertIn("status=200", logs)
        self.assertIn("content_type=audio/mpeg", logs)
        self.assertIn(f"size={len(html)}", logs)
        self.assertIn(f"sha256={hashlib.sha256(html).hexdigest()}", logs)
        self.assertIn("final_url=http://127.0.0.1:", logs)
        self.assertIn("summary=", logs)
        self.assertFalse(
            (self.source_dir / "test_source.mp3").exists(),
            "Rejected payload must not be published to cache.",
        )
        self.assertEqual([], list(self.source_dir.iterdir()))

    def test_fallback_url_is_used_after_primary_html_failure(self) -> None:
        primary_html = HttpResponse(
            status=200,
            body=b"<!DOCTYPE html><html><title>Download blocked</title>"
            b"<body>Access denied</body></html>",
            headers={"Content-Type": "text/html; charset=UTF-8"},
        )
        fallback_mp3 = HttpResponse(
            status=200,
            body=VALID_MP3,
            headers={"Content-Type": "audio/mpeg"},
        )
        with LocalHttpServer([primary_html]) as primary, LocalHttpServer(
            [fallback_mp3]
        ) as fallback:
            entry = make_entry(primary.url("/wordpress-download?id=11"))
            entry["source"]["fallbackUrls"] = [fallback.url("/direct.mp3")]
            result = fetch.ensure_http_source(entry, self.source_dir)

        destination = self.source_dir / "test_source.mp3"
        self.assertEqual(destination, result)
        self.assertEqual(VALID_MP3, destination.read_bytes())
        self.assertEqual(3, len(primary.requests))
        self.assertEqual(["/direct.mp3"], fallback.requests)
        self.assertEqual([1.0, 2.0], self._delays())
        logs = self._logs()
        self.assertIn("Primary source failed for Music/test_theme.wav", logs)
        self.assertIn("trying fallback source 1/1", logs)
        self.assertIn(f"final_url={fallback.url('/direct.mp3')}", logs)
        self.assertIn("Fallback source succeeded for Music/test_theme.wav", logs)
        self.assertIn("summary=", logs)
        self.assertEqual([destination], list(self.source_dir.iterdir()))

    def test_diagnostics_redact_query_parameters(self) -> None:
        response = HttpResponse(
            status=503,
            body=b"service unavailable",
            headers={"Content-Type": "text/plain"},
        )
        with LocalHttpServer([response]) as server:
            entry = make_entry(server.url("/download?token=top-secret-value"))
            with self.assertRaises(RuntimeError):
                fetch.ensure_http_source(entry, self.source_dir)

        logs = self._logs()
        self.assertNotIn("top-secret-value", logs)
        self.assertIn("final_url=http://127.0.0.1:", logs)
        self.assertIn("?<redacted>", logs)

    def test_interrupted_download_retries_and_then_publishes_valid_file(self) -> None:
        truncated = HttpResponse(
            status=200,
            body=VALID_MP3,
            headers={"Content-Type": "audio/mpeg"},
            truncate_at=VALID_SIZE // 2,
        )
        valid = HttpResponse(
            status=200,
            body=VALID_MP3,
            headers={"Content-Type": "audio/mpeg"},
        )
        with LocalHttpServer([truncated, valid]) as server:
            entry = make_entry(server.url("/download?id=2"))
            result = fetch.ensure_http_source(entry, self.source_dir)

        destination = self.source_dir / "test_source.mp3"
        self.assertEqual(destination, result)
        self.assertEqual(VALID_MP3, destination.read_bytes())
        self.assertEqual(["/download?id=2", "/download?id=2"], server.requests)
        self.assertEqual([1.0], self._delays())
        logs = self._logs()
        self.assertIn("Attempt 1/3 failed", logs)
        self.assertIn("Attempt 2/3 succeeded", logs)
        self.assertIn("Retrying Music/test_theme.wav in 1.0s", logs)
        self.assertEqual([destination], list(self.source_dir.iterdir()))

    def test_http_429_and_5xx_are_retried_then_succeed(self) -> None:
        for status in (429, 503):
            with self.subTest(status=status):
                if self.source_dir.exists():
                    for child in self.source_dir.iterdir():
                        child.unlink()
                self.sleep.reset_mock()
                self.stdout.seek(0)
                self.stdout.truncate()
                self.stderr.seek(0)
                self.stderr.truncate()
                responses = [
                    HttpResponse(
                        status=status,
                        body=b"temporary failure",
                        headers={"Content-Type": "text/plain"},
                    ),
                    HttpResponse(
                        status=200,
                        body=VALID_MP3,
                        headers={"Content-Type": "audio/mpeg"},
                    ),
                ]
                with LocalHttpServer(responses) as server:
                    entry = make_entry(server.url(f"/download?id={status}"))
                    fetch.ensure_http_source(entry, self.source_dir)

                destination = self.source_dir / "test_source.mp3"
                self.assertEqual(VALID_MP3, destination.read_bytes())
                self.assertEqual(2, len(server.requests))
                self.assertEqual([1.0], self._delays())
                logs = self._logs()
                self.assertIn(f"status={status}", logs)
                self.assertIn("Attempt 1/3 failed", logs)
                self.assertIn("Retrying Music/test_theme.wav in 1.0s", logs)

    def test_exhausted_attempts_use_increasing_delays_and_log_status(self) -> None:
        response = HttpResponse(
            status=503,
            body=b"service unavailable",
            headers={"Content-Type": "text/plain"},
        )
        with LocalHttpServer([response]) as server:
            entry = make_entry(server.url("/download?id=3"))
            with self.assertRaises(RuntimeError) as caught:
                fetch.ensure_http_source(entry, self.source_dir)

        self.assertEqual(3, len(server.requests))
        self.assertEqual([1.0, 2.0], self._delays())
        self.assertIn("after 3 attempt(s)", str(caught.exception))
        logs = self._logs()
        for attempt in (1, 2, 3):
            self.assertIn(f"Attempt {attempt}/3 failed", logs)
        self.assertIn("status=503", logs)
        self.assertFalse((self.source_dir / "test_source.mp3").exists())
        self.assertEqual([], list(self.source_dir.iterdir()))

    def test_content_length_mismatch_is_retried_and_reported(self) -> None:
        truncated = HttpResponse(
            status=200,
            body=VALID_MP3,
            headers={
                "Content-Type": "audio/mpeg",
                "Content-Length": str(VALID_SIZE + 16),
            },
            truncate_at=VALID_SIZE,
        )
        valid = HttpResponse(
            status=200,
            body=VALID_MP3,
            headers={"Content-Type": "audio/mpeg"},
        )
        with LocalHttpServer([truncated, valid]) as server:
            entry = make_entry(
                server.url("/download?id=10"),
                include_size=False,
            )
            result = fetch.ensure_http_source(entry, self.source_dir)

        self.assertEqual(VALID_MP3, result.read_bytes())
        self.assertEqual(2, len(server.requests))
        self.assertEqual([1.0], self._delays())
        logs = self._logs()
        self.assertIn("Attempt 1/3 failed", logs)
        self.assertIn(f"content_length={VALID_SIZE + 16}", logs)
        self.assertIn("status=200", logs)

    def test_wrong_size_is_rejected_although_payload_is_valid_mp3(self) -> None:
        response = HttpResponse(
            status=200,
            body=VALID_MP3,
            headers={"Content-Type": "audio/mpeg"},
        )
        with LocalHttpServer([response]) as server:
            entry = make_entry(
                server.url("/download?id=4"),
                size=VALID_SIZE + 10,
            )
            with self.assertRaises(RuntimeError) as caught:
                fetch.ensure_http_source(entry, self.source_dir)

        self.assertEqual(3, len(server.requests))
        self.assertIn(f"expected {VALID_SIZE + 10}", str(caught.exception))
        self.assertIn("got", str(caught.exception))
        logs = self._logs()
        self.assertIn(f"size={VALID_SIZE}", logs)
        self.assertIn("unexpected size", logs)
        self.assertFalse((self.source_dir / "test_source.mp3").exists())

    def test_sha256_mismatch_is_retried_and_exhausts_attempts(self) -> None:
        wrong_sha = "0" * 64
        response = HttpResponse(
            status=200,
            body=VALID_MP3,
            headers={"Content-Type": "audio/mpeg"},
        )
        with LocalHttpServer([response]) as server:
            entry = make_entry(
                server.url("/download?id=5"),
                sha256=wrong_sha,
            )
            with self.assertRaises(RuntimeError) as caught:
                fetch.ensure_http_source(entry, self.source_dir)

        self.assertEqual(3, len(server.requests))
        self.assertEqual([1.0, 2.0], self._delays())
        message = str(caught.exception)
        self.assertIn("SHA-256 mismatch", message)
        self.assertIn(VALID_SHA, message)
        self.assertIn(wrong_sha, message)
        logs = self._logs()
        self.assertIn(f"sha256={VALID_SHA}", logs)
        self.assertIn(f"expected_sha256={wrong_sha}", logs)
        self.assertFalse((self.source_dir / "test_source.mp3").exists())

    def test_connection_drop_retries_then_succeeds(self) -> None:
        dropped = HttpResponse(drop_connection=True)
        valid = HttpResponse(
            status=200,
            body=VALID_MP3,
            headers={"Content-Type": "audio/mpeg"},
        )
        with LocalHttpServer([dropped, valid]) as server:
            entry = make_entry(server.url("/download?id=6"))
            result = fetch.ensure_http_source(entry, self.source_dir)

        self.assertEqual(self.source_dir / "test_source.mp3", result)
        self.assertEqual(VALID_MP3, result.read_bytes())
        self.assertEqual(2, len(server.requests))
        self.assertEqual([1.0], self._delays())
        self.assertIn("Attempt 1/3 failed", self._logs())

    def test_missing_content_length_and_content_type_are_accepted_with_valid_sha(
        self,
    ) -> None:
        response = HttpResponse(
            status=200,
            body=VALID_MP3,
            headers={"Content-Type": ""},
            send_content_length=False,
        )
        with LocalHttpServer([response]) as server:
            entry = make_entry(
                server.url("/download?id=7"),
                include_format=False,
            )
            result = fetch.ensure_http_source(entry, self.source_dir)

        destination = self.source_dir / "test_source.mp3"
        self.assertEqual(destination, result)
        self.assertEqual(VALID_MP3, destination.read_bytes())
        self.assertEqual(1, len(server.requests))
        self.assertEqual([], self._delays())

    def test_valid_cached_source_is_reused_without_network_or_delay(self) -> None:
        self.source_dir.mkdir(parents=True)
        destination = self.source_dir / "test_source.mp3"
        destination.write_bytes(VALID_MP3)
        response = HttpResponse(
            status=503,
            body=b"should not be requested",
            headers={"Content-Type": "text/plain"},
        )
        with LocalHttpServer([response]) as server:
            entry = make_entry(server.url("/download?id=8"))
            result = fetch.ensure_http_source(entry, self.source_dir)

        self.assertEqual(destination, result)
        self.assertEqual(VALID_MP3, destination.read_bytes())
        self.assertEqual([], server.requests)
        self.assertEqual([], self._delays())

    def test_failed_redownload_does_not_replace_existing_file_or_leave_temp_files(
        self,
    ) -> None:
        self.source_dir.mkdir(parents=True)
        destination = self.source_dir / "test_source.mp3"
        previous = b"previous cached file must remain intact"
        destination.write_bytes(previous)
        response = HttpResponse(
            status=200,
            body=b"<html>temporary error page</html>",
            headers={"Content-Type": "text/html"},
        )
        with LocalHttpServer([response]) as server:
            entry = make_entry(server.url("/download?id=9"))
            with self.assertRaises(RuntimeError):
                fetch.ensure_http_source(entry, self.source_dir)

        self.assertEqual(previous, destination.read_bytes())
        self.assertEqual([destination], list(self.source_dir.iterdir()))
        self.assertIn("Cached source test_source.mp3 is invalid", self._logs())

    def test_itch_json_validation_rejects_invalid_responses_and_retries(self) -> None:
        cases = [
            ("not-object", b"[]", "is not a JSON object"),
            ("missing-url", b"{}", "is missing 'url'"),
            ("empty-url", b'{"url": ""}', "empty or non-string 'url'"),
            ("whitespace-url", b'{"url": "   "}', "empty or non-string 'url'"),
            ("non-string-url", b'{"url": 123}', "empty or non-string 'url'"),
            ("null-url", b'{"url": null}', "empty or non-string 'url'"),
            (
                "invalid-json",
                b"not a json document",
                "JSONDecodeError",
            ),
            (
                "invalid-scheme",
                b'{"url": "ftp://wafusoundworks.itch.io/file"}',
                "invalid or untrusted 'url'",
            ),
            (
                "malformed-url",
                b'{"url": "https://[broken"}',
                "invalid 'url'",
            ),
            (
                "untrusted-host",
                b'{"url": "https://evil.example/file?token=super-secret-token"}',
                "invalid or untrusted 'url'",
            ),
        ]
        for stage in ("download_url", "file"):
            for name, payload, expected_reason in cases:
                with self.subTest(stage=stage, case=name):
                    self._reset_capture()
                    if self.source_dir.exists():
                        for child in self.source_dir.iterdir():
                            if child.is_file():
                                child.unlink()
                    if stage == "download_url":
                        plan = ScriptedItchPlan(first_responses=[payload])
                    else:
                        plan = ScriptedItchPlan(
                            first_responses=[VALID_ITCH_DOWNLOAD_PAGE_JSON],
                            second_responses=[payload],
                        )
                    entry = make_itch_entry()
                    with self._itch_environment(plan):
                        with self.assertRaises(RuntimeError) as caught:
                            fetch.ensure_itch_source(entry, self.source_dir)

                    self.assertIn("after 3 attempt(s)", str(caught.exception))
                    if stage == "download_url":
                        self.assertEqual(3, plan.first_requests)
                        self.assertEqual(0, plan.second_requests)
                    else:
                        self.assertEqual(3, plan.first_requests)
                        self.assertEqual(3, plan.second_requests)
                    self.assertEqual([1.0, 2.0], self._delays())
                    logs = self._logs()
                    if expected_reason == "JSONDecodeError":
                        self.assertIn("JSONDecodeError", logs)
                    else:
                        self.assertIn(expected_reason, logs)
                        self.assertIn(f"itch.io {stage} response", logs)
                    self.assertIn("Attempt 1/3 failed", logs)
                    self.assertIn("Attempt 3/3 failed", logs)
                    self.assertNotIn("super-secret-token", logs)
                    self.assertNotIn("evil.example", logs)
                    self.assertFalse((self.source_dir / "test_pack.zip").exists())
                    self.assertEqual([], list(self.source_dir.iterdir()))

    def test_itch_url_validator_allows_official_and_cdn_hosts(self) -> None:
        urls = [
            "https://wafusoundworks.itch.io/download/test-pack",
            "https://itch.io/download/test-pack",
            "https://file.itch.zone/download/test-pack",
            "https://itchio-mirror.cb031a832f44726753d6267436f3b414."
            "r2.cloudflarestorage.com/upload2/game/5353860/20506758",
            "http://wafusoundworks.itch.io/download/test-pack",
        ]
        for url in urls:
            with self.subTest(url=url):
                self.assertEqual(
                    url,
                    fetch._extract_itch_url(
                        {"url": url},
                        stage="file",
                        attempt=1,
                    ),
                )

    def test_itch_retries_after_invalid_json_and_publishes_valid_archive(self) -> None:
        plan = ScriptedItchPlan(
            first_responses=[
                b'{"url": ""}',
                VALID_ITCH_DOWNLOAD_PAGE_JSON,
            ]
        )
        entry = make_itch_entry()
        with self._itch_environment(plan):
            result = fetch.ensure_itch_source(entry, self.source_dir)

        destination = self.source_dir / "test_pack.zip"
        self.assertEqual(destination, result)
        self.assertEqual(VALID_ITCH_ZIP, destination.read_bytes())
        self.assertEqual(2, plan.first_requests)
        self.assertEqual(1, plan.second_requests)
        self.assertEqual(1, plan.download_page_requests)
        self.assertEqual([VALID_ITCH_SIGNED_URL], plan.archive_urls)
        self.assertEqual([1.0], self._delays())
        logs = self._logs()
        self.assertIn("Attempt 1/3 failed", logs)
        self.assertIn("Attempt 2/3 succeeded", logs)
        self.assertNotIn("top-secret-signature", logs)
        self.assertEqual([destination], list(self.source_dir.iterdir()))

    def test_itch_corrupt_zip_decompression_error_retries_then_succeeds(self) -> None:
        self.assertEqual(len(VALID_ITCH_ZIP), len(CORRUPT_ITCH_ZIP))
        with self.assertRaises(zlib.error):
            with zipfile.ZipFile(io.BytesIO(CORRUPT_ITCH_ZIP)) as archive:
                archive.read(ITCH_MEMBER)

        plan = ScriptedItchPlan(
            first_responses=[VALID_ITCH_DOWNLOAD_PAGE_JSON],
            archive_responses=[CORRUPT_ITCH_ZIP, VALID_ITCH_ZIP],
        )
        entry = make_itch_entry()
        with self._itch_environment(plan):
            result = fetch.ensure_itch_source(entry, self.source_dir)

        destination = self.source_dir / "test_pack.zip"
        self.assertEqual(destination, result)
        self.assertEqual(VALID_ITCH_ZIP, destination.read_bytes())
        self.assertEqual(2, len(plan.archive_urls))
        self.assertEqual([1.0], self._delays())
        logs = self._logs()
        self.assertIn("zlib.error", logs)
        self.assertIn("Attempt 1/3 failed", logs)
        self.assertIn("Attempt 2/3 succeeded", logs)
        self.assertNotIn("top-secret-signature", logs)
        self.assertEqual([destination], list(self.source_dir.iterdir()))

    def test_itch_corrupt_cached_archive_is_redownloaded_and_repaired(self) -> None:
        self.source_dir.mkdir(parents=True)
        destination = self.source_dir / "test_pack.zip"
        destination.write_bytes(CORRUPT_ITCH_ZIP)
        plan = ScriptedItchPlan(first_responses=[VALID_ITCH_DOWNLOAD_PAGE_JSON])
        entry = make_itch_entry()
        with self._itch_environment(plan):
            result = fetch.ensure_itch_source(entry, self.source_dir)

        self.assertEqual(destination, result)
        self.assertEqual(VALID_ITCH_ZIP, destination.read_bytes())
        self.assertEqual(1, len(plan.archive_urls))
        self.assertEqual([], self._delays())
        logs = self._logs()
        self.assertIn("Cached archive test_pack.zip is invalid", logs)
        self.assertIn("zlib.error", logs)
        self.assertEqual([destination], list(self.source_dir.iterdir()))

    def test_itch_exhausted_corrupt_archive_attempts_do_not_publish_file(self) -> None:
        plan = ScriptedItchPlan(
            first_responses=[VALID_ITCH_DOWNLOAD_PAGE_JSON],
            archive_responses=[CORRUPT_ITCH_ZIP],
        )
        entry = make_itch_entry()
        with self._itch_environment(plan):
            with self.assertRaises(RuntimeError) as caught:
                fetch.ensure_itch_source(entry, self.source_dir)

        self.assertIn("after 3 attempt(s)", str(caught.exception))
        self.assertEqual(3, len(plan.archive_urls))
        self.assertEqual([1.0, 2.0], self._delays())
        logs = self._logs()
        self.assertIn("zlib.error", logs)
        for attempt in (1, 2, 3):
            self.assertIn(f"Attempt {attempt}/3 failed", logs)
        self.assertNotIn("top-secret-signature", logs)
        self.assertFalse((self.source_dir / "test_pack.zip").exists())
        self.assertEqual([], list(self.source_dir.iterdir()))


if __name__ == "__main__":
    unittest.main()
