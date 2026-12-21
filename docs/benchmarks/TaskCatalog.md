# Pre-registration candidates (not executed measurements)

Historical candidates only. The [measured tasks](RepresentativeTasks.json)
use different IDs and [have recorded results](2026-12-21-results.md).

Public VertexBPMN source: https://github.com/VertexBPMN/VertexBPMN/tree/33225ee8ba0b699a7a4642e4043e19ac69f5b4ab
The project README and linked support documentation describe these use cases.
Before running, pin the checkout, independently inspect code to write an
answer key with exact paths/symbols, and keep the answer key out of agent context.
Do not score a plausible answer without checking the pinned source.

| ID | Read-only task (same prompt in both arms) | Independent grading requirement |
|---|---|---|
| V01 | Identify the embedded workflow host's service registration and background processing entry points. | Exact source definitions and registration chain. |
| V02 | Trace a BPMN deployment from REST entry point through validation and persistent versioning. | Exact route, service, repository and tenant checks. |
| V03 | Find the runtime implementation of parallel gateway split and join. | Definitions and call/reference evidence, explicitly distinguish branches. |
| V04 | Trace a user-task claim and completion to resumed process execution. | Exact endpoint, persistence and resume path. |
| V05 | Find the implementation that parses timer duration and schedules due work. | Source locations and related timer tests. |
| V06 | Find where DMN hit-policy evaluation is selected and where result aggregation occurs. | Exact implementing methods and related tests. |
| V07 | Locate tenant isolation enforcement for workflow instance queries. | Route, service, query filter and denial test. |
| V08 | Trace the AI-based BPMN modeling repair loop, including the validation gate. | Exact model invocation, validation and retry logic. |
| V09 | Identify the entry points and persistence boundary of webhook-triggered process start. | Exact handlers and correlation/authorization checks. |
| V10 | Find the SDK's deployment operation and REST client path. | Exact public method, request builder and relevant tests. |

Rust smoke tasks for the checked-in dependency-free workspace:
these are deliberately **not** a substitute for representative DRDJPro-Rust
measurements. The DRDJPro-Rust repository was not discoverable from the connected
repository search; use its actual approved checkout for the remaining representative
tasks, independently specifying exact answers on the pinned revision.

| ID | Rust smoke task | Ground truth |
|---|---|---|
| R01 | Locate the trait and concrete implementation behind Calculator.add. | src/calc.rs, trait and impl method declarations. |
| R02 | Locate the caller of run in the consumer crate and its definition. | consumer/src/lib.rs, src/lib.rs exact references. |
| R03 | Describe which feature gates extra and which Cargo dependency enables it. | root Cargo.toml, consumer/Cargo.toml, src/lib.rs. |
| R04 | Identify tests exercising the two crates' public result. | test functions in both lib.rs files. |

These candidate tasks are not run observations. Record actual paired sessions
using the runner and independently grade each response.
