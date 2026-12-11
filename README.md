# STEP 7 Classic MCP Server (`step7-classic-mcp`)

[![Python 3.11+](https://img.shields.io/badge/python-3.11+-blue.svg)](https://www.python.org/)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](./LICENSE)
[![Platform: Windows](https://img.shields.io/badge/platform-Windows%20%2B%20STEP%207%20v5.x-0078D6.svg)](#requirements)

An MCP (Model Context Protocol) server for **Siemens STEP 7 Classic (SIMATIC Manager v5.x — S7-300 / S7-400)** built with Python (`mcp` + `PyMuPDF`) and a 32-bit COM bridge to `Simatic.Simatic.1`.

Designed for PLC engineers to:
1. **Inspect PLC programs effortlessly** — Just open your project in SIMATIC Manager and ask your AI assistant to read `OB`, `FB`, `FC`, `DB`, `UDT` blocks, Symbol Tables, and Call Trees (no path typing required).
2. **Recover missing tag names on uploaded/backup PLC programs** — Upload a **PDF Wiring Diagram** (vector CAD/EPLAN or scanned drawing), cross-check I/O addresses against the addresses actually used in the PLC blocks, review a Dry-Run Diff Table, and safely import the renamed tags back into STEP 7 with automatic `.SDF` backup.

---

## Key Features

- **Auto-Attach to Open SIMATIC Manager Project (`step7_attach_open_project`)**
  - Detects the currently open project directly from `S7tgtopx.exe` (supports English & German views and `LAD/STL/FBD` editors).
  - All PLC tools automatically follow the active open project when `project` is omitted.
- **Full PLC Block & Tag Reading**
  - List blocks (`OB`, `FB`, `FC`, `DB`, `UDT`, `SFB`, `SFC`, `VAT`) with symbolic names, languages, sizes, authors, comments, and Know-How Protection flags.
  - Export and parse `.AWL`/`.STL` sources: interfaces (`VAR_INPUT`, `VAR_OUTPUT`, `VAR_IN_OUT`, `VAR`, `VAR_TEMP`), `DB` structures, Instance DB links, call graphs, and every referenced PLC operand (`I`, `Q`, `PIW`, `PQW`, `M`, `DB`, `T`, `C`).
  - Read and filter the STEP 7 Symbol Table (live via COM or offline from `.SDF`/`.SEQ` files).
- **Wiring Diagram PDF → Safe Tag Renaming Pipeline**
  - Automatically scans PDF pages for Siemens S7 I/O cards (`SM321`, `SM322`, `SM331`, `SM332`, `6ES7`, `DI/DO/AI/AO`) and flags scanned pages.
  - Supports both CAD/EPLAN vector table extraction and high-DPI PNG rendering for multimodal Vision AI reading.
  - Normalizes German mnemonics (`E 0.0`, `A 4.1`, `PEW 256`, `PAW 272`, `Z 1`) to IEC (`I 0.0`, `Q 4.1`, `PIW 256`, `PQW 272`, `C 1`).
  - Enforces STEP 7 Classic limits (**Symbol ≤ 24 chars**, **Comment ≤ 80 chars**, unique names) and cross-checks against actual used PLC addresses.
  - **Safety-First Writes**: Requires explicit `confirm_apply=True`, blocks on unresolved conflicts, and automatically exports a timestamped backup `.SDF` before importing into STEP 7 Classic.

- **Built-in Guided Siemens Engineering Coach Style (Codex / Claude / Antigravity)**
  - Ships with built-in MCP server instructions, `step7_guided_coach_review` prompt, [`AGENTS.md`](./AGENTS.md), [`CLAUDE.md`](./CLAUDE.md), and [`.agents/skills/step7-classic-guided-coach/SKILL.md`](./.agents/skills/step7-classic-guided-coach/SKILL.md) modeled after `/tia-portal-guided-coach` (structured Thai engineering reviews with severity levels, safety callouts, Step 1–2–3 FAT/SAT plans, `P1`/`P2`/`P3` priorities, and interactive checklists).

---

## Architecture (64-bit Python ↔ 32-bit STEP 7 COM)

Siemens STEP 7 Classic's `Simatic.Simatic.1` (`S7ABATCX.DLL`) is a **32-bit `InprocServer32` COM DLL**, which standard 64-bit Python cannot load directly.

```text
MCP Client (Antigravity / Claude / Cursor)
        │  stdio (JSON-RPC)
        ▼
step7-classic-mcp (64-bit Python: MCPServer + PyMuPDF + AWL/SDF Engine)
        │  UTF-8 JSON file IPC
        ▼
32-bit PowerShell Worker (SysWOW64\powershell.exe + s7_worker.ps1)
        │  32-bit In-Process COM
        ▼
Siemens STEP 7 Classic (Simatic.Simatic.1 / S7ABATCX.DLL)
```

This lets you run modern 64-bit Python packages (`mcp`, `pymupdf`, `pydantic`) with zero extra 32-bit Python setup.

---

## Requirements

- **OS:** Windows 10 / 11 (64-bit)
- **Siemens Software:** STEP 7 Classic (SIMATIC Manager v5.5 / v5.6 / v5.7) installed on the same machine for live COM features *(offline `.AWL`/`.SDF`/`.PDF` tools work without STEP 7 installed)*
- **Python:** 3.11+ with [`uv`](https://docs.astral.sh/uv/)

---

## Installation

```powershell
git clone https://github.com/kensfpon/MCP-STEP7-READER.git
cd MCP-STEP7-READER
uv sync --extra dev
```

Run the test suite to verify everything works:

```powershell
uv run pytest -v
```

---

## MCP Client Configuration (Codex, Claude, Antigravity, Cursor)

This server uses standard MCP **stdio** transport with typed Pydantic JSON Schemas, so it works out of the box with **OpenAI Codex**, **Claude Desktop**, **Claude Code**, **Antigravity**, and **Cursor**.

### Quick Auto-Setup (One Command)

Run the built-in setup CLI from the cloned repo (creates a `.bak` backup before editing any existing config; add `--dry-run` to preview first):

```powershell
# OpenAI Codex CLI / App (~/.codex/config.toml)
uv run step7-mcp-setup --client codex

# Claude Desktop (%APPDATA%\Claude\claude_desktop_config.json)
uv run step7-mcp-setup --client claude-desktop

# Claude Code (~/.claude.json)
uv run step7-mcp-setup --client claude-code

# Antigravity (~/.gemini/config/mcp_config.json)
uv run step7-mcp-setup --client antigravity

# Cursor (~/.cursor/mcp.json)
uv run step7-mcp-setup --client cursor
```

---

### 1. OpenAI Codex (CLI & Desktop App)

**Via Codex CLI:**
```powershell
codex mcp add step7-classic -- C:\path\to\MCP-STEP7-READER\.venv\Scripts\step7-classic-mcp.exe
```

**Or edit `%USERPROFILE%\.codex\config.toml`** (see [examples/codex.config.toml](./examples/codex.config.toml)):
```toml
[mcp_servers.step7-classic]
command = "C:/path/to/MCP-STEP7-READER/.venv/Scripts/step7-classic-mcp.exe"
args = []
startup_timeout_sec = 30
tool_timeout_sec = 300
```

> **Note:** `tool_timeout_sec = 300` is recommended so full-project block scans (`step7_scan_used_addresses`) on large S7-300/400 projects do not time out.

---

### 2. Claude Desktop

Edit `%APPDATA%\Claude\claude_desktop_config.json` (see [examples/claude_desktop_config.json](./examples/claude_desktop_config.json)) and restart Claude Desktop:

```json
{
  "mcpServers": {
    "step7-classic": {
      "command": "C:\\path\\to\\MCP-STEP7-READER\\.venv\\Scripts\\step7-classic-mcp.exe",
      "args": []
    }
  }
}
```

---

### 3. Claude Code (CLI)

**Via Claude Code CLI:**
```powershell
claude mcp add --transport stdio step7-classic -- C:\path\to\MCP-STEP7-READER\.venv\Scripts\step7-classic-mcp.exe
```

**Or project-scoped `.mcp.json`** (see [examples/claude_code.mcp.json](./examples/claude_code.mcp.json)):
```json
{
  "mcpServers": {
    "step7-classic": {
      "type": "stdio",
      "command": "C:\\path\\to\\MCP-STEP7-READER\\.venv\\Scripts\\step7-classic-mcp.exe",
      "args": []
    }
  }
}
```

---

### 4. Antigravity & Cursor

Add to `~/.gemini/config/mcp_config.json` (Antigravity) or `~/.cursor/mcp.json` (Cursor):

```json
{
  "mcpServers": {
    "step7-classic": {
      "command": "C:\\path\\to\\MCP-STEP7-READER\\.venv\\Scripts\\step7-classic-mcp.exe",
      "args": []
    }
  }
}
```

> **Alternative (`uv run`):** Replace `command`/`args` with `"command": "uv"` and `"args": ["--directory", "C:/path/to/MCP-STEP7-READER", "run", "step7-classic-mcp"]` if you prefer launching via `uv`.

---

## Available MCP Tools (15 Tools)

| Category | Tool | Description |
|---|---|---|
| **Connection** | `step7_health_check` | Verify 32-bit COM connectivity to `Simatic.Simatic.1` |
| | `step7_attach_open_project` | Auto-detect and attach to the project currently open in SIMATIC Manager |
| | `step7_list_projects` | List all STEP 7 Classic projects registered in SIMATIC Manager |
| | `step7_list_programs` | List S7 programs and address priority settings inside a project |
| **PLC Blocks** | `step7_list_blocks` | List `OB`, `FB`, `FC`, `DB`, `UDT`, `SFB`, `SFC`, `VAT` blocks |
| | `step7_read_block` | Export and parse a block's interface, DB fields, calls, used addresses, and AWL source |
| | `step7_get_program_structure` | Export and read the program Call Hierarchy |
| | `step7_scan_used_addresses` | Inventory all PLC addresses (`I/Q/PIW/PQW/M/DB/T/C`) used across blocks |
| **Tags** | `step7_get_symbol_table` | Read and filter the Symbol Table (live via COM or from `.SDF`/`.SEQ`) |
| **Wiring PDF** | `wiring_pdf_inspect` | Scan a wiring diagram PDF to find and rank PLC I/O card pages |
| | `wiring_pdf_render_pages` | Render target PDF pages to high-DPI PNG images for Vision AI inspection |
| | `wiring_pdf_extract_layout` | Extract spatially sorted text rows from native CAD/EPLAN PDFs |
| | `wiring_pdf_extract_io_candidates` | Heuristically extract tabular I/O candidates from CAD PDFs |
| **Safe Rename** | `step7_preview_tag_rename` | Dry-run validation, PLC cross-check, and Markdown diff table (read-only) |
| | `step7_apply_tag_renames` | Backup original `.SDF` and import validated tags into STEP 7 (`confirm_apply=True`) |

---

## Quick Usage Examples

### 1. Read an Open STEP 7 Project (No Path Needed)
1. Open **SIMATIC Manager** and open your PLC project.
2. Ask your AI assistant:
   - *"Check the currently open STEP 7 project and list all OB, FB, FC, and DB blocks."*
   - *"Read `FB10` and `DB10`, and explain the motor interlock logic."*
   - *"Show all Input (`I`) and Output (`Q`) tags in the Symbol Table."*

### 2. Recover Missing Tags from a Wiring Diagram PDF (Backup PLC Program)
1. Open the uploaded/backup STEP 7 project in SIMATIC Manager.
2. Provide your wiring diagram PDF path and ask:
   - *"Scan the used I/O addresses in my open STEP 7 project, inspect `D:\Drawings\PLC_IO.pdf`, and show me a Dry-Run Tag Rename preview table."*
3. Review the generated diff table (symbol lengths, duplicates, unmapped PLC addresses, spare channels).
4. Approve to apply — the server automatically saves a timestamped `.SDF` backup before importing the new tags and `[P.<page>]` comments into STEP 7.

---

## Disclaimer & Safety Notice

- Always keep a backup archive (`.zip` / STEP 7 Archive) of your PLC project before making bulk Symbol Table modifications.
- This server operates on **offline** STEP 7 Classic projects via the official SIMATIC Command Interface (`S7ABATCX.DLL`); it does **not** download to live PLCs.
- Siemens, SIMATIC, and STEP 7 are registered trademarks of Siemens AG. This project is an independent open-source tool and is not affiliated with Siemens AG.

## License

MIT — see [LICENSE](./LICENSE).
