# PyCalcpadParse.py

import webbrowser
from pathlib import Path

from PyCalcpadWrapper import Parser, Settings, programPath

# Initialize the Settings and Parser classes
settings = Settings()
settings.Math.Decimals = 4
parser = Parser()
parser.Settings = settings

print("Parsing CalcpadCE worksheets with Python + PyCalcpad.")
code = """"Rectangular beam section
'Width -'b = 300mm
'Height -'h = 500mm
'Second moment of area -'I = b*h^3/12|cm^4
"""

# Parse and get the output Html code
print("Parsing and getting the output Html code...")
htmlOutput = parser.Parse(code)

# Apply the CalcpadCE Html template
template = Path(programPath, "template.html").read_text(encoding="utf-8")
htmlOutput = template.replace("{{CONTENT}}", htmlOutput)

# Save the output to an Html file in the current folder
outputFile = Path.cwd() / "PyCalcpadParse.html"
print(f"Saving the output to '{outputFile}'...")
outputFile.write_text(htmlOutput, encoding="utf-8")

print("Done. Opening the output file...")
webbrowser.open(outputFile.as_uri())
