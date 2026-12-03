#!/usr/bin/env python3
"""Trusted one-shot CPython parser. Target source is data, never imported or executed."""
from __future__ import annotations

import ast
import json
import symtable
import sys
import tokenize
from io import StringIO
from typing import Any

PROTOCOL_VERSION = 1
MAX_REQUEST_BYTES = 16 * 1024 * 1024
MAX_RESPONSE_BYTES = 32 * 1024 * 1024
MAX_SOURCE_FILES = 10_000
MAX_SOURCE_BYTES = 8 * 1024 * 1024
ENGINE_ID = "cpython-ast-symtable-tokenize"


class WorkerError(Exception):
    def __init__(self, code: str, message: str) -> None:
        super().__init__(message)
        self.code = code


def count_scopes(table: symtable.SymbolTable) -> int:
    return 1 + sum(count_scopes(child) for child in table.get_children())


def read_request() -> dict[str, Any]:
    raw = sys.stdin.buffer.readline(MAX_REQUEST_BYTES + 1)
    if not raw:
        raise WorkerError("EMPTY_REQUEST", "No request frame was received.")
    if len(raw) > MAX_REQUEST_BYTES or not raw.endswith(b"\n"):
        raise WorkerError("REQUEST_TOO_LARGE", "The request exceeds the configured byte limit.")
    try:
        value = json.loads(raw)
    except (UnicodeDecodeError, json.JSONDecodeError) as error:
        raise WorkerError("INVALID_JSON", "The request is not valid UTF-8 JSON.") from error
    if not isinstance(value, dict):
        raise WorkerError("INVALID_REQUEST", "The request root must be a JSON object.")
    return value


def analyze(payload: Any) -> dict[str, Any]:
    if not isinstance(payload, dict):
        raise WorkerError("INVALID_PAYLOAD", "The analyze payload must be an object.")
    files = payload.get("files")
    if not isinstance(files, list) or not files:
        raise WorkerError("INVALID_FILES", "At least one source file is required.")
    if len(files) > MAX_SOURCE_FILES:
        raise WorkerError("FILE_LIMIT_EXCEEDED", "The request contains too many source files.")

    total_bytes = 0
    results: list[dict[str, Any]] = []
    for entry in files:
        if not isinstance(entry, dict):
            raise WorkerError("INVALID_FILE", "Each source file must be an object.")
        path, source = entry.get("path"), entry.get("source")
        if not isinstance(path, str) or not path or not isinstance(source, str):
            raise WorkerError("INVALID_FILE", "Each source file requires string path and source fields.")
        encoded = source.encode("utf-8")
        total_bytes += len(encoded)
        if len(encoded) > MAX_SOURCE_BYTES or total_bytes > MAX_REQUEST_BYTES:
            raise WorkerError("SOURCE_LIMIT_EXCEEDED", "Source input exceeds the configured byte budget.")
        try:
            tree = ast.parse(source, filename=path, mode="exec", type_comments=True)
            table = symtable.symtable(source, path, "exec")
            tokens = list(tokenize.generate_tokens(StringIO(source).readline))
        except (SyntaxError, ValueError, tokenize.TokenError) as error:
            results.append({
                "path": path, "status": "incomplete",
                "syntaxError": {
                    "type": type(error).__name__, "message": str(error),
                    "line": getattr(error, "lineno", None),
                    "column": getattr(error, "offset", None),
                },
                "nodeCount": 0, "scopeCount": 0, "tokenCount": 0,
            })
            continue
        results.append({
            "path": path, "status": "parsed",
            "nodeCount": sum(1 for _ in ast.walk(tree)),
            "scopeCount": count_scopes(table),
            "tokenCount": len(tokens),
            "moduleName": table.get_name(),
        })
    return {
        "engineId": ENGINE_ID, "engineVersion": sys.version.split()[0],
        "protocolVersion": PROTOCOL_VERSION, "files": results,
        "analyzedFileCount": sum(item["status"] == "parsed" for item in results),
        "incompleteFileCount": sum(item["status"] != "parsed" for item in results),
        "sourceBytes": total_bytes,
    }


def handle(request: dict[str, Any]) -> dict[str, Any]:
    request_id = request.get("requestId")
    if not isinstance(request_id, str) or not request_id:
        raise WorkerError("INVALID_REQUEST_ID", "A non-empty requestId is required.")
    if request.get("protocolVersion") != PROTOCOL_VERSION:
        raise WorkerError("UNSUPPORTED_PROTOCOL_VERSION", "The requested protocol version is unsupported.")
    operation = request.get("operation")
    if operation == "handshake":
        result = {
            "protocolVersion": PROTOCOL_VERSION, "engineId": ENGINE_ID,
            "maxRequestBytes": MAX_REQUEST_BYTES, "maxResponseBytes": MAX_RESPONSE_BYTES,
            "capabilities": ["ast", "symtable", "tokenize"],
        }
    elif operation == "analyze":
        result = analyze(request.get("payload"))
    else:
        raise WorkerError("UNSUPPORTED_OPERATION", "The requested operation is unsupported.")
    return {"protocolVersion": PROTOCOL_VERSION, "requestId": request_id, "status": "ok", "result": result}


def main() -> int:
    try:
        request = read_request()
        response = handle(request)
    except WorkerError as error:
        response = {
            "protocolVersion": PROTOCOL_VERSION,
            "requestId": request.get("requestId") if "request" in locals() else None,
            "status": "error", "error": {"code": error.code, "message": str(error)},
        }
    except Exception:
        response = {
            "protocolVersion": PROTOCOL_VERSION, "requestId": None,
            "status": "error",
            "error": {"code": "INTERNAL_ERROR", "message": "The worker failed unexpectedly."},
        }
    encoded = json.dumps(response, ensure_ascii=False, separators=(",", ":"), sort_keys=True).encode("utf-8")
    if len(encoded) > MAX_RESPONSE_BYTES:
        encoded = json.dumps({
            "protocolVersion": PROTOCOL_VERSION, "requestId": response.get("requestId"),
            "status": "error",
            "error": {"code": "RESPONSE_TOO_LARGE", "message": "The response exceeds the configured byte limit."},
        }, separators=(",", ":"), sort_keys=True).encode("utf-8")
    sys.stdout.buffer.write(encoded + b"\n")
    sys.stdout.buffer.flush()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
