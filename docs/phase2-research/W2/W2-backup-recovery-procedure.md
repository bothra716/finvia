# Backup & Recovery Procedure — `Finvia Test Company 2`

**Scope:** Applies exclusively to **`Finvia Test Company 2`** (never `C:\Tally\010007` or `100000` / `Kushal_Poly_Plast`).

---

## 1. Pre-Test & Checkpoint Backup Procedure
1. **Locate Company Folder (Read-Only):** Confirm the folder for `Finvia Test Company 2` in TallyPrime (`Alt+K -> Alter` or `F1: Help -> Troubleshooting`) and never touch `010007` or `100000`.
2. **Cold Backup (Recommended Before Risky Features):**
   - Shut down or close `Finvia Test Company 2` (`Ctrl+F3` / quit TallyPrime) so `.TSF` lock/state files are flushed to `.1800`.
   - Copy the entire company folder to `docs/phase2-research/W2/backups/<companyFolder>_<yyyyMMdd_HHmmss>/`.
   - Verify `SourceCount == BackupCount` and `SourceBytes == BackupBytes`.

## 2. Fatal Error Detection (Automated Guardrail)
* `Test-TallyFatalError` in [TallyAutomation.psm1](file:///c:/Users/mukes/OneDrive/Desktop/finvia/tools/tally-automation/TallyAutomation.psm1) runs inside `Assert-WindowSafeState` on every scenario step:
  * Scans visible `#32770` OS modal dialogs belonging to the TallyPrime PID and **refuses to send `ENTER`/`ESC`** (preventing accidental termination).
  * Monitors `C:\tallynew\tallyerr.log` byte length against the scenario start baseline and immediately throws `FATAL TALLY ERROR STOP` if a new crash entry (`c0000005` / `Internal Error`) is written.

## 3. Supported Recovery Procedure (If `Finvia Test Company 2` Fails to Load)
1. **Preserve Evidence & Back Up First:** Copy the current `Finvia Test Company 2` folder before touching any file.
2. **Isolate Environment:** Check `C:\tallynew\tallyerr.log` and verify Print Spooler / default printer (`Microsoft Print to PDF`) and TDL settings (`User TDL=No` if needed).
3. **Clear Transient `.TSF` State Files (Only in Test Company Folder):** Remove only `TSTATE.TSF`, `TACCESS.TSF`, `TEXCL.TSF`, `TCMPSCHSTATE.TSF`, `TCMPSCHACCESS.TSF` while keeping `.1800` data files intact.
4. **Official Repair (`Ctrl+Alt+R`):** Run **F1: Help -> Troubleshooting -> Repair (`Ctrl+Alt+R`)** on `Finvia Test Company 2` only, then verify `Chart of Accounts`, `Day Book`, `Balance Sheet`, `P&L`, and `Trial Balance`.
5. **Restore Backup If Unrecoverable:** Replace the folder from the latest verified pre-test backup in `docs/phase2-research/W2/backups/`.
