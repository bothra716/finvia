# Phase 1: Windows Observation Methods, Capabilities, and Gaps

This document inventories the available, non-invasive methods for observing TallyPrime 7.1 (Educational Edition) and Tally.ERP 9 6.5.5 (Silver Edition) workflows on Windows using only the **Finvia Test Company**, without modifying either installation, bypassing licensing, or accessing existing business data.

---

## 1. Available Observation Methods on Windows

| Method | Mechanism | What It Can Observe | Restrictions & Notes |
| :--- | :--- | :--- | :--- |
| **Windows UI Automation (`UIAutomationClient`)** | .NET `System.Windows.Automation` via PowerShell (verified available) | Window titles, active screen hierarchy, control types, labels, buttons, dialog prompts, menu structures | Strictly read-only tree inspection; custom-drawn Tally grids may expose limited cell text |
| **Visual Screen Capture & Manual Walkthrough** | Windows screenshot capture / user-driven UI walkthrough | Exact screen layouts, field order, keyboard shortcut behavior, print-preview/export dialogs, error messages | Only executed against the **Finvia Test Company** |
| **Tally XML-over-HTTP Interface (Port `9000`)** | Standard documented HTTP POST XML (`ENVELOPE` / `HEADER` / `BODY`) to `localhost:9000` when TallyPrime's HTTP server is enabled | Request/response XML schemas, master/voucher export formats, report XML structures, error codes | Official documented integration interface; read-only queries against Finvia Test Company |
| **Tally ODBC Server** | Standard documented ODBC SQL queries to TallyPrime's ODBC port when enabled | Exposed SQL tables, column names, data types, and query behavior for masters/vouchers | Official documented interface; Finvia Test Company only |
| **Exported Artifact Inspection** | Inspecting XML, Excel, PDF, and JSON files exported from Finvia Test Company (`Alt+E`) | Exact export schemas, GST JSON formats, financial statement layouts, column headers | Safe offline artifact analysis |
| **REA MCP (`rea` v6.10.1)** | Installed MCP server + `reverse-engineer-anything` skill (v63) | File/bundle/artifact inventory (`inspect_artifact`), .NET metadata if applicable (`rea-dotnet-static`), web/network/HAR captures (`inspect_web_network_capture`) | Cannot attach native debuggers or macOS UI observers on Windows (see Section 2) |

---

## 2. REA MCP Capabilities & Missing Tools on This Host

Verified via live `binary_session` (`rea@6.10.1`, `win32 x64`, Node.js `22.23.5`):

### Available
* **REA MCP Server (`rea@6.10.1`):** Connected (`263` tools, `6` prompts).
* **Guided Skill:** `reverse-engineer-anything` (v63) available.
* **`rea-artifact-graph` (v1):** `inspect_artifact`, `extract_artifact`, `decode_interface_builder`, `inspect_keyed_archive`, `trace_dylib_resolution` (excluding `inspect_asset_catalog`).
* **`rea-dotnet-static` (v1):** `inspect_managed_artifact`, `inspect_managed_members`, `inspect_managed_native_boundaries`.
* **Built-in target-free / static / web tools:** JavaScript/web bundle analysis, HAR/SAZ capture inspection, PE/ELF/managed metadata inspection, release-exposure auditing.

### Unavailable / Missing on Windows (Not Required for Phase 1 Behavioral Observation)
* **Native Desktop UI Observation (`observe_native_ui`, `capture_native_ui_scenario`):** `unsupported_host` (requires macOS 14+).
* **Process / Debugger Observation (`capture_process_scenario`, `start_gdb_session`, `start_rizin_debug_session`):** `unsupported_host` (requires Linux/macOS).
* **Native Decompilers (`ghidra`, `ida`, `kuna`, `hopper`):** `not_configured` / `unsupported_host` (and out of scope under the non-copying / non-decompilation-of-proprietary-code boundaries unless explicitly authorized).
* **SQLite Inspector (`inspect_sqlite_database`):** `unsupported_version` (requires Node.js `24.x >= 24.15` or `26+`; current Node.js is `22.23.5`).
* **Mobile/Firmware Tools (`jadx`, `jeb`, `apktool`, `wabt`, `binwalk`, `unblob`):** Not configured / `unsupported_host`.

---

## 3. Recommended Phase 1–2 Observation Workflow

1. **Documentation First:** Establish expected behavior, field lists, and edge cases from official TallyHelp documentation.
2. **Controlled UI Walkthrough (Finvia Test Company):** Step through each module in TallyPrime 7.1 Educational Edition, recording screen fields, `F11`/`F12` options, validation rules, and shortcuts.
3. **Protocol & Export Verification:** Enable TallyPrime's documented XML-over-HTTP (`localhost:9000`) and ODBC interfaces on the Finvia Test Company to capture exact request/response schemas and exported XML/Excel/JSON structures.
4. **Cross-Reference with Tally.ERP 9 6.5.5 Silver Edition:** Use the licensed Silver Edition only for behavioral comparison on features restricted in Educational Edition (e.g., arbitrary voucher dates, printing flows) where applicable.
