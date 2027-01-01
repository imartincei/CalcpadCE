# PyCalcpad API Surface Reference

Everything below is the actual surface of `Calcpad.Web/frontend/pycalcpad`. The namespace is `PyCalcpad`.

## Calculator Class

Expression-level evaluation. Wraps `Calcpad.Core.MathParser` directly.

```csharp
public class Calculator
{
    public Calculator(MathSettings settings);          // no parameterless ctor

    public string Eval(string code);                   // parse + calculate, returns ResultAsString
    public string Run(string code);                    // parse + calculate, returns parser.ToString()
    public void SetVariable(string name, double value);
}
```

`Eval` also assigns the result to the variable `ans`, so the next call can chain off it. There is no `GetVariable` and no `Clear` — a fresh `Calculator` is the way to reset state.

## Parser Class

Document-level parsing and file conversion. `Parse` wraps `Calcpad.Core.ExpressionParser` alone, without macros or `#include`. `Convert` runs the full Calcpad.Server export.

```csharp
public class Parser
{
    public Settings Settings = new();                  // public field, not a property

    public string Parse(string code);                  // returns HtmlResult
    public bool Convert(string inputFileName, string outputFileName, ExportVariant variant = ExportVariant.Report);
}
```

`Convert` chooses its output by extension. `outputFileName` may be a path, empty (defaults to `.html` beside the input), or just `"html"` / `"htm"` / `"docx"` / `"pdf"` to mean "same name, this extension". Anything else returns `false`. Relative paths start from the current directory. The export switches it to the input file's folder while it runs, then restores it. `variant` is `Calcpad.Server.Services.ExportVariant`, shared with the CLI: `Report` hides `#pre` and shows `#post`, `Preview` shows both, `Input` is the input form, and `Unwrapped` is the expanded code. Word supports only the first two, and returns `false` for the others. PDF needs a Chromium-based browser.

## Settings Classes

`Settings`, `MathSettings`, and `PlotSettings` are the `Calcpad.Core` classes, in `Calcpad.Core/Settings.cs`. PyCalcpad has no copies of its own.

A worksheet can change the settings it runs with (`#round`, `#settings`, and plot variables), so `Calculator` and `Parser` pass Core a `Clone()`. Changing `MathSettings` after creating a `Calculator` has no effect on it.

`Degrees` is an `int`: 0 = degrees, 1 = radians, 2 = grades. The `TrigUnits` enum exists only in the Python wrapper.

`Decimals` and `MaxOutputCount` clamp in their setters rather than throwing — an out-of-range value is silently pinned to the nearest bound.

`Shadows` is not a plain auto-property: its getter returns false for the `Gray` scale even when set true, and true for `None` regardless. Read it back rather than assuming what you wrote.

## Shared Export Code

`Parser.Convert` and the CLI both call these in `Calcpad.Web/backend/Services`:

- **`DocumentExport.ExportFileAsync`** — reads the worksheet, renders it, and writes HTML, Word, or PDF.
- **`CalcpadApiService.ConfigureInProcess`** — sends logs to the user's data folder and keeps them off stdout.

`Parser.Convert` first sets `AppContext.BaseDirectory`, which Python.NET leaves empty.

## Python Wrapper

`python/PyCalcpadWrapper.py` wraps the C# classes, including the settings from Core. It must load CoreCLR with `PyCalcpad.runtimeconfig.json`, since the default runtime has no ASP.NET Core framework. The project builds for the current platform, so the native SkiaSharp library lands beside the DLL, where Python.NET can find it.

## Usage Examples

### Expression evaluation
```csharp
var calc = new Calculator(new MathSettings { Decimals = 4 });
var result = calc.Eval("2 + 2");            // "4"

calc.SetVariable("x", 5);
calc.SetVariable("y", 3);
result = calc.Eval("x^2 + y^2");            // "34"
result = calc.Eval("ans/2");                // chains off the previous result
```

### Rendering a document
```csharp
var parser = new Parser
{
    Settings = new Settings
    {
        Math = new MathSettings { Decimals = 4, Degrees = 1 }
    }
};

string html = parser.Parse("a = 5m\nb = 3m\narea = a*b");
```

### Converting a file
```csharp
var parser = new Parser { Settings = new Settings() };

parser.Convert("calcs/beam.cpd", "pdf");             // → calcs/beam.pdf
parser.Convert("calcs/beam.cpd", "");                // → calcs/beam.html
parser.Convert("calcs/beam.cpd", "out/report.docx"); // explicit path
parser.Convert("calcs/beam.cpd", "pdf", ExportVariant.Preview);
```

## Error Handling

There is no `CalculationException`. Calculation errors are **rendered into the output**, not thrown: `ExpressionParser` writes them into `HtmlResult` as `<span class="err">` spans, and `MathParser` errors surface in the result string. To detect failure, inspect the returned HTML — the same convention the web backend and every editor use.

`Parser.Convert` returns `false` only for an unrecognized output extension, or one the variant does not support. Missing files, browser, and IO errors propagate as ordinary .NET exceptions.

## Integration with Core

`Calculator` wraps `MathParser` and `Parser.Parse` wraps `ExpressionParser`. A new Core setting is available to C# callers at once, but needs a property in `PyCalcpadWrapper.py` to reach Python.

`Parser.Convert` runs `WorksheetReader.Read` → `CalcpadService.Convert` (macros, includes, and expressions) → the HTML, Word, or PDF writer, all inside `DocumentExport.ExportFileAsync`.
