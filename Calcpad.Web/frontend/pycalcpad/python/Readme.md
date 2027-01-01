# How to use CalcpadCE with Python

You can access the CalcpadCE math engine from Python through the PyCalcpad.dll library.
PyCalcpadWrapper.py wraps it, so you can call all methods in Python.
CalcpadCE is a .NET application, so the wrapper uses the third-party library [Python.NET](https://pythonnet.github.io/) to connect the two.

## Prerequisites
1. Python: https://www.python.org/downloads/
2. The .NET 10 SDK, which includes the ASP.NET Core runtime that PyCalcpad needs: https://dotnet.microsoft.com/download
3. Python.NET: `pip install pythonnet`. The Eval and Run samples also need `pip install termcolor`.
4. For PDF export, a Chromium-based browser, such as Chrome, Edge, or Chromium.

## Building
PyCalcpad is not included in the CalcpadCE installers.
Build it from the root of the repository:

```shell
dotnet build Calcpad.Web/frontend/pycalcpad -c Release
```

The wrapper looks for PyCalcpad.dll in its own folder, and then in the build output.
To keep the library elsewhere, copy the whole build output folder there and set the `PYCALCPAD_DIR` environment variable to its path.

## Samples
| Script | Shows |
| ------ | ----- |
| PyCalcpadEval.py | A calculator that prints only the results |
| PyCalcpadRun.py | A calculator that prints the complete equations |
| PyCalcpadParse.py | Rendering CalcpadCE code to HTML |
| PyCalcpadConvert.py | Converting a CalcpadCE file to HTML, Word, or PDF. Takes an optional file path |

## Classes and methods
The available classes and methods you can use in PyCalcpad.dll and PyCalcpadWrapper.py are as follows:

```class Calculator:```  
&emsp;&emsp;```Calculator(mathSettings : MathSettings)``` - creates a new Calculator object with predefined math settings.  
&emsp;&emsp;```SetVariable(name : str, value  : float)``` - sets the value of a variable with the specified name.   
&emsp;&emsp;```Run(code : str)``` - calculates a single expression, specified in the 'code' string and returns the complete output containing the original expression, substituted variables and the result.  
&emsp;&emsp;```Eval(code : str)```- the same as above, but returns only the final result. It is also automatically saved to a variable named 'ans', which can be used in further calculations.  

```class Parser:```  
&emsp;&emsp;```Parser()``` - creates a new Parser object with the default settings.  
&emsp;&emsp;```Parse(code : str)``` - parses and calculates an entire CalcpadCE worksheet, contained in the 'code' string, and returns the report body as HTML, without the page styles. It does not expand macros and '#include'.  
&emsp;&emsp;```Convert(inputFileName : str, outputFileName : str, variant : ExportVariant = ExportVariant.Report)``` - parses and calculates a CalcpadCE worksheet, contained in file with path 'inputFileName' and saves the result to 'outputFileName'.  
&emsp;&emsp;Notes:  
&emsp;&emsp;&emsp;&emsp;1.'outputFileName' must be a file path/name with one of the following extensions: 'html', 'pdf', or 'docx'. The program will use the appropriate file format.  
&emsp;&emsp;&emsp;&emsp;2.Alternatively, you can specify only the output format by writing either 'html', 'pdf', or 'docx', without file name. Then, the program will use the input file name by replacing the extension, accordingly.  
&emsp;&emsp;&emsp;&emsp;3.Relative paths start from the current folder.  
&emsp;&emsp;&emsp;&emsp;4.'variant' selects what to export, as in the table below. `#write` and `#append` write their files, except for 'Unwrapped'.  
&emsp;&emsp;&emsp;&emsp;5.Returns 'False' if the output format is not supported, or not available for the variant. Other failures raise an exception. Errors inside the calculation appear in the report instead.  
&emsp;&emsp;```Settings :  Settings``` - Assigns a settings object of class 'Settings' as described below.  

```class Settings:```  
&emsp;&emsp;```Settings()``` - creates a new 'Settings' object. Default values are assigned to all fields as specified further.  
&emsp;&emsp;```Math : MathSettings``` = MathSettings() - reads/assigns the math settings field, which is an object of class 'MathSettings'.  
&emsp;&emsp;```Plot : PlotSettings``` = PlotSettings() - reads/assigns the plot settings field, which is an object of class 'PlotSettings'.  

```class MathSettings:```  
&emsp;&emsp;```MathSettings()``` - creates a new 'MathSettings' object. Default values are assigned to all fields as specified further.  
&emsp;&emsp;```Decimals : int``` = 2 - the number of digits after the decimal point (0-15).  
&emsp;&emsp;```Degrees : TrigUnits``` = TrigUnits.Deg - the default units trigonometric functions (0-2): 0=Degrees, 1=Radians, 2=Grades.  
&emsp;&emsp;```ReturnAngleUnits : bool``` = True - inverse trigonometric functions return results with the current angle units attached (False returns unitless numbers).  
&emsp;&emsp;```IsComplex : bool``` = False - 'True' enables calculations in complex numbers domain, and 'False' - in real numbers domain only.  
&emsp;&emsp;```Substitute : bool``` = True - switches variable substitution in the output on (True) and off (False).  
&emsp;&emsp;```FormatEquations : bool``` = True - specifies if the equations are formatted in professional or linear styles in the output.  
&emsp;&emsp;```ZeroSmallMatrixElements : bool``` = True - sets if small vector/matrix elements (&lt; 10^-14 times of the max. element magnitude) to be displayed as zeros.  
&emsp;&emsp;```MaxOutputCount : bool``` = 20 - sets the maximum number of elements in a vector or matrix rows/columns to be displayed in the output (5-100).  

```class PlotSettings:```  
&emsp;&emsp;```PlotSettings()``` - creates a new 'PlotSettings' object. Default values are assigned to all fields as specified further.  
&emsp;&emsp;```IsAdaptive : bool``` = True - enables adaptive plotting. It means that the nodes where the function is calculated are not spaced equally but in dependence of the curvature.  
&emsp;&emsp;```ScreenScaleFactor : float``` = 2.0 - sets the resolution of raster plots.  
&emsp;&emsp;```ImagePath : str``` = '' - the folder where plot images are saved. If empty, they are embedded in the output.  
&emsp;&emsp;```ImageUri : str``` = '' - the address of that folder, used in the image links.  
&emsp;&emsp;```VectorGraphics : bool``` = False - specifies whether the plots are generated as vector (SVG) images - 'True', or raster (PNG) - 'False'.  
&emsp;&emsp;```ColorScale : ColorScales``` = ColorScales.Rainbow - sets the current color scale of surface ($map) plots to one of the predefined scales (0-9).  
&emsp;&emsp;```SmoothScale : bool``` = False - if 'True', the scale colors fuse as a smooth gradient, otherwise - uniformly colored isobands are displayed.  
&emsp;&emsp;```Shadows : bool``` = True - specifies if surface plots are displayed with light reflection and shadows ('True') or flat ('False') by using the Blinn-Phong shading model.  
&emsp;&emsp;```LightDirection : LightDirections``` = LightDirections.NorthWest - sets the direction to the light source for the shading (0-7).  

The export variants are the same as in the apps and the command line:

| Variant | Contents | Formats |
| ------- | -------- | ------- |
| ExportVariant.Report | The report: `#pre` content is hidden and `#post` content is shown | HTML, Word, and PDF |
| ExportVariant.Preview | `#pre` and `#post` content are both shown | HTML, Word, and PDF |
| ExportVariant.Input | The input form for `#UI` values, with `#post` content hidden | HTML and PDF |
| ExportVariant.Unwrapped | The CalcpadCE code, with macros and `#include`s expanded | HTML and PDF |

For example, `parser.Convert("beam.cpd", "beam-preview.pdf", ExportVariant.Preview)`.

The following enum classes are available for easier input of some restricted values:
```
class TrigUnits(enum.Enum):
	Deg = 0
	Rad = 1
	Grad = 2
```

```
class ColorScales(enum.Enum):
	Transparent = 0
	Gray = 1
	Rainbow = 2
	Terrain = 3
	VioletToYellow = 4
	GreenToYellow = 5
	Blues = 6
	BlueToYellow = 7
	BlueToRed = 8
	PurpleToYellow = 9
```

```
class LightDirections(enum.Enum):
	North = 0
	NorthEast = 1
	East = 2
	SouthEast = 3
	South = 4
	SouthWest = 5
	West = 6
	NorthWest = 7
```

```
class ExportVariant(enum.Enum):
	Report = 0
	Preview = 1
	Input = 2
	Unwrapped = 3
```
