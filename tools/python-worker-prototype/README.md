# CPython semantic worker lifecycle prototype

This prototype validates CPython as a trusted, one-shot parser process. It is not a production semantic adapter and does not resolve imports, names, types, calls, frameworks, repositories, or mediator patterns.

## Security boundary

- The host selects an absolute interpreter path and an absolute worker path from the host deployment.
- The host launches CPython with -I -S and constructs a minimal environment.
- Requests contain source text, not project-controlled paths to import or execute.
- The worker uses only ast, symtable, and tokenize. It never imports target modules, evaluates source, invokes project scripts, or installs packages.
- Requests, source sizes, file counts, and responses are bounded.
- One process handles one request and exits; no state is shared between analysis requests.

Process isolation is not an OS sandbox. The prototype proves that project code is parsed as data and that worker startup is independent of project startup hooks; it does not claim hard CPU or memory isolation.

## Protocol

Protocol version 1 uses one UTF-8 JSON line per process invocation. Operations are handshake and analyze. An analyze payload contains files with path and source string fields. Paths are provenance labels only; the worker does not open them.

## Local verification

Run Python tests with:
python -I -S -m unittest discover -s tools/python-worker-prototype/tests -v

Run the .NET-hosted lifecycle proof with:
dotnet run --project tools/python-worker-harness/Aegis.PythonWorker.Harness.csproj -- --python <absolute-python> --worker <absolute-worker.py> --artifacts <output-directory>

The CI matrix exercises CPython 3.13 and 3.14 on Ubuntu and Windows. This validates compatibility with those interpreters; it does not yet select a production runtime packaging strategy.

## Evidence interpretation

- Declared: CPython AST, symbol table, tokenizer, protocol limits and launch flags.
- Resolved: absolute host-controlled interpreter and worker paths used by a completed harness run.
- Observed: startup latency, analysis latency, deterministic response comparison and process termination outcomes recorded by the harness.

Performance results are environment-specific measurements, not fixed service-level guarantees.
