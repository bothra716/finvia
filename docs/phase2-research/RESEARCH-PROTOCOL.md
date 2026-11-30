# Finvia Phase 2 Research — Token-Efficient Protocol

**Adopted**: 29 November 2026 (W6 onwards)  
**Authority**: User directive, 11:13 IST

---

## Standing Rules

| Rule | Specification |
|---|---|
| **Single agent** | One agent controls TallyPrime at all times. No subagents unless cross-domain parallelism is explicitly required. |
| **Doc-first** | Study official Tally documentation / existing scenario logs before UI testing. |
| **Automate workflows** | Automate critical end-to-end business workflows, not individual feature inspections. |
| **Reuse** | Reuse existing `TallyAutomation.psm1` functions, prior scenario JSONs, and accumulated evidence. |
| **Retry cap** | Maximum 2 retries per scenario. On second failure → stop, screenshot, request manual demonstration from user. |
| **Deterministic ops** | PowerShell data prep, file writes, JSON assembly and backup operations run without AI supervision. |
| **No redundant I/O** | No repeated process checks, file reads, OCR loops, or screenshot analysis on already-known state. |
| **Compact checkpoint** | Maintain `CHECKPOINT.md` in `docs/phase2-research/` for session continuity (current workstream, last step, next step, numerical totals). |
| **Concise reporting** | Results are tables + key numbers. No execution narrative paragraphs. |
| **Classification discipline** | Every feature is exactly one of: `Functionally Verified` / `Observed` / `Documented` / `Restricted` / `Pending`. Never upgrade observed-only to verified without end-to-end execution evidence. |

## Classification Definitions (Canonical)

- **Functionally Verified**: Executed end-to-end via automation; persisted to company DB; confirmed by screenshot + ledger/numerical reconciliation.
- **Observed**: Screen/fields/options confirmed via OCR inspection but NOT executed or persisted (e.g., live external connections blocked in offline env).
- **Documented**: Architecture/workflow documented from Tally guidelines or prior research; not inspected live.
- **Restricted**: Structurally unavailable in Educational Edition or offline sandbox.
- **Pending**: Deferred; requires dedicated setup outside current scope.
