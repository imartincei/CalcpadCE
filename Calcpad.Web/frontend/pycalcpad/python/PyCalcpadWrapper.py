# PyCalcpadWrapper.py

import os
import sys

# Find PyCalcpad.dll: in PYCALCPAD_DIR, beside this file, or in the build output
_here = os.path.dirname(os.path.abspath(__file__))
_bin = os.path.join(os.path.dirname(_here), "bin")
_folders = [os.environ["PYCALCPAD_DIR"]] if os.environ.get("PYCALCPAD_DIR") else [
    _here,
    os.path.join(_bin, "Release", "net10.0"),
    os.path.join(_bin, "Debug", "net10.0"),
]
programPath = next((f for f in _folders if os.path.isfile(os.path.join(f, "PyCalcpad.dll"))), None)
if programPath is None:
    raise FileNotFoundError("PyCalcpad.dll was not found in: " + ", ".join(_folders))

# Load .NET core from Python.NET, with the frameworks PyCalcpad needs
from pythonnet import load
load("coreclr", runtime_config=os.path.join(programPath, "PyCalcpad.runtimeconfig.json"))
import clr

# Load PyCalcpad
sys.path.append(programPath)
clr.AddReference(os.path.join(programPath, "Calcpad.Core.dll"))
clr.AddReference(os.path.join(programPath, "Calcpad.Server.dll"))
clr.AddReference(os.path.join(programPath, "PyCalcpad.dll"))

# Import the specific classes from the PyCalcpad namespace
from System import Type, Activator, Enum

# Get the types from the assembly
SettingsType = Type.GetType("Calcpad.Core.Settings, Calcpad.Core")
MathSettingsType = Type.GetType("Calcpad.Core.MathSettings, Calcpad.Core")
PlotSettingsType = Type.GetType("Calcpad.Core.PlotSettings, Calcpad.Core")
ColorScalesType = Type.GetType("Calcpad.Core.PlotSettings+ColorScales, Calcpad.Core")
LightDirectionsType = Type.GetType("Calcpad.Core.PlotSettings+LightDirections, Calcpad.Core")
ExportVariantType = Type.GetType("Calcpad.Server.Services.ExportVariant, Calcpad.Server")
CalculatorType = Type.GetType("PyCalcpad.Calculator, PyCalcpad")
ParserType = Type.GetType("PyCalcpad.Parser, PyCalcpad")

import enum
class TrigUnits(enum.Enum):
    Deg = 0
    Rad = 1
    Grad = 2

class LightDirections(enum.Enum):
    North = 0
    NorthEast = 1
    East = 2
    SouthEast = 3
    South = 4
    SouthWest = 5
    West = 6
    NorthWest = 7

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

class ExportVariant(enum.Enum):
    Report = 0
    Preview = 1
    Input = 2
    Unwrapped = 3

# Define Python classes that wrap the .NET types
class MathSettings:
    def __init__(self, instance=None):
        self._instance = instance or Activator.CreateInstance(MathSettingsType)

    @property
    def Decimals(self):
        return self._instance.Decimals

    @Decimals.setter
    def Decimals(self, value : int):
        self._instance.Decimals = value

    @property
    def Degrees(self):
        return self._instance.Degrees

    @Degrees.setter
    def Degrees(self, value : TrigUnits):
        self._instance.Degrees = value.value

    @property
    def ReturnAngleUnits(self):
        return self._instance.ReturnAngleUnits

    @ReturnAngleUnits.setter
    def ReturnAngleUnits(self, value : bool):
        self._instance.ReturnAngleUnits = value

    @property
    def IsComplex(self):
        return self._instance.IsComplex

    @IsComplex.setter
    def IsComplex(self, value : bool):
        self._instance.IsComplex = value

    @property
    def Substitute(self):
        return self._instance.Substitute

    @Substitute.setter
    def Substitute(self, value : bool):
        self._instance.Substitute = value

    @property
    def FormatEquations(self):
        return self._instance.FormatEquations

    @FormatEquations.setter
    def FormatEquations(self, value : bool):
        self._instance.FormatEquations = value

    @property
    def ZeroSmallMatrixElements(self):
        return self._instance.ZeroSmallMatrixElements

    @ZeroSmallMatrixElements.setter
    def ZeroSmallMatrixElements(self, value : bool):
        self._instance.ZeroSmallMatrixElements = value

    @property
    def MaxOutputCount(self):
        return self._instance.MaxOutputCount

    @MaxOutputCount.setter
    def MaxOutputCount(self, value : int):
        self._instance.MaxOutputCount = value

class PlotSettings:
    def __init__(self, instance=None):
        self._instance = instance or Activator.CreateInstance(PlotSettingsType)

    @property
    def IsAdaptive(self):
        return self._instance.IsAdaptive

    @IsAdaptive.setter
    def IsAdaptive(self, value: bool):
        self._instance.IsAdaptive = value

    @property
    def ScreenScaleFactor(self):
        return self._instance.ScreenScaleFactor

    @ScreenScaleFactor.setter
    def ScreenScaleFactor(self, value : float):
        self._instance.ScreenScaleFactor = value

    @property
    def ImagePath(self):
        return self._instance.ImagePath

    @ImagePath.setter
    def ImagePath(self, value : str):
        self._instance.ImagePath = value

    @property
    def ImageUri(self):
        return self._instance.ImageUri

    @ImageUri.setter
    def ImageUri(self, value : str):
        self._instance.ImageUri = value

    @property
    def VectorGraphics(self):
        return self._instance.VectorGraphics

    @VectorGraphics.setter
    def VectorGraphics(self, value : bool):
        self._instance.VectorGraphics = value

    @property
    def ColorScale(self):
        return int(self._instance.ColorScale)

    @ColorScale.setter
    def ColorScale(self, value : ColorScales):
        self._instance.ColorScale = Enum.ToObject(ColorScalesType, value.value)

    @property
    def SmoothScale(self):
        return self._instance.SmoothScale

    @SmoothScale.setter
    def SmoothScale(self, value : bool):
        self._instance.SmoothScale = value

    @property
    def Shadows(self):
        return self._instance.Shadows

    @Shadows.setter
    def Shadows(self, value : bool):
        self._instance.Shadows = value

    @property
    def LightDirection(self):
        return self._instance.LightDirection

    @LightDirection.setter
    def LightDirection(self, value: LightDirections):
        self._instance.LightDirection = Enum.ToObject(LightDirectionsType, value.value)

class Settings:
    def __init__(self, instance=None):
        self._instance = instance or Activator.CreateInstance(SettingsType)

    @property
    def Math(self):
        return MathSettings(self._instance.Math)

    @Math.setter
    def Math(self, value : MathSettings):
        self._instance.Math = value._instance

    @property
    def Plot(self):
        return PlotSettings(self._instance.Plot)

    @Plot.setter
    def Plot(self, value : PlotSettings):
        self._instance.Plot = value._instance

class Calculator:
    def __init__(self, mathSettings : MathSettings):
        self._instance = Activator.CreateInstance(CalculatorType, mathSettings._instance)

    def SetVariable(self, name : str, value : float):
        self._instance.SetVariable(name, value)

    def Run(self, code : str):
        return self._instance.Run(code)

    def Eval(self, code : str):
        return self._instance.Eval(code)

class Parser:
    def __init__(self):
        self._instance = Activator.CreateInstance(ParserType)

    def Parse(self, code : str):
        return self._instance.Parse(code)

    def Convert(self, inputFileName : str, outputFileName : str, variant : ExportVariant = ExportVariant.Report):
        return self._instance.Convert(inputFileName, outputFileName, Enum.ToObject(ExportVariantType, variant.value))

    @property
    def Settings(self):
        return Settings(self._instance.Settings)

    @Settings.setter
    def Settings(self, value : Settings):
        self._instance.Settings = value._instance
