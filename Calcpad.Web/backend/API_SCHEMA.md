# Calcpad.Web Backend API Schema

> **Localhost-only build.** This branch (`calcpad-web`) only supports loopback bindings. The startup guard in [Program.cs](Program.cs) throws if the bind URL is not `localhost`, `127.0.0.0/8`, or `::1`. Shared storage with users and access levels is the separate S3 server in [../s3-server](../s3-server/README.md), reached through [`/api/s3`](#s3-server-proxy-apis3).

## Base URL

```
http://127.0.0.1:{port}/api/calcpad
```

With neither `CALCPAD_PORT` nor `--urls` set, the server binds `http://127.0.0.1:0` and takes a free port from the OS, so instances never collide. The bound URL is on the `Now listening on:` startup line and is written to the port file (`--port-file <path>`, defaulting to `.calcpad-server.port` beside the binary) for clients to discover.

Setting `CALCPAD_PORT` pins the port and restores the legacy `http://127.0.0.1:9420` base. `ASPNETCORE_URLS` is **not** honored — the host calls `UseUrls` explicitly, which overrides it; pass `--urls` on the command line instead.

---

## Authentication

When the server is launched with `CALCPAD_API_TOKEN` set, every `/api/**` request must carry that value in an `X-Calcpad-Token` header. Anything else gets `401 Unauthorized`. CORS preflights (`OPTIONS`) are exempt — a preflight carries no custom headers, so checking it would fail the real request before it was sent.

```
X-Calcpad-Token: <per-launch token>
```

Both shipped hosts set the variable when they spawn the server and never put it on the command line — argv is readable by any local process through `/proc/{pid}/cmdline` and WMI. The Tauri shell generates it in Rust and hands it to the webview via the `server_token` command; the VS Code extension generates it in the extension host and publishes it in the mode-`0600` lock file so other windows sharing the server can adopt it.

Launches that do not set the variable (a `dotnet run` during development, the sample client, the test harness) stay unauthenticated, and the server logs a warning saying so. Loopback binding, the CORS origin policy, and the `Host`-header check are then the only controls.

---

## Table of Contents

- [GET /health](#get-health)
- [POST /convert](#post-convert)
- [GET /sample](#get-sample)
- [GET /debug-crash](#get-debug-crash)
- [GET /log-level, POST /log-level](#get-log-level-post-log-level)
- [POST /pdf](#post-pdf)
- [GET /pdf/health](#get-pdfhealth)
- [GET /pdf/browser](#get-pdfbrowser)
- [POST /pdf/browser/install](#post-pdfbrowserinstall)
- [POST /docx](#post-docx)
- [POST /highlight](#post-highlight)
- [POST /lint](#post-lint)
- [POST /definitions](#post-definitions)
- [POST /symbol-at-position](#post-symbol-at-position)
- [POST /prettify](#post-prettify)
- [POST /cpdz/decode](#post-cpdzdecode)
- [POST /cpdz/encode](#post-cpdzencode)
- [POST /portable/bundle](#post-portablebundle)
- [POST /portable/package](#post-portablepackage)
- [GET /snippets](#get-snippets)
- [S3 server proxy (/api/s3)](#s3-server-proxy-apis3)
- [Usage Notes](#usage-notes)
- [Environment Variables](#environment-variables)

---

## GET /health

Liveness probe. Answered from inside the MVC pipeline, so a server that is bound but wedged
(thread-pool starvation, a deadlock) fails it.

Does no work, logs nothing of its own, and is excluded from the hang watchdog's completed-request
accounting, so polling it costs nothing and masks nothing. At `verbose` the framework's own
request logging covers it like any other route. Requires `X-Calcpad-Token` like every
other `/api` route. For the Chromium readiness of PDF export see [GET /pdf/health](#get-pdfhealth).

**Response:**
```json
{
  "status": "ok"
}
```

---

## POST /convert

Convert Calcpad source code to HTML. Processes macros, includes, and calculations.

**Request:**
```typescript
interface CalcpadRequest {
  content: string;              // The Calcpad source code to convert
  settings?: Settings;          // Optional Calcpad settings (math, plot, units)
  forceUnwrappedCode?: boolean; // If true, return code without calculation (default: false)
  theme?: string;               // "light" or "dark" (default: "light")
  sourceFilePath?: string;      // Full path of source file on client (used to resolve relative #include against the parent file's directory)

  // Render mode. #pre is hidden when forPrint is true; #post is hidden when enableUi is true.
  forPrint?: boolean;           // Report layout (default: false)
  enableUi?: boolean;           // Render #UI lines as interactive controls (default: false).
                                //   Ignored when forPrint is true — print output carries no controls.
  uiOverrides?: Record<string, string>;
                                // Values entered into #UI controls, keyed by the control identity
                                //   the preview reports in data-ui-var ("L:1", or "L:1:2" for the
                                //   second pass of a loop; a bare "L" covers every declaration).
                                //   Replaces the right-hand side of the annotated assignment, so a
                                //   report reflects what was entered.
  includeLineAnchors?: boolean; // Per-line anchors + error-summary boxes for in-preview line links.
                                //   Defaults to !forPrint. Set true for an on-screen report, false
                                //   for anything written to a file.
  hideErrorLines?: boolean;    // Drops the "on line [N]" reference from error messages, since
                                //   input mode has no source editor for it to point at. Defaults
                                //   to enableUi; the report pane shown beside the form overrides
                                //   it to true even though enableUi is false there.
  stepPauses?: boolean;         // Stop the input form at the first #pause after pauseAfter and
                                //   return X-Calcpad-Pause (default: false). Requires enableUi;
                                //   every other render runs past #pause.
  pauseAfter?: string | null;   // Key of the last #pause the user moved past, as returned in
                                //   X-Calcpad-Pause. null or "start" stops at the first one.

  // Whether this request may run #write/#append. False by default, so a preview refresh does
  // not rewrite the document's output on every keystroke. The front ends resolve their
  // three-way "when to write" setting into this per request: always, only when forPrint, or
  // never until the Export tab's "Write to Disk" asks for it.
  write?: boolean;              // Run #write/#append (default: false)
}
```

The four renderings the front ends expose map onto these as:

| Variant | `forPrint` | `enableUi` | `uiOverrides` | `includeLineAnchors` | `hideErrorLines` |
|---------|-----------|-----------|---------------|----------------------|-------------------|
| Preview | `false` | `false` | — | on screen: default; export: `false` | default (`false`) |
| Report | `true` | `false` | yes | on screen: `true`; export: `false` | default, unless shown beside input form: `true` |
| Input form | `false` | `true` | yes | export: `false` | default (`true`) |

The on-screen input form also sets `stepPauses: true`; its export does not, so the exported form is complete.
| Unwrapped | — | — | — | n/a (`?unwrap=true`) | n/a |

**Response:** HTML content (`text/html`)

Calculation errors do not change the status code — they come back beside the HTML in an `X-Calcpad-Errors` response header, URL-encoded JSON of:

```typescript
Array<{
  sourceLine: number;
  outputLine: number;
  message: string;
  source: "Macro" | "Expression";
  code: string;         // CPD-xxxx, shared with /lint where both report the same problem
  kind: "Syntax" | "Structure" | "Names" | "Values";
  severity: "Error" | "Warning"; // always "Error" from a run
  startColumn: number;  // 0-based, end exclusive; -1 covers the whole line
  endColumn: number;
  additionalRanges?: Array<{ sourceLine, outputLine, startColumn, endColumn }>; // later lines of a continued statement
}>
```

Columns are on the source line. On a macro line, an error in an argument points at the argument and an error in the macro's body covers the call. Errors in `#include`d code cover the whole `#include` line. An error that runs onto later lines of a continued statement lists those parts in `additionalRanges`, and the editors underline from its start to the end of the last part.

The web, desktop and VS Code editors show these errors in their Problems panels, beside the `/lint` diagnostics.

When `stepPauses` is in effect, an `X-Calcpad-Pause` header reports where the form stopped, URL-encoded JSON of:

```typescript
{
  next: string | null;      // pauseAfter for the next step; null when the form reached the end
  previous: string | null;  // pauseAfter for the previous step: "start" goes back to the first
                            //   step; null when already on it
}
```

Both headers are listed in the CORS policy's exposed headers, so a browser client can read them.

A render with line anchors (`includeLineAnchors`, on by default for anything but print) also records what the calculation executed. `/lint` and `/definitions` requests with `useTrace: true` for the same `content` and `sourceFilePath` then use it: variable types come from the run, and lines the run never reached (an untaken `#if` branch) skip type checks. Without `useTrace`, after a render with no line anchors, or for any other content, they use static inference. The editors set `useTrace` when auto-run is on and lint once each run finishes.

Every local `<img src>` comes back with its `{project}`/`{library}`/`{user}` token and any environment variable already expanded to an absolute forward-slash path, resolved against the roots declared anywhere in the `#include` chain. A source with no token is returned as authored, so a relative one still needs joining against `sourceFilePath`'s folder — the only path work left to a client that has to read the file off disk (to base64-inline it for a sandboxed preview, say). An undeclared root is reported as a normal render error and the source is left as written.

The metadata footer (`CalcpadCE Metadata`, `uiOverrides`, `fileInfo`) at the end of the source is removed before rendering, in every parse mode.

---

### Unwrapped output

`POST /convert?unwrap=true` returns the raw, fully expanded source instead of a calculated report, with its `data-text` links rewritten to the per-line anchors so in-preview navigation keeps working. The body field `forceUnwrappedCode` also produces unwrapped output, but only the query parameter rewrites the links.

There is no separate `/convert-unwrapped` endpoint.

---

## GET /sample

Get a sample Calcpad source code document.

**Response:**
```typescript
interface CalcpadRequest {
  content: string;  // Sample Calcpad source code
  // ... other fields at defaults
}
```

---

## GET /debug-crash

Deliberately crashes the server, to verify which failure paths `FileLogger` actually catches. **Served only in the Development environment** — anywhere else it returns `404`, since a plain GET needs no preflight and any page the user visits could otherwise kill their local server.

**Query Parameters:**
| Parameter | Default | Description |
|-----------|---------|-------------|
| mode | `background-thread` | `throw`, `background-thread`, `unobserved-task`, `stackoverflow`, `accessviolation`, `failfast`, or `exit` |

**Response:** `202 Accepted` with `{ mode, note }` for the modes that schedule a crash, `400` for an unknown mode, or no response at all for the modes that terminate the process immediately.

---

## GET /log-level, POST /log-level

Reads and sets the server's log verbosity for the running process. Unlike `debug-crash` this is
served in every environment — quieting a shipped server is the point — and is covered by the
`X-Calcpad-Token` check like any other `/api` route.

Levels, least to most verbose: `error`, `warning` (the default), `information`, `verbose`.
`verbose` adds a line per request, so it is noisy during normal editing, since the editor sends
requests continuously. Crash and hang reports are written regardless of the level.

**GET response:**
```json
{
  "level": "warning",
  "available": ["error", "warning", "information", "verbose"]
}
```

**POST request:**
```json
{
  "level": "verbose"
}
```

Common aliases are accepted (`warn`, `info`, `trace`, `debug`, `off`). `off` maps to `error`, not
to silence.

**POST response:** `200` with `{ level }`, or `400` with `{ error, message, available }` for a level
that does not parse. The level applies immediately and is not persisted — a restart returns to
`CALCPAD_LOG_LEVEL`, or to `warning`.

ASP.NET's own logging obeys this too: the framework's providers are replaced with one that writes
through `FileLogger`, so a change here takes effect on framework entries without a restart and
they reach `CalcpadServer-{date}.log` alongside Calcpad's own. Framework entries are far denser
than ours at the same nominal level, so its `Information` and `Debug` are both reported at
`verbose`, and its `Trace` is dropped. Kestrel's `Now listening on: <url>` is the one exception,
emitted at every level because the desktop host reads the bound URL out of stdout when the port
file is unavailable.

---

## POST /pdf

Generate a PDF from HTML content using Playwright browser automation and PDFsharp.

**Request:**
```typescript
interface PdfGenerateRequest {
  html: string;              // HTML content to convert to PDF (required)
  options?: PdfOptions;      // PDF generation settings
}
```

The browser executable is never taken from the request — an executable path off the wire
is an arbitrary-process-launch primitive. It comes from `BrowserPath` in `appsettings.json`
or the `BROWSER_PATH` environment variable, else auto-detection. See
[GET /pdf/browser](#get-pdfbrowser).

```typescript

interface PdfOptions {
  // Page settings
  format?: string;           // Letter | Legal | Tabloid | Ledger | A0-A6 (default: "Letter")
  orientation?: string;      // "portrait" or "landscape" (default: "portrait")

  // Margins — a length with a unit, e.g. "2cm", "0.5in", "12mm"
  marginTop?: string;        // Top margin (default: "0.75in")
  marginRight?: string;      // Right margin (default: "0.5in")
  marginBottom?: string;     // Bottom margin (default: "0.75in")
  marginLeft?: string;       // Left margin (default: "0.5in")

  // Header and footer content. An empty/omitted value simply leaves that slot blank.
  headerFooterLines?: string; // Separator lines drawn: "both" | "header" | "footer" | "none" (default: "both")
  lineColor?: string;        // Separator line color, "#rrggbb" (default: "#b3b3b3")
  documentTitle?: string;    // Header, left, bold (the client sends the file's Info title)
  showTitle?: boolean;       // Whether documentTitle is drawn (default: true)
  showPageNumbers?: boolean; // "Page n of m", footer right (default: true)
  showDate?: boolean;        // Timestamp, header right (default: true)
  dateTimeFormat?: string;   // .NET format string for the timestamp (empty uses "g")
}
```

Unrecognized properties are ignored, so a settings blob written by an older client
is still accepted.

**Response:** PDF binary (`application/pdf`, filename: `document.pdf`)

**503 — no usable browser:** rendering needs a Chromium-family browser and none was found.
The server does **not** download one on its own unless `AllowChromiumDownload` is set
(`appsettings.json`, or the `ALLOW_CHROMIUM_DOWNLOAD` environment variable). Clients are
expected to ask the user and then call `POST /pdf/browser/install`.

```json
{
  "error": "No usable browser",
  "code": "BROWSER_NOT_FOUND",
  "message": "No Chromium-family browser was found. …",
  "canDownload": true,
  "downloadSizeMb": 180
}
```

**503 — browser failed to start:** a browser was found but would not launch, even after the
server retried once. Usually transient (for example, the browser is mid-update), so clients
offer a retry rather than a download.

```json
{
  "error": "Browser failed to start",
  "code": "BROWSER_LAUNCH_FAILED",
  "message": "The browser at '…' was found but failed to start (…). …",
  "path": "C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe"
}
```

---

## GET /pdf/health

Health check for the PDF generation service.

**Response:**
```json
{
  "status": "ok",
  "service": "calcpad-pdf",
  "version": "2.0.0"
}
```

---

## GET /pdf/browser

Which browser PDF export would use. Resolves without launching or downloading anything,
so a client can warn before an export rather than after one fails.

**Response:**
```json
{
  "available": true,
  "source": "system",
  "path": "C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe",
  "downloadAllowed": false,
  "downloadSizeMb": 180
}
```

`source` is `configured` (`BrowserPath`/`BROWSER_PATH`), `system` (auto-detected Chrome/Edge/Chromium),
`downloaded` (a previously installed headless Chromium), or `none`.

---

## POST /pdf/browser/install

Downloads the bundled headless Chromium (ChromeHeadlessShell) into `chromium/` beside the
server binary and returns immediately if one is already there. Call this **only after the
user has agreed** — it is a multi-hundred-megabyte download, and it is the one path that
downloads regardless of `AllowChromiumDownload` because the caller is relaying consent.

**Response:**
```json
{ "installed": true, "path": "…/chromium/chrome-headless-shell-win64/chrome-headless-shell.exe" }
```

---

## POST /docx

Generate a Word `.docx` from the source. Runs the calcpad → HTML pipeline and feeds the result through `Calcpad.OpenXml.OpenXmlWriter`.

**Request:** Same as `/convert` (uses `CalcpadRequest`). `forPrint` and `uiOverrides` are honored, so the caller chooses between a report and the preview layout. `enableUi` and `includeLineAnchors` are ignored — a Word document has neither controls nor navigation anchors.

**Response:** Word binary (`application/vnd.openxmlformats-officedocument.wordprocessingml.document`)

---

## POST /highlight

Tokenize Calcpad source code for syntax highlighting. Supports include file resolution for accurate macro-aware tokenization.

**Request:**
```typescript
interface HighlightRequest {
  content: string;          // The Calcpad source code to tokenize
  includeText?: boolean;    // Whether to include token text in response (default: false)
  sourceFilePath?: string;  // Full path of source file on client (for resolving relative #include)
  macroCalls?: number;      // App-level macro call mode: 0=auto, 1=on, 2=off (default 0)
}
```

**Response:**
```typescript
interface HighlightResponse {
  tokens: HighlightToken[];
}

interface HighlightToken {
  line: number;      // Zero-based line number
  column: number;    // Zero-based column (character offset from start of line)
  length: number;    // Length of the token in characters
  type: string;      // Token type name for display/debugging
  typeId: number;    // Token type ID for efficient processing
  text?: string;     // Actual token text (only if includeText is true)
}
```

**Token Types (typeId):**
| ID | Type | Description |
|----|------|-------------|
| 0 | None | Whitespace or unknown content |
| 1 | Const | Numeric constants (e.g., 123, 3.14, 1e-5) |
| 2 | Operator | Operators (e.g., +, -, *, /, =) |
| 3 | Bracket | Brackets: (), [], {} |
| 4 | LineContinuation | Line continuation marker (trailing `_`) |
| 5 | Variable | Variable identifiers |
| 6 | LocalVariable | Local variables scoped to expressions (function params, #for vars, command scope vars) |
| 7 | Function | Function names (built-in or user-defined) |
| 8 | Macro | Macro names (ending with $) |
| 9 | MacroParameter | Macro parameters in #def statements |
| 10 | Units | Unit identifiers (e.g., m, kg, N/m^2) |
| 11 | Setting | Setting variables (PlotHeight, PlotWidth, Precision, Tol, ...) |
| 12 | Keyword | Keywords starting with # (e.g., #include, #def, #hide) |
| 13 | ControlBlockKeyword | Control-block keywords (#if, #else, #for, #while, #repeat) |
| 14 | EndKeyword | Block terminators (#end if, #loop, #end def) |
| 15 | Command | Commands starting with $ (e.g., $Plot, $Root, $Sum) |
| 16 | Include | Include file paths |
| 17 | FilePath | File paths in data exchange keywords (#read, #write, #append) |
| 18 | DataExchangeKeyword | Sub-keywords in data exchange statements (from, to, sep, type) |
| 19 | Comment | Comments enclosed in ' or " |
| 20 | HtmlComment | HTML comments |
| 21 | Tag | HTML tags within comments |
| 22 | HtmlContent | Text content inside HTML tags |
| 23 | JavaScript | Script content |
| 24 | Css | Style content |
| 25 | Svg | Inline SVG markup |
| 26 | Input | Input markers (? or #{...}) |
| 27 | Format | Format specifiers (e.g., :f2, :e3) |
| 28 | SettingsJson | Embedded settings JSON in a metadata comment |

**Example Request:**
```json
{
  "content": "a = 5*m\nb = sin(45)",
  "includeText": true
}
```

**Example Response:**
```json
{
  "tokens": [
    { "line": 0, "column": 0, "length": 1, "type": "Variable", "typeId": 5, "text": "a" },
    { "line": 0, "column": 2, "length": 1, "type": "Operator", "typeId": 2, "text": "=" },
    { "line": 0, "column": 4, "length": 1, "type": "Const", "typeId": 1, "text": "5" },
    { "line": 0, "column": 5, "length": 1, "type": "Operator", "typeId": 2, "text": "*" },
    { "line": 0, "column": 6, "length": 1, "type": "Units", "typeId": 10, "text": "m" },
    { "line": 1, "column": 0, "length": 1, "type": "Variable", "typeId": 5, "text": "b" },
    { "line": 1, "column": 2, "length": 1, "type": "Operator", "typeId": 2, "text": "=" },
    { "line": 1, "column": 4, "length": 3, "type": "Function", "typeId": 7, "text": "sin" },
    { "line": 1, "column": 7, "length": 1, "type": "Bracket", "typeId": 3, "text": "(" },
    { "line": 1, "column": 8, "length": 2, "type": "Const", "typeId": 1, "text": "45" },
    { "line": 1, "column": 10, "length": 1, "type": "Bracket", "typeId": 3, "text": ")" }
  ]
}
```

---

## POST /lint

Lint Calcpad source code and return diagnostics (errors, warnings, and informational messages). Supports lint-ignore regions via comments.

**Request:**
```typescript
interface LintRequest {
  content: string;          // The Calcpad source code to lint
  sourceFilePath?: string;  // Full path of source file on client
  useTrace?: boolean;       // Use the last /convert trace for this exact content (default false)
  isComplex?: boolean;      // Editor's complex mode; Core's check starts in it until a #settings changes it (default false)
  macroCalls?: number;      // App-level macro call mode: 0=auto, 1=on, 2=off (default 0)
}
```

**Response:**
```typescript
interface LintResponse {
  errorCount: number;
  warningCount: number;
  diagnostics: LintDiagnostic[];
  includeOnly: LintDiagnostic[];  // Errors for included files only; the run already shows them here
}

interface LintDiagnostic {
  line: number;        // Zero-based line number
  column: number;      // Zero-based column (start position)
  endColumn: number;   // Zero-based end column position
  code: string;        // Error code (e.g., "CPD-3301")
  message: string;
  severity: string;    // "error", "warning", or "information"
  severityId: number;  // 0=Error, 1=Warning, 2=Information
  source: string;      // Default: "Calcpad Linter"
  related?: LintRelatedLocation[];  // Linked locations; null when none
  includeOrigins?: LintIncludeOrigin[];  // Places in included files; null when none
}

interface LintRelatedLocation {
  line: number;
  column: number;
  endColumn: number;
  message: string;
}

interface LintIncludeOrigin {
  filePath: string;    // Absolute path of the included file
  line: number;        // Zero-based line in the included file
  column: number;      // -1 for the whole line
  endColumn: number;   // -1 for the whole line
  message: string;     // The message without its "file line N: " prefix
}
```

An error in an included file is reported on its `#include` line, with the message prefixed by the file name and line. An error in the body of a macro from an included file is reported, prefixed the same way, on the call. `includeOrigins` gives its place in the included file, so an editor with that file open can mark it there too. `includeOnly` holds such macro body errors that the run already reported at the call; they are not shown in this file, only in the included one.

An error in a macro or custom function body found at a call is reported on the call, with `related` pointing at the body. The first call that finds it also gets a diagnostic on the body text, with `related` pointing back at the call. A custom function body is judged at its first call: a name it reads must be defined by then.

**Error Codes:**

| Code | Category | Description |
|------|----------|-------------|
| **Stage 1: Pre-include validation (CPD-11xx)** |||
| CPD-1101 | Include | Malformed #include statement |
| CPD-1102 | Include | Missing #include filename |
| CPD-1103 | Include | Deprecated #include input values |
| CPD-1104 | Include | Include file not found |
| CPD-1105 | Include | Circular #include |
| CPD-1106 | Include | Invalid #ProjectPath or #LibraryPath |
| CPD-1107 | Include | Vetted module changed in storage |
| **Stage 2: Macro definitions (CPD-22xx)** |||
| CPD-2200 | Macro | Macro or include error |
| CPD-2201 | Macro | Duplicate macro definition |
| CPD-2202 | Macro | Macro name must end with '$' |
| CPD-2203 | Macro | Macro parameter must end with '$' |
| CPD-2204 | Macro | Invalid macro name (must start with a letter) |
| CPD-2205 | Macro | Malformed #def syntax |
| CPD-2206 | Macro | Unmatched #def or #end def |
| CPD-2207 | Macro | Nested macro definition not allowed |
| CPD-2208 | Macro | Macro parameter must start with a letter |
| CPD-2209 | Macro | Macro definition inside a control block has no effect |
| CPD-2210 | Macro | Invalid character in macro name |
| CPD-2211 | Macro | Invalid character in macro parameter |
| CPD-2212 | Macro | Duplicate macro parameter |
| CPD-2213 | Macro | Required parameter after optional parameter |
| **Stage 3: Balance (CPD-31xx)** |||
| CPD-3101 | Balance | Unmatched opening parenthesis |
| CPD-3102 | Balance | Unmatched closing parenthesis |
| CPD-3103 | Balance | Unmatched opening square bracket |
| CPD-3104 | Balance | Unmatched closing square bracket |
| CPD-3105 | Balance | Unmatched opening curly brace or control block |
| CPD-3106 | Balance | Unmatched closing curly brace |
| **Stage 3: Naming (CPD-32xx)** |||
| CPD-3201 | Naming | Invalid variable name (must start with a letter) |
| CPD-3202 | Naming | Invalid function name |
| CPD-3203 | Naming | Function name conflicts with a built-in function |
| CPD-3205 | Naming | Variable name conflicts with a built-in constant |
| CPD-3206 | Naming | Function must have at least one parameter |
| CPD-3207 | Naming | Required parameter after optional parameter in function definition |
| **Stage 3: Usage (CPD-33xx)** |||
| CPD-3301 | Usage | Undefined variable |
| CPD-3302 | Usage | Function called with the wrong number of parameters |
| CPD-3303 | Usage | Undefined macro |
| CPD-3304 | Usage | Macro called with the wrong number of parameters |
| CPD-3305 | Usage | Undefined function |
| CPD-3307 | Usage | Too few parameters |
| CPD-3308 | Usage | Too many parameters |
| CPD-3310 | Usage | Undefined unit |
| CPD-3311 | Usage | Empty parameter in a function call |
| CPD-3312 | Usage | Unused variable |
| CPD-3313 | Usage | Redefinition of existing function |
| CPD-3314 | Usage | Unknown keyword argument |
| CPD-3315 | Usage | Unknown keyword argument in function call |
| CPD-3316 | Usage | Duplicate keyword argument in a macro call |
| CPD-3317 | Usage | Circular macro reference |
| **Stage 3: Semantic (CPD-34xx)** |||
| CPD-3401 | Semantic | Invalid operator usage |
| CPD-3402 | Semantic | Unknown command name |
| CPD-3403 | Semantic | Unknown directive |
| CPD-3404 | Semantic | Invalid assignment |
| CPD-3405 | Semantic | # directive not allowed inside a command block |
| CPD-3406 | Semantic | Invalid command syntax |
| CPD-3407 | Semantic | Incomplete expression |
| CPD-3408 | Semantic | Command variable mismatch |
| CPD-3409 | Semantic | Reassignment of a constant |
| CPD-3410 | Semantic | Outer-scope assignment (←) to an undefined variable |
| CPD-3411 | Semantic | Invalid paramType value in a metadata comment |
| CPD-3412 | Semantic | Invalid metadata-comment JSON |
| CPD-3413 | Semantic | Invalid #settings JSON |
| CPD-3414 | Semantic | Invalid PDF settings in a metadata comment |
| CPD-3415 | Semantic | Invalid #UI format |
| CPD-3416 | Semantic | 'uiOverrides' metadata comment not at the end of the file |
| CPD-3417 | Semantic | Duplicate 'uiOverrides' metadata comment |
| CPD-3418 | Semantic | 'uiOverrides' sharing a comment with another key |
| CPD-3419 | Semantic | Deprecated stored input value |
| CPD-3420 | Semantic | Deprecated #input keyword |
| CPD-3421 | Semantic | 'fileInfo' metadata comment not on the last line |
| **Stage 3: Format (CPD-36xx)** |||
| CPD-3601 | Format | Invalid format specifier |
| **Core calculation errors (CPD-5xxx)** |||
| CPD-5101 | Syntax | Cannot evaluate literal |
| CPD-5102 | Syntax | Expression is empty |
| CPD-5103 | Syntax | Missing operand |
| CPD-5104 | Syntax | Cannot evaluate as type |
| CPD-5105 | Syntax | Invalid expression (stack leak) |
| CPD-5106 | Syntax | Invalid expression (empty stack) |
| CPD-5107 | Syntax | Undefined input field |
| CPD-5108 | Syntax | Cannot parse number |
| CPD-5109 | Syntax | More than one assignment |
| CPD-5110 | Syntax | Unexpected delimiter |
| CPD-5111 | Syntax | Missing delimiter in function definition |
| CPD-5112 | Syntax | Duplicate keyword argument in a function call |
| CPD-5113 | Syntax | Missing item in a $Plot or $Map command |
| CPD-5114 | Syntax | Bracket mismatch |
| CPD-5115 | Syntax | Function definition inside a solver block |
| CPD-5116 | Syntax | Missing file name |
| CPD-5117 | Syntax | Invalid data type |
| CPD-5118 | Syntax | Missing matrix index |
| CPD-5119 | Syntax | Invalid number of indexes |
| CPD-5121 | Syntax | Invalid `#for` header |
| CPD-5122 | Syntax | Assignment must follow a variable or function name |
| CPD-5120 | Syntax | More than one delimiter in a plot command |
| CPD-5201 | Blocks | Condition cannot be empty |
| CPD-5202 | Blocks | Duplicate #else |
| CPD-5203 | Blocks | #else if after #else |
| CPD-5204 | Blocks | Blocks nested too deeply |
| CPD-5301 | Names | Cannot evaluate as a function |
| CPD-5302 | Names | Cannot evaluate as a function or operator |
| CPD-5303 | Names | Cannot redefine existing units |
| CPD-5304 | Names | Right side must be constant |
| CPD-5305 | Names | Recursion not allowed in function definition |
| CPD-5306 | Names | Circular function reference |
| CPD-5401 | Values | Power must be unitless |
| CPD-5402 | Values | Right side does not evaluate to units |
| CPD-5403 | Values | Inconsistent units |
| CPD-5404 | Values | Invalid units for function |
| CPD-5405 | Values | Root index must be unitless |
| CPD-5406 | Values | Root index cannot be complex |
| CPD-5407 | Values | Root index must be an integer greater than 1 |
| CPD-5408 | Values | Factorial argument out of range |
| CPD-5409 | Values | Factorial argument must be unitless |
| CPD-5410 | Values | Factorial argument must be a positive integer |
| CPD-5411 | Values | Factorial argument cannot be complex |
| CPD-5412 | Values | Remainder denominator must be unitless |
| CPD-5413 | Values | Both values must be integers |
| CPD-5414 | Values | Calculated units inconsistent with target units |
| CPD-5415 | Values | Inconsistent units for assigned value |
| CPD-5416 | Values | Inconsistent units for assigned value |
| CPD-5417 | Values | Result is not a real number |
| CPD-5418 | Values | Argument out of range |
| CPD-5419 | Values | Condition cannot be complex |
| CPD-5420 | Values | Condition result is invalid |
| CPD-5421 | Values | Plot limits are identical |
| CPD-5422 | Values | Inconsistent units in operation |
| CPD-5423 | Values | Units raised to a complex power |
| CPD-5424 | Values | Cannot evaluate remainder |
| CPD-5501 | Vectors and matrices | Index out of range |
| CPD-5502 | Vectors and matrices | Cannot assign vector to scalar |
| CPD-5503 | Vectors and matrices | Value must be scalar |
| CPD-5504 | Vectors and matrices | Value must be real |
| CPD-5505 | Vectors and matrices | Value must be a positive integer |
| CPD-5506 | Vectors and matrices | Value must be a matrix |
| CPD-5507 | Vectors and matrices | Value must be a vector |
| CPD-5508 | Vectors and matrices | Step cannot be zero |
| CPD-5509 | Vectors and matrices | Vector size limit exceeded |
| CPD-5510 | Vectors and matrices | Cross product needs 2 or 3 element vectors |
| CPD-5511 | Vectors and matrices | Function not defined in complex mode |
| CPD-5512 | Vectors and matrices | Matrix dimensions do not match |
| CPD-5513 | Vectors and matrices | Matrix must be square |
| CPD-5514 | Vectors and matrices | Lp norm needs p >= 1 |
| CPD-5515 | Vectors and matrices | Matrix must be symmetric |
| CPD-5516 | Vectors and matrices | Matrix is not positive definite |
| CPD-5517 | Vectors and matrices | Matrix is singular |
| CPD-5518 | Vectors and matrices | Matrix is singular or close to singular |
| CPD-5519 | Vectors and matrices | Vectors and matrices not supported in complex mode |
| CPD-5520 | Vectors and matrices | Cannot interpolate with a non-scalar value |
| CPD-5521 | Vectors and matrices | Jacobi iteration failed |
| CPD-5522 | Vectors and matrices | Invalid operand |
| CPD-5523 | Vectors and matrices | Invalid argument |
| CPD-5524 | Vectors and matrices | Argument is not an eigenvalue |
| CPD-5525 | Vectors and matrices | QL algorithm failed to converge |
| CPD-5526 | Vectors and matrices | Matrix size limit exceeded |
| CPD-5527 | Vectors and matrices | Embedded data size limit exceeded |
| CPD-5528 | Vectors and matrices | Datagrid size limit exceeded |
| CPD-5529 | Vectors and matrices | Matrix needs at least as many rows as columns |
| CPD-5530 | Vectors and matrices | Variable is not a matrix |
| CPD-5531 | Vectors and matrices | Value must be a high-performance matrix |
| CPD-5532 | Vectors and matrices | Value must be a high-performance vector |
| CPD-5533 | Vectors and matrices | FFT input needs one or two rows |
| CPD-5534 | Vectors and matrices | Matrix is ill-conditioned |
| CPD-5535 | Vectors and matrices | PCG solver failed to converge |
| CPD-5536 | Vectors and matrices | SVD failed to converge |
| CPD-5537 | Vectors and matrices | Complex value outside of complex mode |
| CPD-5601 | Solvers | Cannot evaluate the function for the solver variable |
| CPD-5602 | Solvers | Function not defined for the solver variable |
| CPD-5603 | Solvers | Solver limits out of range |
| CPD-5604 | Solvers | No solution |
| CPD-5701 | Files | Cannot write PNG file |
| CPD-5702 | Files | Cannot write SVG file |
| CPD-5703 | Files | Cannot convert PNG to Base64 |
| CPD-5704 | Files | File not found |
| CPD-5705 | Files | Path not found |
| CPD-5706 | Files | File format not supported |
| CPD-5707 | Files | Cannot read or write data file |
| CPD-5900 | Run limits | Unexpected error |
| CPD-5901 | Run limits | Interrupted by user |
| CPD-5902 | Run limits | Calculations not active |
| CPD-5903 | Run limits | Possibly infinite loop |
| CPD-5904 | Run limits | Too many errors |
| CPD-5905 | Run limits | Iteration limit exceeded |
| CPD-5906 | Run limits | Output too long |

**Example Request:**
```json
{
  "content": "a = 5\nb = unknownVar\nc = sin()"
}
```

**Example Response:**
```json
{
  "errorCount": 2,
  "warningCount": 0,
  "diagnostics": [
    {
      "line": 1,
      "column": 4,
      "endColumn": 14,
      "code": "CPD-3301",
      "message": "Undefined variable: 'unknownVar'",
      "severity": "error",
      "severityId": 0,
      "source": "Calcpad Linter"
    },
    {
      "line": 2,
      "column": 4,
      "endColumn": 9,
      "code": "CPD-3307",
      "message": "Too few parameters: 'sin' requires at least 1 parameter(s), got 0",
      "severity": "error",
      "severityId": 0,
      "source": "Calcpad Linter"
    }
  ]
}
```

---

## POST /definitions

Get detailed definitions (macros, functions, variables, custom units) from Calcpad source code. Returns type information, parameters, return types, source locations, and metadata from doc comments.

**Request:**
```typescript
interface DefinitionsRequest {
  content: string;          // The Calcpad source code to analyze
  sourceFilePath?: string;  // Full path of source file on client
  useTrace?: boolean;       // Use the last /convert trace for this exact content (default false)
  macroCalls?: number;      // App-level macro call mode: 0=auto, 1=on, 2=off (default 0)
}
```

**Response:**
```typescript
interface DefinitionsResponse {
  macros: MacroDefinitionDto[];
  functions: FunctionDefinitionDto[];
  variables: VariableDefinitionDto[];
  customUnits: CustomUnitDefinitionDto[];
  projectPath: string | null;  // Resolved absolute #ProjectPath, or null when undeclared/unresolvable
  libraryPath: string | null;  // Resolved absolute #LibraryPath, or null when undeclared/unresolvable
  parseModes: ParseModeRangeDto[];  // Source lines in #html/#markdown mode, after macro and #include expansion
}

interface ParseModeRangeDto {
  startLine: number;           // Zero-based first line
  endLine: number;             // Zero-based last line, inclusive
  mode: 'html' | 'markdown';   // Lines not covered by a range are Calcpad
}

interface MacroDefinitionDto {
  name: string;
  parameters: string[];
  isMultiline: boolean;
  content: string[];
  lineNumber: number;
  source: string;                  // "local" or "include"
  sourceFile?: string;
  description?: string;
  paramTypes?: string[];
  paramDescriptions?: string[];
}

interface FunctionDefinitionDto {
  name: string;
  parameters: string[];
  expression?: string;
  returnType: string;
  returnTypeId: number;
  hasCommandBlock: boolean;
  commandBlockType?: string;          // "Inline", "Block", or "While"
  commandBlockStatements?: string[];
  lineNumber: number;
  source: string;
  sourceFile?: string;
  description?: string;
  paramTypes?: string[];
  paramDescriptions?: string[];
}

interface VariableDefinitionDto {
  name: string;
  expression?: string;           // Right-hand side of the first definition; the first executed one when a trace matches
  type: string;                  // "Various" when a matching trace saw the type change
  typeId: number;
  typeChanges: VariableTypeChangeDto[] | null;  // Set only alongside "Various": where each new type starts
  lineNumber: number;            // Zero-based; the first executed definition when a trace matches
  source: string;
  sourceFile?: string;
  description?: string;
}

interface VariableTypeChangeDto {
  line: number;                  // Zero-based line of the assignment
  type: string;                  // Value, Vector or Matrix
}

interface CustomUnitDefinitionDto {
  name: string;
  expression?: string;
  lineNumber: number;
  source: string;
  sourceFile?: string;
  description?: string;
}
```

**Type IDs (typeId / returnTypeId):**
| ID | Type | Description |
|----|------|-------------|
| 0 | Unknown | Type could not be determined |
| 1 | Value | Scalar numeric value |
| 2 | Vector | Vector (1D array) |
| 3 | Matrix | Matrix (2D array) |
| 4 | CustomUnit | Custom unit definition |
| 5 | Function | Function type |
| 6 | InlineMacro | Inline macro |
| 7 | MultilineMacro | Multiline macro |
| 8 | Various | Type varies (assigned different types in different places) |

**Example Request:**
```json
{
  "content": "#def double$(x$) = 2*x$\nmyFunc(a; b) = a + b\nvec = [1; 2; 3]\n.ksi = 1000*psi"
}
```

**Example Response:**
```json
{
  "macros": [
    {
      "name": "double$",
      "parameters": ["x$"],
      "isMultiline": false,
      "content": ["2*x$"],
      "lineNumber": 0,
      "source": "local"
    }
  ],
  "functions": [
    {
      "name": "myFunc",
      "parameters": ["a", "b"],
      "expression": "a + b",
      "returnType": "Value",
      "returnTypeId": 1,
      "hasCommandBlock": false,
      "lineNumber": 1,
      "source": "local"
    }
  ],
  "variables": [
    {
      "name": "vec",
      "expression": "[1; 2; 3]",
      "type": "Vector",
      "typeId": 2,
      "lineNumber": 2,
      "source": "local"
    }
  ],
  "customUnits": [
    {
      "name": "ksi",
      "expression": "1000*psi",
      "lineNumber": 3,
      "source": "local"
    }
  ]
}
```

**Command Block Functions Example:**

Note: Command blocks use function syntax like `if()`, `$Repeat{}`, etc. instead of `#if`, `#for` directives.

```json
{
  "content": "filterVec(v; val) = $Inline{result = vector(0); $Repeat{result = if(v.(i) > val; join(result; v.(i)); result) @ i = 1 : len(v)}; result}"
}
```

Response includes:
```json
{
  "functions": [
    {
      "name": "filterVec",
      "parameters": ["v", "val"],
      "expression": "$Inline{result = vector(0); ...}",
      "returnType": "Vector",
      "returnTypeId": 2,
      "hasCommandBlock": true,
      "commandBlockType": "Inline",
      "commandBlockStatements": [
        "result = vector(0)",
        "$Repeat{result = if(v.(i) > val; join(result; v.(i)); result) @ i = 1 : len(v)}",
        "result"
      ],
      "lineNumber": 0,
      "source": "local"
    }
  ]
}
```

---

## POST /symbol-at-position

Resolve a cursor position to the user-defined symbol under it and return every occurrence of that symbol — definition, reassignments, and usages. One round-trip serves go-to-definition, find-all-references, and rename; the matching heuristic lives on the server so clients don't each re-implement it.

**Request:**
```typescript
interface SymbolAtPositionRequest {
  content: string;
  line: number;             // Zero-based line of the cursor in the original source
  column: number;           // Zero-based column of the cursor
  sourceFilePath?: string;  // Full path of source file on client (resolves #include)
  macroCalls?: number;      // App-level macro call mode: 0=auto, 1=on, 2=off (default 0)
}
```

**Response:**
```typescript
interface SymbolAtPositionResponse {
  symbolName: string;
  kind: "variable" | "function" | "macro";
  locations: SymbolLocationDto[];
}

interface SymbolLocationDto {
  line: number;          // Mapped back through all pipeline stages
  column: number;
  length: number;
  source: string;        // "local" or "include"
  sourceFile?: string;
  isAssignment: boolean; // True for definitions and reassignments
}
```

`null` is returned when no user-defined symbol sits under the position.

**Example Request:**
```json
{
  "content": "a = 5\nb = a + 1\nc = a * b",
  "line": 1,
  "column": 4
}
```

**Example Response:**
```json
{
  "symbolName": "a",
  "kind": "variable",
  "locations": [
    { "line": 0, "column": 0, "length": 1, "source": "local", "isAssignment": true },
    { "line": 1, "column": 4, "length": 1, "source": "local", "isAssignment": false },
    { "line": 2, "column": 4, "length": 1, "source": "local", "isAssignment": false }
  ]
}
```

---

## POST /prettify

Re-indent Calcpad source by tracking control-block depth across `#if`/`#else`/`#end if`, `#for`/`#while`/`#repeat`/`#loop`, and multiline `#def`/`#end def`. Only leading whitespace is adjusted; line endings and content are preserved.

**Request:**
```typescript
interface PrettifyRequest {
  content: string;
  indentUnit?: string;            // Emitted per indent level (default: a single tab)
  trimTrailingWhitespace?: boolean; // Default: true
}
```

**Response:**
```typescript
interface PrettifyResponse {
  content: string;   // The re-indented source
}
```

---

## POST /cpdz/decode

Decode a compiled `.cpdz` worksheet to its source text. Accepts both the plain deflate form and the composite archive that bundles images.

**Request:**
```typescript
interface CpdzDecodeRequest {
  data: string;              // base64 of the file's raw bytes
}
```

**Response:**
```typescript
interface CpdzDecodeResponse {
  content: string;           // the decoded Calcpad source
  composite: boolean;        // true when the archive bundles images
}
```

A composite file's original bytes must be passed back as `original` on encode, or those images are lost.

**400** when the bytes are not a valid `.cpdz`: `{ error, message }`.

---

## POST /cpdz/encode

Encode source text as a `.cpdz` worksheet. Run [`/portable/bundle`](#post-portablebundle) first — this endpoint compresses whatever it is handed and does not make a worksheet self-contained.

**Request:**
```typescript
interface CpdzEncodeRequest {
  content: string;
  original?: string;         // base64 of the file being overwritten, when there is one
}
```

Passing `original` for a composite archive keeps every entry but the code, so bundled images survive the save.

**Response:**
```typescript
interface CpdzEncodeResponse {
  data: string;              // base64 of the encoded file's bytes
}
```

---

## POST /portable/bundle

Rewrite a worksheet into the self-contained form a compiled `.cpdz` needs: macros and `#include`d files expanded in place, every `#read` replaced by the data it imports (hidden, so it stays out of the report), and an included file's relative image paths made absolute. Images themselves are left for the caller to embed — the host owns the filesystem the editor sees — so the order is bundle, embed images, then `POST /cpdz/encode`.

**Request:**
```typescript
interface PortableBundleRequest {
  content: string;
  sourceFilePath?: string;   // relative #include and #read paths resolve against its folder
  macroCalls?: number;       // App-level macro call mode: 0=auto, 1=on, 2=off (default 0)
}
```

An absolute `#write`/`#append` target is always collapsed to its bare filename, so the output lands beside wherever the worksheet ends up rather than a folder that may not exist there; a relative target already does that and is untouched. `{project}`/`{library}`/`{user}` references are always resolved against this machine's own declared roots.

**Response:**
```typescript
interface PortableBundleResponse {
  content: string;           // no includes, no data files, images by absolute path
}
```

**400** when the worksheet still depends on something that cannot be read (missing `.csv`, unresolved `#include`, an undeclared `{project}`/`{library}` root, or a relative path with no `sourceFilePath` to resolve against), or when two `#write`/`#append` targets collapse onto the same file: `{ error, messages: string[] }`. Nothing is skipped — a worksheet that would fail, or overwrite one output with another, for whoever receives it is not written.

---

## POST /portable/package

Pack a worksheet and the files it references into a ZIP that stays text — the middle ground between a `.cpd`, which only runs where it was written, and a `.cpdz`, which runs anywhere but cannot be read. The document keeps its directives; only their paths change, each rewritten to reach the copy bundled beside it:

```
calc.zip
  calc.cpd
  calc.cpd.refs/  logo.png  library.cpd  loads.csv
```

`#include`, `#read` and local `<img src>` paths are rewritten and their files bundled, recursively through included files. Images given as `http(s):`/`data:` are left as written. Note the asymmetry the engine imposes: an `#include` resolves against the file holding it, while everything else resolves against the *root* document, because includes are expanded before anything else runs — so a path inside a bundled include is rewritten relative to the document, not to the include.

An absolute `#write`/`#append` target is collapsed to its bare filename so the output lands beside wherever the package is unpacked; a relative target is untouched. A `{project}`/`{library}`/`{user}` reference is resolved against this machine's own declared roots and bundled like any other — a package that still needed a root declared on the recipient's side would not be portable, and its root must therefore be declared here or the export is refused.

**Request:** `PortableBundleRequest` (as above).

**Response:**
```typescript
interface PortablePackageResponse {
  data: string;              // base64 of the .zip
  name: string;              // suggested file name, from the document's own
  refsFolder: string;        // "<document>.refs"
  bundled: string[];         // the entries packed beside the document
}
```

**400** when the package cannot be built: `{ error, messages: string[] }`. Two refusals, both naming what to fix — a reference that cannot be read (including one through an undeclared `{project}`/`{library}` root), and two `#write`/`#append` targets that would collapse onto the same file. Two references sharing a file name is not one of them: the flat refs folder renames the second, and any further one, `name-1.ext`, `name-2.ext` and so on instead. Nothing partial is ever returned.

---

## GET /snippets

Get all available snippets for autocomplete/intellisense. Returns snippet definitions with insert text, descriptions, categories, and parameter info.

**Query Parameters:**
| Parameter | Type | Description |
|-----------|------|-------------|
| category | string | Optional. Filter snippets by category prefix (e.g., "Functions", "Functions/Trigonometric") |

**Response:**
```typescript
interface SnippetsResponse {
  count: number;
  snippets: SnippetDto[];
}

interface SnippetDto {
  insert: string;                     // Use '§' as cursor placeholder
  description: string;                // Short label for tooltips and completion detail
  documentation?: string;             // Long-form Markdown description for hover docs
  example?: string;                   // Calcpad usage example, rendered as a fenced code block
  label?: string;                     // Display label (defaults to description)
  category: string;                   // e.g. "Functions/Trigonometric"
  quickType?: string;                 // Shortcut without ~ prefix (e.g., "a" means ~a -> insert)
  keywordType?: string;               // "Function", "Keyword", "Command", "Constant", "Unit",
                                      //   "Operator", "Setting", "ControlBlockKeyword", "EndKeyword".
                                      //   Null for UI-only snippets.
  returnType?: string;                // CalcpadType name (null for non-functions)
  returnTypeDescription?: string;     // e.g. "Angle in radians"
  isElementWise: boolean;             // Operates element-wise on vectors/matrices
  acceptsAnyCount: boolean;           // Parameter-count validation is skipped (switch, gcd, lcm, ...)
  parameters?: SnippetParameterDto[]; // Parameter info for functions (null for non-functions)
}

interface SnippetParameterDto {
  name: string;
  description?: string;
  type?: string;                      // ParameterType name ("Scalar", "Vector", "Matrix", "Any", ...)
  typeDescription?: string;           // Falls back to type when null
  isOptional: boolean;
  isVariadic: boolean;                // The type applies to all remaining arguments
}
```

**Snippet Categories:**
| Category | Description |
|----------|-------------|
| Constants | Mathematical constants (e, pi, etc.) |
| Operators | Arithmetic and comparison operators |
| Functions/Trigonometric | sin, cos, tan, etc. |
| Functions/Hyperbolic | sinh, cosh, tanh, etc. |
| Functions/Exponential | exp, ln, log, etc. |
| Functions/Rounding | round, floor, ceil, trunc |
| Functions/Aggregate | min, max, sum, average, etc. |
| Functions/Conditional | if, switch, and, or, not |
| Functions/Other | abs, sign, random, etc. |
| Functions/Vector | len, range, join, fill, etc. |
| Functions/Matrix | matrix, identity, transpose, etc. |
| Program Flow Control | #if, #else, #for, #while, etc. |
| Modules and Macros | #include, #def, #local |
| Commands | $Plot, $Root, $Sum, etc. |
| Units | Length, mass, time units |

**Example Request:**
```
GET /api/calcpad/snippets
GET /api/calcpad/snippets?category=Functions/Trigonometric
```

**Example Response:**
```json
{
  "count": 3,
  "snippets": [
    {
      "insert": "sin(§)",
      "description": "Sine of angle in radians",
      "category": "Functions/Trigonometric",
      "parameters": [
        { "name": "x", "description": "Angle in radians" }
      ]
    },
    {
      "insert": "min(§; §)",
      "description": "Minimum of multiple scalar values",
      "category": "Functions/Aggregate",
      "parameters": [
        { "name": "values", "description": "Scalar values" }
      ]
    },
    {
      "insert": "#if",
      "description": "Conditional block",
      "category": "Program Flow Control"
    }
  ]
}
```

---

## S3 server proxy (/api/s3)

These routes sit under `/api/s3`, not `/api/calcpad`.
They connect this server to a Calcpad S3 server (see [../s3-server/README.md](../s3-server/README.md)), and the session token stays in this process.
While signed in, `{s3:bucket}` path roots resolve through a local cache in `s3cache/`, a sibling of the logs folder.
A read fetches the bucket's [change list](../s3-server/README.md#change-list-and-hashes) if the one held is older than 2 seconds, and downloads a file only when its hash differs from the copy.
Downloads that do not match their hash are retried once and never kept.
An upload through `/api/s3/upload` is seen by the next read.

The cache holds only the files of running servers:

- Each server process has its own folder, with a `.lock` file that it holds open, and a subfolder for each sign-in.
- Signing out, signing in again, and a 401 delete that sign-in's subfolder.
- Stopping the server deletes its folder.
- The server started by VS Code stops about 10 seconds after the last window closes.
- A killed server can't clean up, so each server start deletes the folders whose lock is free, in the background.
- `s3cache/` is created when the first file is downloaded.

| S3 server response | Cached copy |
|--------------------|-------------|
| Unreachable, timeout, 408, 429, or 5xx | Used, for path and id references alike |
| 401 | Not used; the session ends and its cached files are deleted |
| 403, 404, or another 4xx | Not used, and removed |

A 403, 404, or another 4xx on a change list removes all of that bucket's cached copies.
After a connection failure, timeout, 502, 503, or 504, cached copies are used without contacting the server for 30 seconds.
Signing in again ends that wait.
The server is given 5 seconds to start answering a change list or a download, and a download may pause for up to 10 seconds.
Sign-ins, uploads, and relayed requests may be silent for up to 60 seconds, and check-out requests that send no file for up to 15 seconds.
Results from `/lint`, `/highlight`, and the other content-resolution endpoints are discarded on sign-in and sign-out.
Results that read S3 files are also discarded when a bucket's change list changes.
Those with a local id reference, a failed local include, or a failed S3 fetch expire after 30 seconds.

| Route | Description |
|-------|-------------|
| `GET /api/s3/session` | `{ connected, url, user }` |
| `POST /api/s3/session` | Body `{ url, username, password }`. Signs in and returns the session. The S3 server's error is relayed on failure, and **502** means the URL is unreachable, not an S3 server, or an S3 server too old to send its ID |
| `DELETE /api/s3/session` | Signs out |
| `POST /api/s3/upload` | Body `{ bucket, key, content, sourceFilePath?, replace?, module? }`. Uploads a new file and returns `{ info }`, its `VersionInfo`. `replace` is the id of the version to replace, which is archived. `module: true` submits a [module version](../s3-server/README.md#modules) for approval |
| `POST /api/s3/image` | Body `{ sourceFilePath, path, data, replace? }`, with the image as base64. Uploads an image for the checked-out worksheet at `sourceFilePath` and returns `{ key, src }`. `path` is relative to the worksheet's folder, or to the bucket if it starts with `/`, and `src` refers to the image from the worksheet. **400** if the worksheet is not checked out here, or the path leaves the bucket or isn't an image |
| `POST /api/s3/copy` | Body `{ bucket, key, id?, path }`. Saves the latest version, or the one with this id, as the new file `path`, and returns `{ path }`. The file keeps its ids. **400** `bad_path` for a path in the S3 folders or with another extension, and **409** `exists` if there is a file |
| `POST /api/s3/checkout`, `GET /api/s3/checkouts`, `POST /api/s3/checkin`, `POST /api/s3/resolve`, `POST /api/s3/discard` | See [Check-out and working copies](#check-out-and-working-copies) |
| `GET\|POST\|PUT\|DELETE /api/s3/remote/{path}` | Forwards to the S3 server's `/api/{path}` with the session token. Bodies are passed through as bytes, along with `If-Match`, `If-None-Match`, `ETag`, and `X-Calcpad-*`. `.` and `..` segments are rejected |

`upload` of an existing key is **409** with `code: "exists"`, even while you hold its lock.
Its `current.id` is the value for `replace`.
Only an exact repeat of content you hold no lock on, such as a retry after a lost reply, returns its info.
Files are limited to 100 MB, on upload, check-in, and through `remote`.
A **401** from any route ends the session.

```typescript
interface ObjectInfo {
  key: string;               // logical key, e.g. "steel/beam.cpd"
  storageKey: string;        // archived versions live under ".versions/"
  latest: boolean;
  baseId: string | null;     // stable across versions
  id: string | null;         // this version
  version: number;
  size: number;
  sha256: string | null;
  title: string | null;
  author: string | null;
  updatedBy: string | null;
  updatedAt: string | null;
  uploadSha256: string | null; // the body as sent, before the footer was stamped
}
```

### Check-out and working copies

An existing file is changed by checking it out, editing the working copy, and syncing or checking it in.
The editor's Save writes the working copy like any local file, and only what is on disk is ever sent or kept, so save before calling these routes.
Locks have no expiry, and other worksheets see a change only after it is uploaded.

Working copies are stored in `CalcpadCE/s3-checkouts/{server}/{user}/{bucket}/{key}` under `%APPDATA%` on Windows, `~/.local/share` on Linux, and `~/Library/Application Support` on macOS.
Set `CALCPAD_S3_WORKING_DIR` to use the `s3-checkouts` folder of another folder, e.g. `D:\work` for `D:\work\s3-checkouts`.
`{server}` and `{user}` are hashes, so take paths from the responses.
`{server}` comes from the GUID that the S3 server sends at sign-in, not from its URL.
Nothing deletes a working copy or pending output except a successful upload, an explicit discard (including `resolve`), or a recalculation that makes an output match the server again.
Sign-out, server stop, and cache cleanup leave them.
Desktop and VS Code share the folder, and one operation at a time runs on a file.

All routes need a sign-in.
`key` uses `/`.

```typescript
// POST /api/s3/checkout
interface CheckoutRequest { bucket: string; key: string; }
interface CheckoutResponse {
  bucket: string;
  key: string;
  path: string;                  // open this file
  baseVersionId: string | null;  // null for a file put straight into Garage
  baseVersion: number;
  existing: boolean;             // a working copy was already there and was not touched
  outdated: boolean;             // the server has moved on since that copy was checked out
}

// GET /api/s3/checkouts
interface CheckoutsResponse { checkouts: CheckoutEntry[]; }
interface CheckoutEntry {
  kind: "checkout" | "output" | null;  // null when the record can't be read
  bucket: string | null;               // null, like key and path, when the record can't be read
  key: string | null;
  path: string | null;
  baseVersionId: string | null;
  baseVersion: number | null;
  changed: boolean | null;             // differs from the checked-out version; true for outputs; null if unreadable
  missing: boolean | null;             // the file was deleted or moved
  lockHeld: boolean | null;            // false for outputs; null while the server is unreachable
  lockedBy: string | null;             // set when someone else holds the lock
  lockedAt: string | null;
  writtenBy: string | null;            // outputs: "bucket/key" of a worksheet in the working folder, else its path; "" if unsaved
  writtenAt: string | null;            // outputs
  replaces: boolean | null;            // outputs: the key exists on the server; null if unknown
  error: string | null;                // this entry could not be read
}

// POST /api/s3/checkin
interface CheckinRequest {
  bucket: string;
  key: string;
  keep?: boolean;                // Sync: upload, keep the lock, and stay checked out
}
interface CheckinResponse {
  info: VersionInfo | null;      // the server's latest version; null if it was deleted and nothing was sent
  uploaded: boolean;             // false when there was nothing to send, or an earlier attempt had arrived
  kept: boolean;                 // the file is still in the working folder
  lockHeld: boolean;             // meaningful only when kept
  replaced: boolean;             // Sync rewrote the file (new footer); reload it
  changed: boolean;              // the file still has text that is not on the server
}

// POST /api/s3/resolve, after a refusal with code "outdated"
interface ResolveRequest {
  bucket: string;
  key: string;
  choice: "mine" | "theirs" | "both";
  serverHash: string;            // server.hash from the refusal the user was shown
  keepAs?: string;               // "both": full path for the user's version
}
interface ResolveResponse {
  path: string;
  savedAs: string | null;
  replaced: boolean;             // the file now holds the server's version
  lockHeld: boolean;
  baseVersionId?: string | null; // absent when only savedAs was written
  baseVersion?: number;
  lockedBy?: string;             // "both" while someone else holds the lock
  lockedAt?: string;
}

// POST /api/s3/discard
interface DiscardRequest {
  bucket: string;
  key: string;
  keepAs?: string;               // save the changes here first
  force?: boolean;               // or throw them away
}
interface DiscardResponse {
  discarded: boolean;            // false when newer text was saved meanwhile; the lock is released
  savedAs: string | null;
}
```

**Sync** (`checkin` with `keep: true`) uploads a new version and keeps the lock, and the new version becomes the copy's base.
The file is rewritten with the server's text, which has the new footer; if it was saved again during the upload, only its footer is updated, and `changed` is true.
Syncing an unchanged copy uploads nothing and keeps the lock.
It is refused like a check-in, including `outdated`.

A check-in without `keep` releases the lock and deletes the copy.
If the file is saved during it, the newer text stays, checked out again.
An unchanged copy is released and deleted without uploading, even if the server has moved on.
On any failure, the working copy and the lock stay.
A check-in or Sync whose reply was lost can simply be repeated.

The `resolve` choices:

- `mine`: takes the lock if needed and makes the seen version the base, so the next `checkin` replaces it as a new version.
- `theirs`: replaces the working copy with the server's version, and holds the lock. Reload the file.
- `both`: saves the user's version at `keepAs`, then does `theirs`. While someone else holds the lock, it only saves, and returns `replaced: false`.

`keepAs` must be a full path with the key's extension, outside the S3 folders, and naming no existing file.
A worksheet saved there gets a new `baseId`, `id`, and `version` 1.

#### Pending outputs

A `#write` or `#append` aimed at S3 is saved in the working folder, never uploaded on its own, and listed by `GET checkouts` as `kind: "output"`.
That covers `{s3:bucket}` paths (and roots pointing there) in any worksheet while signed in, and relative paths in a file in the working folder.
If the target is a checked-out data file, the write changes that working copy instead, and no output is listed.
Writing onto a checked-out worksheet, a file ID, or a `{s3:}` path while signed out is an error.

- Relative writes in the working folder are recorded even while signed out.
- A new output is based on the version in the bucket's change list, which is fetched once if this sign-in has none. If that fails, the base is unknown, stays unknown, and the write still succeeds.
- Only the worksheet that last wrote an output reads it back; all others read the server's version. While signed out, every worksheet reads it. Unsaved worksheets count as one.
- `#append` is a worksheet error if the server can't be reached and nothing is pending or cached.
- `#append` starts from the server's content, then adds to the pending output on each calculation, like a local file.
- Output matching the server's current version is not listed.
- `checkin` uploads it (`keep` is ignored). A new key is created; an existing one is locked, checked against the base, uploaded, and unlocked. An unknown base with an existing file is `outdated`. If it is rewritten during the upload, the newer content stays pending (`kept: true`).
- `resolve`: `mine` makes the seen version the base (call `checkin` next), `theirs` drops the output, and `both` saves it at `keepAs` and drops it. None of them takes a lock, and `replaced` is always false.
- `discard` needs `force: true` or `keepAs`. It works offline, unless a failed upload may have left a lock on the server, which has to be released first.
- `checkout` of a key with a pending output is refused with `pending_output`.

Errors are `{ error, code?, lockedBy?, lockedAt?, server? }`.
Branch on `code`, not on `error`.

| Status | `code` | Meaning |
|--------|--------|---------|
| 409 | `outdated` | The server has a newer version, given in `server`. `lockedBy` is set if someone else also holds the lock |
| 409 | `deleted` | The file is gone from the server. Upload the copy as a new file under another name, or `discard` with `keepAs` |
| 423 | `locked` | Someone else has the lock (`lockedBy`, `lockedAt`) |
| 423 | `not_checked_out` | The lock was released, and the server has not moved on. Call `checkout`, which keeps the copy, then check in |
| 403 | `forbidden` | No write access to the bucket. The copy stays, and can be discarded |
| 409 | `changed` | `discard` without `keepAs` or `force` on a changed copy or output, or the file changed during `resolve` |
| 409 | `exists` | `keepAs`, or the key given to `upload`, names an existing file |
| 409 | `busy` | Another window or app is working on this file; try again |
| 409 | `pending_output` | `checkout` of a key with a pending output; upload or discard it first |
| 400 | `bad_path` | `keepAs` is not usable |
| 404 | `no_copy` | Nothing checked out or pending here for that key |
| 409 | `missing` | The file is gone from the working folder. Discard it |
| 409 | `name_clash` | A copy of a key differing only in case is checked out |
| 502 | `unreachable` | The S3 server can't be reached; for `discard`, the lock could not be released |
| 500 | `io` | A local file could not be read or written |

A 400 or 401, and other errors relayed from the S3 server, may have no `code`.

```typescript
// Returned by upload and checkin
interface VersionInfo {
  key: string;
  latest: boolean;
  baseId: string | null;
  id: string | null;
  version: number;
  updatedBy: string | null;
  updatedAt: string | null;
  sha256: string | null;
  uploadSha256: string | null;
}

// "outdated" carries the version that "mine" would replace, or "theirs" would take
interface ServerVersion {
  hash: string;
  versionId: string | null;
  version: number;
  updatedBy: string | null;
  updatedAt: string | null;
  text: string | null;           // decoded worksheet, .csv, or .txt, without a byte order mark; null for other files
}
```

#### References from a working copy

A relative or id reference in a working copy (`#include`, `#read`, `<img src>`, `#ProjectPath`, and `#LibraryPath`) reads the bucket folder the copy came from, through the cache.
`{s3:}` paths read the server's version too, never a working copy.
The exception is a `#read` of something the same worksheet wrote.
A file that was put in the working folder by hand is read where it is.

---

## Usage Notes

1. **Line and column numbers are zero-based** — The first line is line 0, and the first character is column 0.

2. **Source file path** — Pass `sourceFilePath` when the client knows the full path of the source file. This is used to resolve relative `#include` and `#read` paths against the parent file's directory.

3. **Token positions** — For syntax highlighting, use `column` and `length` to determine the exact span of each token for colorization.

4. **Error ranges** — For the linter, use `column` and `endColumn` to underline or highlight the problematic code region.

5. **Incremental updates** — Re-send the whole document to `/highlight` as the user types, since tokens depend on state from earlier lines (macros, line continuations, `#html`/`#markdown` blocks), then periodically call `/lint` for full validation.

6. **PDF / DOCX generation** — Call `/convert` to obtain HTML and pass it to `/pdf`, or call `/docx` directly with Calcpad source. Check `/pdf/health` to verify the PDF service is available.

---

## Environment Variables

| Variable | Default | Description |
|----------|---------|-------------|
| `CALCPAD_PORT` | *(unset — OS-assigned port)* | Pins the server port. When set but empty of a value, falls back to `9420` |
| `CALCPAD_HOST` | `127.0.0.1` | Host part of the bind URL. Must resolve to loopback |
| `CALCPAD_ENABLE_HTTPS` | `false` | Serves `https` instead of `http`. Only applies on the `CALCPAD_PORT` path |
| `CALCPAD_API_TOKEN` | *(unset — unauthenticated)* | Per-launch token required in `X-Calcpad-Token` |
| `CALCPAD_DETACHED` | *(unset)* | `1` disables the stdin-EOF watchdog and the default port file, so the server outlives its parent |
| `CALCPAD_IGNORE_APPSETTINGS` | *(unset)* | `1` skips `appsettings*.json` and runs with built-in defaults. The desktop app sets this when the user ignores a malformed settings file |
| `CALCPAD_LOG_LEVEL` | `warning` | Startup verbosity: `error`, `warning`, `information` or `verbose`. Covers ASP.NET's own logs too. Change it at runtime via [POST /log-level](#get-log-level-post-log-level); both hosts pass the user's setting here so startup entries honour it as well |
| `CALCPAD_LOG_DIR` | *(executable-adjacent `logs/`)* | Where `CalcpadServer-{date}.log` is written. Hosts set this when the install directory is read-only |
| `CALCPAD_HANG_THRESHOLD_SECONDS` | `60` | Seconds without a completed request before the hang watchdog writes a report |
| `CALCPAD_HANG_DUMP` | *(unset)* | `1` also spawns `createdump` when a hang is detected |
| `CALCPAD_CONTENT_CACHE_SIZE_LIMIT` | `50000` | Flattened source lines budgeted across the resolved-content cache shared by lint/highlight/definitions |
| `CALCPAD_TRACE_CACHE_SIZE_LIMIT` | `20000` | Executed lines budgeted across stored run traces, kept per path and content; least recently used go first |
| `BROWSER_PATH` | *(auto-detect)* | Chromium-family executable for PDF export. Also `BrowserPath` in `appsettings.json` |
| `ALLOW_CHROMIUM_DOWNLOAD` | `false` | Lets the render path download Chromium on its own. Also `AllowChromiumDownload` in `appsettings.json` |

`ASPNETCORE_URLS` is ignored: the host always calls `UseUrls`, which overrides it. Use `--urls` on the command line.

**CLI flags:** `--urls <url>`, `--port-file <path>` (write the bound URL once Kestrel is listening), `--parent-pid <pid>` (self-exit when that process disappears), `--exit-on-stdin-close` / `--no-exit-on-stdin-close`.
