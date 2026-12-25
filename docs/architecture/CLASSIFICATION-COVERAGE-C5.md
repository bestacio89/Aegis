# Classification coverage-aware evaluator evidence (C5)

## Scope

C5 applies coverage gating only to the project-scoped MEDI001 candidate measurement produced by `MediatorApplicabilityEvidenceEvaluator`. It does not change classification decisions, confidence interpretation, or unrelated evaluators.

## Independent coverage dimensions

- **Semantic scope coverage** = completed declared production module/language scopes divided by declared production module/language scopes. A scope is complete only when exactly one matching semantic run exists, its status is `Completed`, and it skipped no files.
- **Production call-edge coverage** = production call relationships with resolved source and target declarations and resolved production architectural ownership divided by observed production call relationships in declared production semantic runs.
- Test and non-project call relationships are reported separately and excluded from the production call-edge denominator.
- Missing denominators remain unavailable. Empty populations do not become 100% coverage.
- Ambiguous multiple-run scopes, production roots without a declared language, and cross-run candidate overlap are hard blockers even if aggregate ratios otherwise meet the thresholds.
- Call-edge resolution includes resolved source/target identities, production ownership, and usable file/line provenance.

The model does not infer a file-level denominator from `AnalyzedFileCount`: the semantic run contract does not establish a universally comparable discovered-file inventory.

## Policy

MEDI001 requires both `MinimumMediatorSemanticScopeCoverage` and `MinimumMediatorCallEdgeCoverage`. Both default to 0.90 and must be finite values in [0, 1].

When both dimensions meet policy, the observed candidate count is published with metric status `CoverageAccepted` if diagnostics remain, or `Complete` when no diagnostics remain. When either dimension is below policy or unavailable, the authoritative candidate metric is withheld while candidate evidence and coverage diagnostics remain available.

## Evidence boundaries

Classification confidence remains independent from coverage. Candidate evidence remains advisory and does not establish runtime execution or prove that Mediator is the appropriate design remedy. Semantic runs remain isolated; multiple runs for one declared scope do not get combined to inflate coverage.
