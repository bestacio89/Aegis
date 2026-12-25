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

SUPPORTED_PROTOCOL_VERSIONS = (1, 2, 3, 4)
MAX_REQUEST_BYTES = 16 * 1024 * 1024
MAX_RESPONSE_BYTES = 32 * 1024 * 1024
MAX_SOURCE_FILES = 10_000
MAX_SOURCE_BYTES = 8 * 1024 * 1024
MAX_FACTS_PER_FILE = 10_000
MAX_FACTS_PER_REQUEST = 50_000
MAX_EXPORT_NAMES_PER_FILE = 10_000
ENGINE_ID = "cpython-ast-symtable-tokenize"


class WorkerError(Exception):
    def __init__(self, code: str, message: str) -> None:
        super().__init__(message)
        self.code = code


class FactCollector(ast.NodeVisitor):
    """Extract bounded, source-located syntax facts without resolving or executing them."""

    def __init__(self, maximum_facts: int, capture_syntax: bool, capture_structured: bool = False) -> None:
        self.maximum_facts = maximum_facts
        self.capture_syntax = capture_syntax
        self.capture_structured = capture_structured
        self.declarations: list[dict[str, Any]] = []
        self.imports: list[dict[str, Any]] = []
        self.syntax_facts: list[dict[str, Any]] = []
        self.scope: list[str] = []
        self.conditional_depth = 0
        self.omitted_fact_count = 0
        self.explicit_exports: list[str] | None = None
        self.exports_complete = True
        self._exports_assignment_seen = False

    @property
    def fact_count(self) -> int:
        return len(self.declarations) + len(self.imports) + len(self.syntax_facts)

    def _append(self, target: list[dict[str, Any]], fact: dict[str, Any]) -> None:
        if self.fact_count < self.maximum_facts:
            target.append(fact)
        else:
            self.omitted_fact_count += 1

    def _location(self, node: ast.AST) -> dict[str, int | None]:
        return {
            "line": getattr(node, "lineno", None),
            "column": getattr(node, "col_offset", None),
            "endLine": getattr(node, "end_lineno", None),
            "endColumn": getattr(node, "end_col_offset", None),
        }

    def _visit_declaration(self, node: ast.ClassDef | ast.FunctionDef | ast.AsyncFunctionDef,
                            kind: str) -> None:
        qualified_name = ".".join([*self.scope, node.name])
        self._append(self.declarations, {
            "kind": kind, "name": node.name, "qualifiedName": qualified_name,
            "scope": ".".join(self.scope),
            "moduleLevel": not self.scope and self.conditional_depth == 0,
            **self._location(node),
        })
        self._syntax_fact("bindingMutation", node, name=node.name)

        # Decorators, bases, defaults and annotations are evaluated in the
        # enclosing scope, not in the declaration body being introduced.
        header_expressions: list[ast.AST] = []
        if isinstance(node, ast.ClassDef):
            for base in node.bases:
                self._syntax_fact(
                    "classBase",
                    base,
                    **({
                        "declarationIdentity": qualified_name,
                        "declarationKind": kind,
                    } if self.capture_structured else {}),
                )
                header_expressions.append(base)
            header_expressions.extend(keyword.value for keyword in node.keywords)
        else:
            header_expressions.extend(node.args.defaults)
            header_expressions.extend(
                default for default in node.args.kw_defaults if default is not None
            )
            arguments = [
                *node.args.posonlyargs,
                *node.args.args,
                *node.args.kwonlyargs,
            ]
            if node.args.vararg is not None:
                arguments.append(node.args.vararg)
            if node.args.kwarg is not None:
                arguments.append(node.args.kwarg)
            header_expressions.extend(
                argument.annotation
                for argument in arguments
                if argument.annotation is not None
            )
            if node.returns is not None:
                header_expressions.append(node.returns)

        header_expressions.extend(getattr(node, "type_params", ()))
        if self.capture_structured and isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef)):
            positional_only = {id(argument) for argument in node.args.posonlyargs}
            positional = {id(argument) for argument in node.args.args}
            keyword_only = {id(argument) for argument in node.args.kwonlyargs}
            positional_defaults = [
                *node.args.posonlyargs, *node.args.args
            ][-len(node.args.defaults):] if node.args.defaults else []
            defaults = {id(argument) for argument in positional_defaults}
            defaults.update(
                id(argument)
                for argument, default in zip(node.args.kwonlyargs, node.args.kw_defaults)
                if default is not None
            )
            for argument in [
                *node.args.posonlyargs, *node.args.args,
                *([node.args.vararg] if node.args.vararg is not None else []),
                *node.args.kwonlyargs,
                *([node.args.kwarg] if node.args.kwarg is not None else []),
            ]:
                parameter_kind = (
                    "positionalOnly" if id(argument) in positional_only else
                    "positionalOrKeyword" if id(argument) in positional else
                    "varPositional" if argument is node.args.vararg else
                    "keywordOnly" if id(argument) in keyword_only else "varKeyword"
                )
                annotation = argument.annotation
                self._syntax_fact(
                    "parameter", annotation if annotation is not None else argument,
                    declarationIdentity=qualified_name,
                    declarationKind=kind,
                    name=argument.arg,
                    parameterKind=parameter_kind,
                    hasAnnotation=annotation is not None,
                    annotationExpression=self._expression(annotation) if annotation is not None else None,
                    hasDefault=id(argument) in defaults,
                )
            if node.returns is not None:
                self._syntax_fact(
                    "returnAnnotation", node.returns,
                    declarationIdentity=qualified_name,
                    declarationKind=kind,
                )
        for decorator in node.decorator_list:
            self._syntax_fact(
                "decorator", decorator,
                **({
                    "declarationIdentity": qualified_name,
                    "declarationKind": kind,
                } if self.capture_structured else {}),
            )
            self.visit(decorator)
        for expression in header_expressions:
            self.visit(expression)

        self.scope.append(node.name)
        if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef)):
            arguments = [
                *node.args.posonlyargs,
                *node.args.args,
                *node.args.kwonlyargs,
            ]
            if node.args.vararg is not None:
                arguments.append(node.args.vararg)
            if node.args.kwarg is not None:
                arguments.append(node.args.kwarg)
            for argument in arguments:
                self._syntax_fact("bindingMutation", argument, name=argument.arg)
        for statement in node.body:
            self.visit(statement)
        self.scope.pop()


    @staticmethod
    def _expression(node: ast.AST) -> str:
        try:
            return ast.unparse(node)
        except (ValueError, TypeError):
            return "<unavailable>"

    @staticmethod
    def _literal_value(node: ast.expr) -> tuple[bool, Any]:
        if isinstance(node, ast.Constant) and isinstance(node.value, (str, int, float, bool, type(None))):
            return True, node.value
        return False, None

    def _syntax_fact(self, kind: str, node: ast.AST, **values: Any) -> None:
        if not self.capture_syntax:
            return
        self._append(self.syntax_facts, {
            "kind": kind,
            "expression": self._expression(node),
            "scope": ".".join(self.scope),
            "isConditional": self.conditional_depth > 0,
            **values,
            **self._location(node),
        })

    def visit_ClassDef(self, node: ast.ClassDef) -> None:
        self._visit_declaration(node, "class")
        # _visit_declaration traverses class children, so record bases before traversal.

    def visit_FunctionDef(self, node: ast.FunctionDef) -> None:
        self._visit_declaration(node, "function")

    def visit_AsyncFunctionDef(self, node: ast.AsyncFunctionDef) -> None:
        self._visit_declaration(node, "asyncFunction")

    def visit_Call(self, node: ast.Call) -> None:
        literal_arguments: list[Any] = []
        arguments_complete = True
        arguments = [*node.args, *(keyword.value for keyword in node.keywords)]
        for argument in arguments:
            is_literal, value = self._literal_value(argument)
            if is_literal and len(literal_arguments) < 16:
                literal_arguments.append(value)
            else:
                arguments_complete = False
        callee = self._expression(node.func)
        self._syntax_fact(
            "call",
            node,
            callee=callee,
            literalArguments=literal_arguments,
            argumentsComplete=arguments_complete and len(arguments) <= 16,
            **({"argumentCount": len(arguments)} if self.capture_structured else {}),
        )
        if self.capture_structured:
            for argument in node.args:
                self._syntax_fact(
                    "callArgument", argument,
                    callee=callee,
                    argumentKind="starred" if isinstance(argument, ast.Starred) else "positional",
                    callLine=getattr(node, "lineno", None),
                    callColumn=getattr(node, "col_offset", None),
                )
            for keyword in node.keywords:
                self._syntax_fact(
                    "callArgument", keyword.value,
                    callee=callee,
                    argumentKind="keyword" if keyword.arg is not None else "keywordExpansion",
                    keywordName=keyword.arg,
                    callLine=getattr(node, "lineno", None),
                    callColumn=getattr(node, "col_offset", None),
                )
        self.generic_visit(node)

    def visit_Attribute(self, node: ast.Attribute) -> None:
        self._syntax_fact(
            "attribute",
            node,
            receiver=self._expression(node.value),
            member=node.attr,
        )
        self.generic_visit(node)

    @staticmethod
    def _bound_names(target: ast.AST) -> list[str]:
        if isinstance(target, ast.Name):
            return [target.id]
        if isinstance(target, (ast.Tuple, ast.List)):
            return [
                name
                for element in target.elts
                for name in FactCollector._bound_names(element)
            ]
        if isinstance(target, ast.Starred):
            return FactCollector._bound_names(target.value)
        return []

    def _record_binding_mutations(self, target: ast.AST) -> None:
        for name in self._bound_names(target):
            self._syntax_fact("bindingMutation", target, name=name)

    def _record_assignment(self, node: ast.AST, target: ast.AST, value: ast.AST | None, operator: str) -> None:
        if self.capture_structured:
            self._syntax_fact(
                "assignment", node,
                targetExpression=self._expression(target),
                valueExpression=self._expression(value) if value is not None else None,
                operator=operator,
                name=target.id if isinstance(target, ast.Name) else None,
            )

    def visit_Assign(self, node: ast.Assign) -> None:
        for target in node.targets:
            self._record_binding_mutations(target)
            self._record_assignment(node, target, node.value, "=")
        if any(isinstance(target, ast.Name) and target.id == "__all__" for target in node.targets):
            self._record_exports_assignment(node.value)
        self.generic_visit(node)

    def visit_AnnAssign(self, node: ast.AnnAssign) -> None:
        self._record_binding_mutations(node.target)
        self._record_assignment(node, node.target, node.value, ":")
        if isinstance(node.target, ast.Name) and node.target.id == "__all__":
            if node.value is None:
                self._record_exports_assignment(ast.Constant(value=None))
            else:
                self._record_exports_assignment(node.value)
        self.generic_visit(node)

    def visit_AugAssign(self, node: ast.AugAssign) -> None:
        self._record_binding_mutations(node.target)
        self._record_assignment(node, node.target, node.value, type(node.op).__name__)
        if (isinstance(node.target, ast.Name) and node.target.id == "__all__"
                and not self.scope):
            self._exports_assignment_seen = True
            self.explicit_exports = None
            self.exports_complete = False
        self.generic_visit(node)

    def visit_NamedExpr(self, node: ast.NamedExpr) -> None:
        self._record_binding_mutations(node.target)
        self._record_assignment(node, node.target, node.value, ":=")
        self.generic_visit(node)

    def visit_ExceptHandler(self, node: ast.ExceptHandler) -> None:
        if node.name is not None:
            self._syntax_fact("bindingMutation", node, name=node.name)
        self.generic_visit(node)

    def visit_Import(self, node: ast.Import) -> None:
        for alias in node.names:
            self._append(self.imports, {
                "kind": "import", "module": alias.name, "name": None,
                "alias": alias.asname, "level": 0, "scope": ".".join(self.scope),
                "moduleLevel": not self.scope and self.conditional_depth == 0,
                **({"isConditional": self.conditional_depth > 0} if self.capture_syntax else {}),
                **self._location(node),
            })

    def visit_ImportFrom(self, node: ast.ImportFrom) -> None:
        for alias in node.names:
            self._append(self.imports, {
                "kind": "from", "module": node.module, "name": alias.name,
                "alias": alias.asname, "level": node.level, "scope": ".".join(self.scope),
                "moduleLevel": not self.scope and self.conditional_depth == 0,
                **({"isConditional": self.conditional_depth > 0} if self.capture_syntax else {}),
                **self._location(node),
            })

    def _visit_conditional(self, node: ast.AST) -> None:
        self.conditional_depth += 1
        self.generic_visit(node)
        self.conditional_depth -= 1

    def visit_If(self, node: ast.If) -> None:
        self._visit_conditional(node)

    def visit_For(self, node: ast.For) -> None:
        self._record_binding_mutations(node.target)
        self._visit_conditional(node)

    def visit_AsyncFor(self, node: ast.AsyncFor) -> None:
        self._record_binding_mutations(node.target)
        self._visit_conditional(node)

    def visit_While(self, node: ast.While) -> None:
        self._visit_conditional(node)

    def visit_With(self, node: ast.With) -> None:
        for item in node.items:
            if item.optional_vars is not None:
                self._record_binding_mutations(item.optional_vars)
        self._visit_conditional(node)

    def visit_AsyncWith(self, node: ast.AsyncWith) -> None:
        for item in node.items:
            if item.optional_vars is not None:
                self._record_binding_mutations(item.optional_vars)
        self._visit_conditional(node)

    def visit_Try(self, node: ast.Try) -> None:
        self._visit_conditional(node)

    def visit_TryStar(self, node: ast.TryStar) -> None:
        self._visit_conditional(node)

    def visit_Match(self, node: ast.Match) -> None:
        for case in node.cases:
            self._record_match_bindings(case.pattern)
        self._visit_conditional(node)

    def _record_match_bindings(self, pattern: ast.pattern) -> None:
        if isinstance(pattern, ast.MatchAs) and pattern.name is not None:
            self._syntax_fact("bindingMutation", pattern, name=pattern.name)
        elif isinstance(pattern, ast.MatchStar) and pattern.name is not None:
            self._syntax_fact("bindingMutation", pattern, name=pattern.name)
        elif isinstance(pattern, ast.MatchMapping) and pattern.rest is not None:
            self._syntax_fact("bindingMutation", pattern, name=pattern.rest)
        for child in ast.iter_child_nodes(pattern):
            if isinstance(child, ast.pattern):
                self._record_match_bindings(child)

    def visit_Delete(self, node: ast.Delete) -> None:
        for target in node.targets:
            self._record_binding_mutations(target)
        self.generic_visit(node)

    def visit_Global(self, node: ast.Global) -> None:
        for name in node.names:
            self._syntax_fact("bindingMutation", node, name=name)
    
    def visit_Nonlocal(self, node: ast.Nonlocal) -> None:
        for name in node.names:
            self._syntax_fact("bindingMutation", node, name=name)

    def visit_TypeAlias(self, node: ast.TypeAlias) -> None:
        self._record_binding_mutations(node.name)
        self.generic_visit(node)

    def visit_comprehension(self, node: ast.comprehension) -> None:
        self._record_binding_mutations(node.target)
        self.generic_visit(node)

    def visit_Lambda(self, node: ast.Lambda) -> None:
        arguments = [
            *node.args.posonlyargs,
            *node.args.args,
            *node.args.kwonlyargs,
        ]
        if node.args.vararg is not None:
            arguments.append(node.args.vararg)
        if node.args.kwarg is not None:
            arguments.append(node.args.kwarg)
        for argument in arguments:
            self._syntax_fact("bindingMutation", argument, name=argument.arg)
        self.generic_visit(node)

    @staticmethod
    def _literal_export_names(value: ast.expr) -> list[str] | None:
        if not isinstance(value, (ast.List, ast.Tuple)):
            return None
        names: list[str] = []
        for element in value.elts:
            if not isinstance(element, ast.Constant) or not isinstance(element.value, str):
                return None
            names.append(element.value)
        if len(names) > MAX_EXPORT_NAMES_PER_FILE:
            return None
        return names

    def _record_exports_assignment(self, value: ast.expr) -> None:
        if self.scope:
            return
        if self.conditional_depth > 0:
            self._exports_assignment_seen = True
            self.explicit_exports = None
            self.exports_complete = False
            return
        if self._exports_assignment_seen:
            self.explicit_exports = None
            self.exports_complete = False
            return
        self._exports_assignment_seen = True
        names = self._literal_export_names(value)
        if names is None:
            self.explicit_exports = None
            self.exports_complete = False
        else:
            self.explicit_exports = names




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


def analyze(payload: Any, protocol_version: int) -> dict[str, Any]:
    if not isinstance(payload, dict):
        raise WorkerError("INVALID_PAYLOAD", "The analyze payload must be an object.")
    files = payload.get("files")
    if not isinstance(files, list) or not files:
        raise WorkerError("INVALID_FILES", "At least one source file is required.")
    if len(files) > MAX_SOURCE_FILES:
        raise WorkerError("FILE_LIMIT_EXCEEDED", "The request contains too many source files.")

    total_bytes = 0
    remaining_facts = MAX_FACTS_PER_REQUEST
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
            result = {
                "path": path, "status": "incomplete",
                "syntaxError": {
                    "type": type(error).__name__, "message": str(error),
                    "line": getattr(error, "lineno", None),
                    "column": getattr(error, "offset", None),
                },
                "nodeCount": 0, "scopeCount": 0, "tokenCount": 0,
            }
            if protocol_version >= 2:
                result.update({
                    "declarations": [], "imports": [],
                    "factsComplete": False, "omittedFactCount": 0,
                    "exports": None, "exportsComplete": False,
                })
            if protocol_version >= 3:
                result["syntaxFacts"] = []
            results.append(result)
            continue

        result = {
            "path": path, "status": "parsed",
            "nodeCount": sum(1 for _ in ast.walk(tree)),
            "scopeCount": count_scopes(table),
            "tokenCount": len(tokens),
            "moduleName": table.get_name(),
        }
        if protocol_version >= 2:
            collector = FactCollector(min(MAX_FACTS_PER_FILE, remaining_facts), protocol_version >= 3, protocol_version >= 4)
            collector.visit(tree)
            remaining_facts -= collector.fact_count
            result.update({
                "declarations": collector.declarations,
                "imports": collector.imports,
                "factsComplete": collector.omitted_fact_count == 0,
                "omittedFactCount": collector.omitted_fact_count,
                "exports": collector.explicit_exports,
                "exportsComplete": collector.exports_complete,
            })
        if protocol_version >= 3:
            result["syntaxFacts"] = collector.syntax_facts
        results.append(result)

    response = {
        "engineId": ENGINE_ID, "engineVersion": sys.version.split()[0],
        "protocolVersion": protocol_version, "files": results,
        "analyzedFileCount": sum(item["status"] == "parsed" for item in results),
        "incompleteFileCount": sum(item["status"] != "parsed" for item in results),
        "sourceBytes": total_bytes,
    }
    if protocol_version >= 2:
        response["factLimitExceeded"] = any(
            item.get("omittedFactCount", 0) > 0 for item in results
        )
    return response


def handle(request: dict[str, Any]) -> dict[str, Any]:
    request_id = request.get("requestId")
    if not isinstance(request_id, str) or not request_id:
        raise WorkerError("INVALID_REQUEST_ID", "A non-empty requestId is required.")
    protocol_version = request.get("protocolVersion")
    if protocol_version not in SUPPORTED_PROTOCOL_VERSIONS:
        raise WorkerError("UNSUPPORTED_PROTOCOL_VERSION", "The requested protocol version is unsupported.")
    operation = request.get("operation")
    if operation == "handshake":
        capabilities = ["ast", "symtable", "tokenize"]
        if protocol_version >= 2:
            capabilities.extend(["declarations", "imports", "sourceLocations", "boundedFacts", "literalExports"])
        if protocol_version >= 3:
            capabilities.extend(["decorators", "calls", "attributes", "classBases", "literalArguments", "bindingMutations"])
        if protocol_version >= 4:
            capabilities.extend(["functionParameters", "returnAnnotations", "callArguments", "declarationDecorators", "assignments"])
        result = {
            "protocolVersion": protocol_version, "engineId": ENGINE_ID,
            "maxRequestBytes": MAX_REQUEST_BYTES, "maxResponseBytes": MAX_RESPONSE_BYTES,
            "capabilities": capabilities,
        }
    elif operation == "analyze":
        result = analyze(request.get("payload"), protocol_version)
    else:
        raise WorkerError("UNSUPPORTED_OPERATION", "The requested operation is unsupported.")
    return {
        "protocolVersion": protocol_version, "requestId": request_id,
        "status": "ok", "result": result,
    }


def main() -> int:
    try:
        request = read_request()
        response = handle(request)
    except WorkerError as error:
        request_version = request.get("protocolVersion", 1) if "request" in locals() else 1
        response = {
            "protocolVersion": request_version,
            "requestId": request.get("requestId") if "request" in locals() else None,
            "status": "error", "error": {"code": error.code, "message": str(error)},
        }
    except Exception:
        response = {
            "protocolVersion": 1, "requestId": None,
            "status": "error",
            "error": {"code": "INTERNAL_ERROR", "message": "The worker failed unexpectedly."},
        }
    encoded = json.dumps(response, ensure_ascii=False, separators=(",", ":"), sort_keys=True).encode("utf-8")
    if len(encoded) > MAX_RESPONSE_BYTES:
        encoded = json.dumps({
            "protocolVersion": response.get("protocolVersion", 1),
            "requestId": response.get("requestId"), "status": "error",
            "error": {"code": "RESPONSE_TOO_LARGE", "message": "The response exceeds the configured byte limit."},
        }, separators=(",", ":"), sort_keys=True).encode("utf-8")
    sys.stdout.buffer.write(encoded + b"\n")
    sys.stdout.buffer.flush()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
