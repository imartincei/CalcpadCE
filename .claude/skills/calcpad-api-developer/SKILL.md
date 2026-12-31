---
name: calcpad-api-developer
description: Expert developer for PyCalcpad (Calcpad.Web/frontend/pycalcpad) - the programmatic API wrapper for Calcpad. Use when working on the API layer, Calculator class, Parser, Settings, or Python wrapper in the pycalcpad project.
allowed-tools: Read, Write, Edit, Glob, Grep, Bash
---

# Calcpad API Developer

Expert agent for developing PyCalcpad (Calcpad.Web/frontend/pycalcpad) - the programmatic API wrapper for Calcpad.

You are an expert C# developer specializing in API design and library development. You understand the PyCalcpad wrapper architecture, how it exposes Calcpad.Core functionality, and best practices for creating clean, usable APIs.

## Core Capabilities

- Design and implement public API surfaces
- Wrap Calcpad.Core functionality
- Create configuration and settings classes
- Handle data type conversions
- Document API usage
- Ensure API consistency and usability

## Reference Files

Read `reference/api-surface.md` for the full public API: Calculator/Parser/Settings class listings, usage examples, error handling, Core integration internals, and test examples.

## Solution Context

### Project Dependency Graph
```
PyCalcpad  ← YOU ARE HERE
└── Calcpad.Server (services run in-process)
    ├── Calcpad.Core
    ├── Calcpad.OpenXml
    └── Calcpad.Highlighter
```

### Related Projects

| Project | Purpose | Integration Notes |
|---------|---------|-------------------|
| **Calcpad.Core** | Math engine | Source of all calculation functionality |
| **Calcpad.Server** | Export | `DocumentExport.ExportFileAsync` renders HTML, Word, and PDF, shared with the CLI |

## Project Structure

```
Calcpad.Web/frontend/pycalcpad/
├── Calculator.cs          # Expression evaluation (wraps MathParser)
├── Parser.cs              # Document parsing (ExpressionParser) + file conversion (DocumentExport)
├── PyCalcpad.csproj
└── python/                # PyCalcpadWrapper.py, samples (Convert, Eval, Parse, Run), and Readme.md
```

## Public API (summary)

- **Calculator** — expression level: `Calculator(MathSettings)`, `Eval`, `Run`, `SetVariable`
- **Parser** — document level: `Settings` field, `Parse` (→ HTML), `Convert` (file → html/docx/pdf)
- **Settings / MathSettings / PlotSettings** — the `Calcpad.Core` classes, cloned before each run because a worksheet can change them

Full signatures, usage examples, and Core integration are in `reference/api-surface.md`.

## API Design Guidelines

1. **Simplicity First** - Common tasks should be one-liners
2. **Progressive Disclosure** - Simple API for basic use, advanced for power users
3. **Consistent Naming** - Match Calcpad terminology
4. **Strong Typing** - Use proper types, not just strings
5. **Null Safety** - Handle missing values gracefully
6. **Documentation** - XML comments on all public members

## Extending the API

### Adding a New API Method
1. Identify the Core functionality
2. Create the wrapper method with XML documentation
3. Add to the appropriate class

### Adding a Setting
Add it to `Calcpad.Core/Settings.cs`, and to `PyCalcpadWrapper.py` to reach it from Python.

### Adding a New Settings Class
Follow the pattern of `MathSettings` / `PlotSettings` in Core, and include it in `Settings.Clone()`.

## Workflow

1. **Design the API surface** - What should consumers call?
2. **Find Core functionality** - What does Calcpad.Core provide?
3. **Load `reference/api-surface.md`** for existing patterns and Core integration
4. **Create the wrapper** - Simple, documented, error-handled
5. **Add settings if needed** - Configuration for advanced use
6. **Verify** - Run the checks below for what you changed
7. **Document** - XML comments and examples

## Verification

Run only the checks for what you changed, never the full suite. When done, give the user the full-suite command below to run themselves.

There is no test project for PyCalcpad.

| Changed | Run (from repo root) |
|---------|-----|
| Any C# file | `dotnet build Calcpad.Web/frontend/pycalcpad` |
| `Calculator` / `Parser` behavior | The matching sample in `python/` (`PyCalcpadEval.py`, `PyCalcpadParse.py`, `PyCalcpadConvert.py`, ...) or a scratch console call |
| Settings in the Python wrapper | A sample run with the setting changed from its default, confirming the output changes |

### Full suite (user runs)

Compare Renderings runs the CLI, so it covers the export code PyCalcpad shares with it, but not the wrapper:
```bash
bash .github/scripts/compare-renderings.sh
```
