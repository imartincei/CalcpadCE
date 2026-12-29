# PyCalcpadConvert.py

import sys
import webbrowser
from pathlib import Path

from PyCalcpadWrapper import Parser, Settings

# Initialize the Settings and Parser classes
settings = Settings()
settings.Math.Decimals = 15
parser = Parser()
parser.Settings = settings

# Convert the CalcpadCE file given as an argument, or an example from the repository
if len(sys.argv) > 1:
    inputFile = Path(sys.argv[1]).resolve()
else:
    inputFile = Path(__file__).resolve().parents[4] / "Examples/Structural/Continuous Beam/Continuous Beam.cpd"
print("Convert CalcpadCE worksheets with Python + PyCalcpad.")
print(f"Input file: '{inputFile}'.")
ext = input("Enter the extension of the output file (docx, html, pdf): ").strip()

# Save the output to the current folder
outputFile = Path.cwd() / f"{inputFile.stem}.{ext}"
print(f"Converting to '{outputFile}'...")
if parser.Convert(str(inputFile), str(outputFile)):
    print("Done. Opening the output file...")
    webbrowser.open(outputFile.as_uri())
else:
    print(f"The '{ext}' format is not supported.")
