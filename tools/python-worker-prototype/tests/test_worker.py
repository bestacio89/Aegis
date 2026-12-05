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
        timeout=20,
        cwd=WORKER.parent,
        env={"PATH": str(Path(sys.executable).parent)},
    )
    if process.returncode != 0:
        raise AssertionError(process.stderr.decode("utf-8", errors="replace"))
    return json.loads(process.stdout.decode("utf-8"))


def analyze_request(source: str, protocol_version: int = 2) -> dict:
    return {
        "protocolVersion": protocol_version, "requestId": "analysis",
        "operation": "analyze", "payload": {"files": [{"path": "app.py", "source": source}]},
    }


class WorkerProtocolTests(unittest.TestCase):
    def test_v1_handshake_preserves_original_capabilities(self) -> None:
        response = invoke({"protocolVersion": 1, "requestId": "handshake", "operation": "handshake"})
        self.assertEqual("ok", response["status"])
        self.assertEqual(1, response["protocolVersion"])
        self.assertEqual(["ast", "symtable", "tokenize"], response["result"]["capabilities"])

    def test_v1_analysis_preserves_original_response_shape(self) -> None:
        response = invoke(analyze_request("def handler():\n    return 42\n", 1))
        self.assertEqual("ok", response["status"])
        file_result = response["result"]["files"][0]
        self.assertEqual("parsed", file_result["status"])
        self.assertNotIn("declarations", file_result)
        self.assertNotIn("imports", file_result)

    def test_v2_handshake_advertises_structured_facts(self) -> None:
        response = invoke({"protocolVersion": 2, "requestId": "handshake-v2", "operation": "handshake"})
        self.assertEqual(2, response["protocolVersion"])
        self.assertIn("declarations", response["result"]["capabilities"])
        self.assertIn("imports", response["result"]["capabilities"])
        self.assertIn("literalExports", response["result"]["capabilities"])
        self.assertIn("boundedFacts", response["result"]["capabilities"])

    def test_v2_does_not_emit_or_charge_framework_syntax_facts(self) -> None:
        source = "@router.get('/items')\nclass ItemView(BaseView):\n    pass\n"
        file_result = invoke(analyze_request(source, 2))["result"]["files"][0]
        self.assertNotIn("syntaxFacts", file_result)
        self.assertTrue(file_result["factsComplete"])

    def test_v3_extracts_decorators_calls_attributes_and_class_bases(self) -> None:
        source = (
            "from fastapi import APIRouter\n"
            "router = APIRouter()\n"
            "@router.get('/items')\n"
            "class ItemView(BaseView):\n"
            "    def list_items(self):\n"
            "        return service.fetch(limit=10, dynamic=runtime_limit)\n"
        )
        response = invoke(analyze_request(source, 3))
        self.assertEqual("ok", response["status"])
        file_result = response["result"]["files"][0]
        facts = file_result["syntaxFacts"]
        kinds = [fact["kind"] for fact in facts]
        self.assertIn("decorator", kinds)
        self.assertIn("call", kinds)
        self.assertIn("attribute", kinds)
        self.assertIn("classBase", kinds)
        decorator = next(fact for fact in facts if fact["kind"] == "decorator")
        self.assertEqual("router.get('/items')", decorator["expression"])
        self.assertEqual(3, decorator["line"])
        call = next(fact for fact in facts if fact["kind"] == "call"
                    and fact.get("callee") == "service.fetch")
        self.assertEqual([10], call["literalArguments"])
        self.assertFalse(call["argumentsComplete"])
        attribute = next(fact for fact in facts if fact["kind"] == "attribute"
                         and fact.get("member") == "get")
        self.assertEqual("router", attribute["receiver"])
        decorator_call = next(fact for fact in facts
                              if fact["kind"] == "call"
                              and fact.get("callee") == "router.get")
        self.assertEqual("", decorator_call["scope"])
        self.assertEqual("ItemView.list_items", call["scope"])
        class_base = next(fact for fact in facts if fact["kind"] == "classBase")
        self.assertEqual("BaseView", class_base["expression"])
        self.assertNotIn("declarationIdentity", class_base)
        self.assertNotIn("declarationKind", class_base)
        self.assertTrue(file_result["factsComplete"])

    def test_v3_handshake_advertises_framework_neutral_syntax_facts(self) -> None:
        response = invoke({"protocolVersion": 3, "requestId": "handshake-v3", "operation": "handshake"})
        capabilities = response["result"]["capabilities"]
        self.assertIn("decorators", capabilities)
        self.assertIn("calls", capabilities)
        self.assertIn("attributes", capabilities)
        self.assertIn("classBases", capabilities)
        self.assertIn("literalArguments", capabilities)
        self.assertIn("bindingMutations", capabilities)

    def test_v4_handshake_advertises_structured_architecture_evidence(self) -> None:
        response = invoke({"protocolVersion": 4, "requestId": "handshake-v4", "operation": "handshake"})
        capabilities = response["result"]["capabilities"]
        for capability in (
            "functionParameters", "returnAnnotations", "callArguments",
            "declarationDecorators", "assignments",
        ):
            self.assertIn(capability, capabilities)

    def test_v4_correlates_parameters_return_annotations_and_decorators_to_declarations(self) -> None:
        source = (
            "@route\n"
            "def handle(command: CreateOrder, /, correlation_id: str = 'x', "
            "*items: Item, timeout: float, **options: object) -> Result:\n"
            "    return Result()\n"
        )
        file_result = invoke(analyze_request(source, 4))["result"]["files"][0]
        facts = file_result["syntaxFacts"]
        decorator = next(fact for fact in facts if fact["kind"] == "decorator")
        self.assertEqual("handle", decorator["declarationIdentity"])
        self.assertEqual("function", decorator["declarationKind"])
        parameters = {
            fact["name"]: fact
            for fact in facts
            if fact["kind"] == "parameter"
        }
        self.assertEqual("positionalOnly", parameters["command"]["parameterKind"])
        self.assertEqual("CreateOrder", parameters["command"]["annotationExpression"])
        self.assertFalse(parameters["command"]["hasDefault"])
        self.assertEqual("positionalOrKeyword", parameters["correlation_id"]["parameterKind"])
        self.assertTrue(parameters["correlation_id"]["hasDefault"])
        self.assertEqual("varPositional", parameters["items"]["parameterKind"])
        self.assertEqual("keywordOnly", parameters["timeout"]["parameterKind"])
        self.assertEqual("varKeyword", parameters["options"]["parameterKind"])
        return_annotation = next(fact for fact in facts if fact["kind"] == "returnAnnotation")
        self.assertEqual("handle", return_annotation["declarationIdentity"])
        self.assertEqual("Result", return_annotation["expression"])

    def test_v4_correlates_class_bases_to_the_owning_declaration(self) -> None:
        source = (
            "class Envelope(\\n"
            "    contracts.Message[CreateOrder],\\n"
            "    mixins.Auditable,\\n"
            "):\\n"
            "    class Nested(InnerContract):\\n"
            "        pass\\n"
        )
        facts = invoke(analyze_request(source, 4))["result"]["files"][0]["syntaxFacts"]
        class_bases = [fact for fact in facts if fact["kind"] == "classBase"]
        self.assertEqual(
            [("Envelope", "class", "contracts.Message[CreateOrder]"),
             ("Envelope", "class", "mixins.Auditable"),
             ("Envelope.Nested", "class", "InnerContract")],
            [(fact["declarationIdentity"], fact["declarationKind"], fact["expression"])
             for fact in class_bases],
        )
        self.assertEqual([2, 3, 5], [fact["line"] for fact in class_bases])

    def test_v4_preserves_call_argument_kinds_and_parent_call_location(self) -> None:
        source = (
            "def handle(command, *items, correlation_id=None, **options):\n"
            "    return dispatcher.send(command, *items, correlation_id=correlation_id, **options)\n"
        )
        facts = invoke(analyze_request(source, 4))["result"]["files"][0]["syntaxFacts"]
        arguments = [fact for fact in facts if fact["kind"] == "callArgument"]
        self.assertEqual(
            ["positional", "starred", "keyword", "keywordExpansion"],
            [fact["argumentKind"] for fact in arguments],
        )
        self.assertEqual("correlation_id", arguments[2]["keywordName"])
        self.assertTrue(all(fact["callee"] == "dispatcher.send" for fact in arguments))
        self.assertEqual(2, arguments[0]["callLine"])
        self.assertEqual(arguments[0]["callColumn"], arguments[-1]["callColumn"])

    def test_v4_emits_bounded_assignment_observations_without_resolving_targets(self) -> None:
        source = (
            "class Handler:\n"
            "    def __init__(self, repository):\n"
            "        self.repository = repository\n"
            "        self.cache: Cache = build_cache()\n"
            "        self.retries += 1\n"
        )
        facts = invoke(analyze_request(source, 4))["result"]["files"][0]["syntaxFacts"]
        assignments = [fact for fact in facts if fact["kind"] == "assignment"]
        self.assertEqual(
            [("self.repository", "repository", "="),
             ("self.cache", "build_cache()", ":"),
             ("self.retries", "1", "Add")],
            [(fact["targetExpression"], fact["valueExpression"], fact["operator"])
             for fact in assignments],
        )
        self.assertTrue(all(fact["scope"] == "Handler.__init__" for fact in assignments))

    def test_v3_does_not_emit_v4_structured_architecture_facts(self) -> None:
        source = "def handle(command: Command) -> Result:\n    return dispatch(command)\n"
        facts = invoke(analyze_request(source, 3))["result"]["files"][0]["syntaxFacts"]
        self.assertNotIn("parameter", [fact["kind"] for fact in facts])
        self.assertNotIn("callArgument", [fact["kind"] for fact in facts])
        self.assertNotIn("assignment", [fact["kind"] for fact in facts])

    def test_v3_marks_syntax_facts_inside_control_flow_blocks(self) -> None:
        source = (
            "@router.get('/always')\n"
            "def always():\n    pass\n"
            "if ENABLE_ROUTES:\n"
            "    @router.get('/conditional')\n"
            "    def conditional():\n        pass\n"
        )
        facts = invoke(analyze_request(source, 3))["result"]["files"][0]["syntaxFacts"]
        unconditional = next(fact for fact in facts
                              if fact["kind"] == "decorator" and "/always" in fact["expression"])
        conditional = next(fact for fact in facts
                            if fact["kind"] == "decorator" and "/conditional" in fact["expression"])
        self.assertFalse(unconditional["isConditional"])
        self.assertTrue(conditional["isConditional"])
    def test_v3_reports_binding_mutations_and_conditional_imports(self) -> None:
        source = (
            "from django.urls import path as route\n"
            "route = custom_route\n"
            "if ENABLE_ROUTES:\n"
            "    from django.urls import path as conditional_route\n"
        )
        file_result = invoke(analyze_request(source, 3))["result"]["files"][0]
        self.assertEqual("parsed", file_result["status"])
        mutations = [fact for fact in file_result["syntaxFacts"]
                     if fact["kind"] == "bindingMutation"]
        self.assertIn("route", [fact["name"] for fact in mutations])
        imports = file_result["imports"]
        self.assertFalse(imports[0]["isConditional"])
        self.assertTrue(imports[1]["isConditional"])

    def test_v2_extracts_nested_declarations_and_source_locations(self) -> None:
        source = (
            "class Billing:\n"
            "    def issue(self):\n"
            "        async def persist():\n"
            "            return None\n"
        )
        file_result = invoke(analyze_request(source))["result"]["files"][0]
        declarations = file_result["declarations"]
        self.assertEqual(
            [("class", "Billing", "Billing"),
             ("function", "issue", "Billing.issue"),
             ("asyncFunction", "persist", "Billing.issue.persist")],
            [(item["kind"], item["name"], item["qualifiedName"]) for item in declarations],
        )
        self.assertEqual(1, declarations[0]["line"])
        self.assertIsNotNone(declarations[0]["endLine"])
        self.assertTrue(file_result["factsComplete"])

    def test_v2_extracts_import_aliases_and_relative_import_levels(self) -> None:
        source = (
            "import package.module as local_module\n"
            "from .services import BillingService as Service\n"
            "from ..shared.types import Invoice\n"
            "def handler():\n"
            "    from .internal import helper\n"
        )
        imports = invoke(analyze_request(source))["result"]["files"][0]["imports"]
        self.assertEqual(
            [
                ("import", "package.module", None, "local_module", 0, ""),
                ("from", "services", "BillingService", "Service", 1, ""),
                ("from", "shared.types", "Invoice", None, 2, ""),
                ("from", "internal", "helper", None, 1, "handler"),
            ],
            [(item["kind"], item["module"], item["name"], item["alias"],
              item["level"], item["scope"]) for item in imports],
        )
        self.assertNotIn("isConditional", imports[0])
        self.assertNotIn("isConditional", imports[1])
        self.assertTrue(all(item["line"] is not None for item in imports))

    def test_v2_wildcard_import_is_retained_as_syntax_fact(self) -> None:
        imports = invoke(analyze_request("from package import *\n"))["result"]["files"][0]["imports"]
        self.assertEqual("*", imports[0]["name"])

    def test_v2_extracts_literal_module_exports_without_evaluating_source(self) -> None:
        source = '__all__ = ["Invoice", "Customer"]\n'
        result = invoke(analyze_request(source))["result"]["files"][0]
        self.assertEqual(["Invoice", "Customer"], result["exports"])
        self.assertTrue(result["exportsComplete"])

    def test_v2_marks_dynamic_or_repeated_all_assignments_incomplete(self) -> None:
        dynamic = invoke(analyze_request('__all__ = build_exports()\n'))["result"]["files"][0]
        repeated = invoke(analyze_request('__all__ = ["A"]\n__all__ = ["B"]\n'))["result"]["files"][0]
        augmented = invoke(analyze_request('__all__ = ["A"]\n__all__ += ["B"]\n'))["result"]["files"][0]
        self.assertIsNone(dynamic["exports"])
        self.assertFalse(dynamic["exportsComplete"])
        self.assertFalse(repeated["exportsComplete"])
        self.assertFalse(augmented["exportsComplete"])

    def test_v2_marks_conditional_declarations_and_imports_as_non_module_level(self) -> None:
        source = (
            "if TYPE_CHECKING:\n"
            "    from .internal import Thing as PublicThing\n"
            "    class ConditionalThing:\n"
            "        pass\n"
        )
        file_result = invoke(analyze_request(source))["result"]["files"][0]
        self.assertFalse(file_result["imports"][0]["moduleLevel"])
        self.assertFalse(file_result["declarations"][0]["moduleLevel"])

    def test_v2_marks_conditional_all_assignment_incomplete(self) -> None:
        result = invoke(analyze_request(
            'if TYPE_CHECKING:\n    __all__ = ["Thing"]\n'
        ))["result"]["files"][0]
        self.assertIsNone(result["exports"])
        self.assertFalse(result["exportsComplete"])

    def test_v2_syntax_errors_are_incomplete_without_fabricated_facts(self) -> None:
        file_result = invoke(analyze_request("def broken(:\n"))["result"]["files"][0]
        self.assertEqual("incomplete", file_result["status"])
        self.assertFalse(file_result["factsComplete"])
        self.assertEqual([], file_result["declarations"])
        self.assertEqual([], file_result["imports"])
        self.assertFalse(file_result["exportsComplete"])

    def test_v2_fact_limit_is_explicit_and_bounded(self) -> None:
        source = "".join(f"def function_{index}():\n    return {index}\n" for index in range(10_005))
        result = invoke(analyze_request(source))["result"]
        file_result = result["files"][0]
        self.assertEqual(10_000, len(file_result["declarations"]))
        self.assertFalse(file_result["factsComplete"])
        self.assertGreater(file_result["omittedFactCount"], 0)
        self.assertTrue(result["factLimitExceeded"])

    def test_v2_request_fact_limit_is_explicit_across_files(self) -> None:
        files = [
            {"path": f"module_{index}.py",
             "source": "".join(f"def function_{item}():\n    return {item}\n" for item in range(9_000))}
            for index in range(6)
        ]
        response = invoke({
            "protocolVersion": 2, "requestId": "request-budget", "operation": "analyze",
            "payload": {"files": files},
        })
        result = response["result"]
        self.assertTrue(result["factLimitExceeded"])
        self.assertTrue(any(not item["factsComplete"] for item in result["files"]))
        self.assertLessEqual(
            sum(len(item["declarations"]) + len(item["imports"]) for item in result["files"]),
            50_000,
        )

    def test_analysis_parses_source_without_executing_it(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            marker = Path(directory) / "executed.txt"
            source = (
                "from pathlib import Path\n"
                f"Path({str(marker)!r}).write_text('executed')\n"
                "def handler():\n    return 42\n"
            )
            response = invoke(analyze_request(source))
            self.assertEqual("ok", response["status"])
            self.assertEqual(1, response["result"]["analyzedFileCount"])
            self.assertEqual("parsed", response["result"]["files"][0]["status"])
            self.assertFalse(marker.exists())

    def test_oversized_source_is_rejected(self) -> None:
        response = invoke(analyze_request("x" * (8 * 1024 * 1024 + 1)))
        self.assertEqual("error", response["status"])
        self.assertEqual("SOURCE_LIMIT_EXCEEDED", response["error"]["code"])

    def test_unsupported_protocol_is_rejected(self) -> None:
        response = invoke({
            "protocolVersion": 99, "requestId": "version", "operation": "handshake"
        })
        self.assertEqual("error", response["status"])
        self.assertEqual("UNSUPPORTED_PROTOCOL_VERSION", response["error"]["code"])


if __name__ == "__main__":
    unittest.main()
