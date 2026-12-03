import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

WORKER = Path(__file__).resolve().parents[1] / "worker.py"


def invoke(request: dict) -> dict:
    process = subprocess.run(
        [sys.executable, "-I", "-S", str(WORKER)],
        input=(json.dumps(request) + "\n").encode("utf-8"),
        stdout=subprocess.PIPE,
        stderr=subprocess.PIPE,
        check=False,
        timeout=10,
        cwd=WORKER.parent,
        env={"PATH": str(Path(sys.executable).parent)},
    )
    if process.returncode != 0:
        raise AssertionError(process.stderr.decode("utf-8", errors="replace"))
    return json.loads(process.stdout.decode("utf-8"))


class WorkerProtocolTests(unittest.TestCase):
    def test_handshake_reports_cpython_capabilities(self) -> None:
        response = invoke({"protocolVersion": 1, "requestId": "handshake", "operation": "handshake"})
        self.assertEqual("ok", response["status"])
        self.assertEqual(["ast", "symtable", "tokenize"], response["result"]["capabilities"])

    def test_analysis_parses_source_without_executing_it(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            marker = Path(directory) / "executed.txt"
            source = f"from pathlib import Path\nPath({str(marker)!r}).write_text('executed')\ndef handler():\n    return 42\n"
            response = invoke({
                "protocolVersion": 1, "requestId": "analysis", "operation": "analyze",
                "payload": {"files": [{"path": "app.py", "source": source}]},
            })
            self.assertEqual("ok", response["status"])
            self.assertEqual(1, response["result"]["analyzedFileCount"])
            self.assertEqual("parsed", response["result"]["files"][0]["status"])
            self.assertGreater(response["result"]["files"][0]["scopeCount"], 1)
            self.assertFalse(marker.exists())

    def test_syntax_errors_are_explicitly_incomplete(self) -> None:
        response = invoke({
            "protocolVersion": 1, "requestId": "syntax", "operation": "analyze",
            "payload": {"files": [{"path": "broken.py", "source": "def broken(:\n"}]},
        })
        self.assertEqual("ok", response["status"])
        self.assertEqual(0, response["result"]["analyzedFileCount"])
        self.assertEqual(1, response["result"]["incompleteFileCount"])

    def test_oversized_source_is_rejected(self) -> None:
        response = invoke({
            "protocolVersion": 1, "requestId": "source-budget", "operation": "analyze",
            "payload": {"files": [{"path": "large.py", "source": "x" * (8 * 1024 * 1024 + 1)}]},
        })
        self.assertEqual("error", response["status"])
        self.assertEqual("SOURCE_LIMIT_EXCEEDED", response["error"]["code"])

    def test_unsupported_protocol_is_rejected(self) -> None:
        response = invoke({"protocolVersion": 99, "requestId": "version", "operation": "handshake"})
        self.assertEqual("error", response["status"])
        self.assertEqual("UNSUPPORTED_PROTOCOL_VERSION", response["error"]["code"])


if __name__ == "__main__":
    unittest.main()
