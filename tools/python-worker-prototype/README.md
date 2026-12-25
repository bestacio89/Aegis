# CPython semantic worker lifecycle prototype

This prototype validates CPython as a trusted, one-shot parser process. It is not a production semantic adapter and does not resolve imports, names, types, calls, frameworks, repositories, or mediator patterns.

## Security boundary

- The host selects an absolute interpreter path and an absolute worker path from the host deployment.
- The host launches CPython with -I -S and constructs a minimal environment.
- Requests contain source text, not project-controlled paths to import or execute.
- The worker uses only ast, symtable, and tokenize. It never imports target modules, evaluates source, invokes project scripts, or installs packages.
- Requests, source sizes, file counts, response sizes, and extracted fact counts are bounded.
- One process handles one request and exits; no state is shared between analysis requests.

Process isolation is not an OS sandbox. The prototype proves that project code is parsed as data and that worker startup is independent of project startup hooks; it does not claim hard CPU or memory isolation.

## Protocol

The worker supports explicit protocol versions 1 through 4. Each protocol version preserves the response shape and capabilities of earlier versions; newer syntax facts are emitted only when requested. Version 1 retains the original handshake capabilities and analysis response shape. Version 2 adds source-located declaration and import facts. Version 3 adds bounded syntax observations for decorators, calls, attributes, class bases, literal arguments, and binding mutations. Version 4 adds structured function-signature, call-argument, decorator-association, and assignment observations.

Version 2 declaration facts include classes, functions, and async functions, including nested declarations. Import facts include import and from-import statements, aliases, wildcard imports, relative-import levels, lexical scope, and source locations. A literal, unconditional module-level `__all__` list or tuple of string constants is also reported as export evidence. Dynamic, repeated, augmented, conditional, or otherwise non-literal assignments are marked incomplete; source is never evaluated to compute exports. Declarations and imports nested under conditional control-flow are marked as not unconditionally module-level and cannot silently become re-exports.

Version 4 emits parameter facts with declaration identity, parameter kind, optional annotation expression, and default-presence metadata; return-annotation facts are correlated to their declaration. Decorator observations carry the declaration identity they decorate. Each call argument is emitted separately with positional, starred, keyword, or keyword-expansion kind and the parent call source location. Assignment observations retain target and value expressions and the syntactic operator; they do not resolve the target or infer a resulting value.

Facts are syntax observations only: the worker does not resolve module identities, evaluate dynamic `__all__`, infer runtime exports, bind a call receiver, or classify architecture patterns. Per-file and per-request fact budgets bound extraction. A file with omitted facts reports `factsComplete=false` and `omittedFactCount`; the run reports `factLimitExceeded`.

Both versions use one UTF-8 JSON line per process invocation. An analyze payload contains files with path and source string fields. Paths are provenance labels only; the worker does not open them.

## Local verification

Run Python tests with:
```sh
python -I -S -m unittest discover -s tools/python-worker-prototype/tests -v
```

Run the .NET-hosted lifecycle proof with:
```sh
dotnet run --project tools/python-worker-harness/Aegis.PythonWorker.Harness.csproj -- --python <absolute-python> --worker <absolute-worker.py> --artifacts <output-directory>
```

The CI matrix exercises CPython 3.13 and 3.14 on Ubuntu and Windows. This validates compatibility with those interpreters; it does not yet select a production runtime packaging strategy.

## Evidence interpretation

- Declared: CPython AST, symbol table, tokenizer, protocol limits and launch flags.
- Resolved: absolute host-controlled interpreter and worker paths used by a completed harness run.
- Observed: startup latency, analysis latency, deterministic response comparison and process termination outcomes recorded by the harness.

Performance results are environment-specific measurements, not fixed service-level guarantees.
