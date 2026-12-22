from __future__ import annotations

import base64
import contextlib
import hashlib
import io
import socket
import sys
import tempfile
import threading
import unittest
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


if __name__ == "__main__":
    unittest.main()
