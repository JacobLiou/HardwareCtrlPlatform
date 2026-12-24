---
name: engineering-workflow
description: Retrieve authoritative HardwareCtrlPlatform context, execute a traceable engineering change, and verify it
triggers:
  - user
  - model
---

# Engineering Workflow

Use this workflow for multi-step code, architecture, documentation, or repository-organization changes.

## 1. Understand

Determine whether the request concerns:

- Current implemented behavior
- Target plugin/Flow architecture
- A durable decision
- Repository organization or Agent execution

Do not describe target capabilities as already implemented.

## 2. Retrieve Minimal Context

- Current behavior: read `docs/context/`, relevant `docs/spec/`, neighboring code and tests.
- Product target: read `docs/prd/PM产品规划.md` and `docs/architecture/架构设计.md`.
- Device capability or driver migration: also read `decisions/ADR-001*.md` and `ADR-002*.md`.
- Engineering change: read or create the relevant `tasks/TASK-*.md`.
- History: use `knowledge/` and `.cursor/plans/` only as supporting evidence, never as a silent override.

Report conflicts instead of guessing.

## 3. Plan and Execute

- Keep the change scoped to the request and existing code conventions.
- Do not invent device commands, UDL ProgIDs, MES fields, or external contracts.
- New hardware capability must not require device-specific platform interfaces, Proxies, Resolver branches, or fixed panels.
- Do not introduce a Legacy Driver Adapter or in-process Simulator production channel.
- Preserve Workflow, Alarm, Session, Upload, and Observability unless replacement is explicitly requested.
- For bugs, prefer a failing regression test before the fix.
- When moving documents, update navigation and relative links in the same change.

## 4. Verify

Run checks matching the changed scope:

```powershell
pwsh -File scripts/Test-RepoLinks.ps1
dotnet build HardwareCtrlTool.sln
dotnet test HardwareCtrlTool.sln
```

Documentation-only changes may skip .NET build/test with a stated reason. Never claim unexecuted hardware verification passed.

## 5. Learn and Remember

- Record actual verification evidence in the active Task.
- Update ADR when a durable decision changes; do not rewrite decision history silently.
- Update `evals/context-routing.md` when context routing changes.
- Keep temporary plans and tool output in ignored `.agent/`; promote only durable knowledge into the Repo.
