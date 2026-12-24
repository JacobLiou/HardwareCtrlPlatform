# Copilot / agent instructions

Follow the root `AGENTS.md` as the Operating Contract and Context Router.

- Current behavior: use `docs/spec/`, current code, and executable tests.
- Target architecture: use `docs/prd/`, `docs/architecture/`, and `decisions/`.
- New device capability uses descriptive contracts, not device-specific platform interfaces.
- Existing UDL/Native/Simulator fully migrate to Driver Packages; do not introduce a Legacy Driver Adapter.
- Do not invent device protocols, UDL ProgIDs, or MES contracts.
- Current UDL COM hosts remain x86; target isolation belongs in Driver Host.
- Verify changes with `scripts/Test-RepoLinks.ps1` and the relevant .NET build/tests.
