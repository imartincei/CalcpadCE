using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Xml.Serialization;
using Calcpad.Core;
using Calcpad.Server;
using Calcpad.Server.Services;

namespace Calcpad.Cli
{
    class Program
    {
        private static readonly string _currentCultureName = GetCurrentCultureName();
        private static readonly char _dirSeparator = Path.DirectorySeparatorChar;
        const string Prompt = " |> ";
        private static int _width;

        internal static readonly string AppPath = AppContext.BaseDirectory;
        struct Line
        {
            private static readonly char[] GreekLetters = ['α', 'β', 'χ', 'δ', 'ε', 'φ', 'γ', 'η', 'ι', 'ø', 'κ', 'λ', 'μ', 'ν', 'ο', 'π', 'θ', 'ρ', 'σ', 'τ', 'υ', 'ϑ', 'ω', 'ξ', 'ψ', 'ζ'];
            private readonly StringBuilder _sb = new(80);
            public string Input, Output;
            public Line(string Input)
            {
                this.Input = LatinToGreek(Input);
                Output = string.Empty;
            }

            private string LatinToGreek(string input)
            {
                char[] prefixes = { '`', '~' };
                var i = input.IndexOfAny(prefixes);
                if (i == -1)
                    return input;

                _sb.Clear();
                var n = 0;
                while (i >= 0)
                {
                    if (i > 0)
                        _sb.Append(input[n..i]);

                    n = i + 1;
                    _sb.Append(LatinToGreekChar(input[n]));
                    i = input.IndexOfAny(prefixes, n);
                    ++n;
                }
                if (n < input.Length)
                    _sb.Append(input[n..]);

                return _sb.ToString();
            }
            private static char LatinToGreekChar(char c) => c switch
            {
                >= 'a' and <= 'z' => GreekLetters[c - 'a'],
                'V' => '∡',
                'J' => 'Ø',
                >= 'A' and <= 'Z' => (char)(GreekLetters[c - 'A'] + 'Α' - 'α'),
                '@' => '°',
                '\'' => '′',
                '"' => '″',
                _ => c
            };
        }

        static void Main(string[] args)
        {
            try
            {
                Run(args);
            }
            catch (Exception ex)
            {
                Environment.ExitCode = 1;
                try
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine("\n" + Messages.Error + ": " + ex.Message);
                    Console.ResetColor();
                    if (!Console.IsInputRedirected)
                    {
                        Console.WriteLine(Messages.PressAnyKeyToContinue);
                        Console.ReadKey();
                    }
                }
                catch
                {
                }
            }
        }

        static void Run(string[] args)
        {
            CalcpadApiService.ConfigureInProcess();

            Thread.CurrentThread.CurrentUICulture = new CultureInfo(_currentCultureName);
            try
            {
                _width = Math.Min(Math.Min(Console.WindowWidth, Console.BufferWidth), 85);
            }
            catch
            {
                _width = 85;
            }
            Settings settings = GetSettings();
            if (TryConvertOnStartup(args, settings))
                return;

            MathParser mp = new(settings.Math);

            if (OperatingSystem.IsWindows())
            {
                Console.OutputEncoding = Encoding.Unicode;
                Console.InputEncoding = Encoding.Unicode;
            }
            else
            {
                Console.OutputEncoding = Encoding.UTF8;
                Console.InputEncoding = Encoding.UTF8;
            }

            //Console.WindowWidth = 85;
            List<Line> Lines = [];
            var Title = TryOpenOnStartup(args, Lines);
            Header(Title, settings.Math.Degrees);
            if (Title.Length > 0)
                Render(mp, Lines, true);

            while (true)
            {
                var LineNo = (Lines.Count + 1).ToString().PadLeft(3) + Prompt;
                Console.ForegroundColor = ConsoleColor.Green;
                Console.Write(LineNo);
                Console.ResetColor();
                var s = Console.ReadLine();
                if (s is null)
                {
                    Console.WriteLine();
                    return;
                }
                if (s.Length == 0)
                {
                    Header(Title, settings.Math.Degrees);
                    Render(mp, Lines, true);
                }
                else
                {
                    string sCaps = s.ToUpper().Trim();
                    switch (sCaps)
                    {
                        case "NEW":
                            Title = string.Empty;
                            mp = new(settings.Math);
                            Lines.Clear();
                            Header(Title, settings.Math.Degrees);
                            break;
                        case "OPEN":
                            Console.SetCursorPosition(0, Console.CursorTop - 1);
                            var t = Open(LineNo, Lines);
                            if (!string.IsNullOrEmpty(t))
                            {
                                Title = t;
                                mp = new(settings.Math);
                                Header(Title, settings.Math.Degrees);
                                Render(mp, Lines, true);
                            }
                            break;
                        case "SAVE":
                            Title = Save(Title, LineNo, Lines);
                            Header(Title, settings.Math.Degrees);
                            Render(mp, Lines, false);
                            break;
                        case "EXIT":
                            return;
                        case "CLS":
                        case "DEL":
                        case "RESET":
                            Header(Title, settings.Math.Degrees);
                            if (sCaps == "DEL" && Lines.Count > 0)
                                Lines.RemoveAt(Lines.Count - 1);

                            if (sCaps != "CLS")
                                Render(mp, Lines, sCaps == "RESET");

                            break;
                        case "LIST":
                            List(LineNo);
                            break;
                        case "DEG":
                        case "RAD":
                        case "GRA":
                            settings.Math.Degrees = sCaps == "DEG" ? 0 : sCaps == "RAD" ? 1 : 2;
                            mp.Degrees = settings.Math.Degrees;
                            SaveSettings(settings);
                            Header(Title, settings.Math.Degrees);
                            Render(mp, Lines, true);
                            break;
                        case "SETTINGS":
                        case "OPTIONS":
                            EditSettings(settings);
                            settings = GetSettings();
                            mp = new(settings.Math);
                            Header(Title, settings.Math.Degrees);
                            Render(mp, Lines, true);
                            break;
                        case "LICENSE":
                        case "HELP":
                            var fileName = $"{AppPath}doc{_dirSeparator}{sCaps}{AddCultureExt("TXT")}";
                            if (!File.Exists(fileName))
                                fileName = $"{AppPath}doc{_dirSeparator}{sCaps}.TXT";

                            RenderFile(fileName);
                            break;
                        default:
                            Console.SetCursorPosition(0, Console.CursorTop - 1);
                            Line L = new(s);
                            if (Calculate(mp, LineNo, ref L))
                                Lines.Add(L);

                            break;
                    }
                }
            }
        }

        internal static string AddCultureExt(string ext) => string.Equals(_currentCultureName, "en", StringComparison.Ordinal) ?
                $".{ext}" :
                $".{_currentCultureName}.{ext}";

        // Beside the executable in development, but an install directory may be read-only.
        private static string DefaultSettingsFilePath => Path.Combine(AppPath, "Settings.xml");

        // The desktop app's settings folder, unless the host (VS Code) sets its own.
        private static string GetSettingsFilePath()
        {
            var directory = Environment.GetEnvironmentVariable("CALCPAD_SETTINGS_DIR");
            if (string.IsNullOrEmpty(directory))
                directory = Path.Combine(Environment.GetFolderPath(OperatingSystem.IsWindows() ?
                    Environment.SpecialFolder.ApplicationData :
                    Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
                    "org.calcpad-ce.desktop", "settings");

            return Path.Combine(directory, "Settings.xml");
        }

        static Settings GetSettings()
        {
            var path = GetSettingsFilePath();
            if (!File.Exists(path))
                path = DefaultSettingsFilePath;

            try
            {
                using var fileStream = File.OpenRead(path);
                return (Settings)new XmlSerializer(typeof(Settings)).Deserialize(fileStream);
            }
            catch (Exception ex)
            {
                Settings settings = new();
                var key = WriteErrorAndWait(ex.Message, Messages.WouldYouLikeToRestoreThePreviousSettingsYN);
                if (key.Key == ConsoleKey.Y)
                    SaveSettings(settings);

                return settings;
            }
        }

        private static void EditSettings(Settings settings)
        {
            if (!File.Exists(GetSettingsFilePath()))
                SaveSettings(settings);

            if (!Execute(OperatingSystem.IsWindows() ? "notepad" : "nano", $"\"{GetSettingsFilePath()}\""))
            {
                Console.Write(Messages.Press_Any_Key_When_Ready);
                Console.ReadKey();
            }
        }

        internal static void SaveSettings(Settings settings)
        {
            try
            {
                var path = GetSettingsFilePath();
                Directory.CreateDirectory(Path.GetDirectoryName(path));

                XmlSerializer writer = new(settings.GetType());
                using FileStream file = File.Create(path);
                writer.Serialize(file, settings);
            }
            catch (Exception ex)
            {
                WriteError(ex.Message, true);
            }
        }

        static void RenderFile(string path)
        {
            try
            {
                Console.Write(File.ReadAllText(path));
            }
            catch (Exception e)
            {
                Console.WriteLine(e.Message);
            }
            Console.WriteLine();
        }

        static bool TryConvertOnStartup(string[] args, Settings settings)
        {
            if (args.All(string.IsNullOrWhiteSpace) || IsSavedProblem(args))
                return false;

            var isSilent = args.Contains("-s");
            // Force decimal separator to "." for body-only in CI build
            if (args.Contains("-b"))
            {
                CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
                Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            }

            try
            {
                var command = ExportCommand.Parse(args);
                DocumentExport.ExportFileAsync(command.Input, command.Output, settings, command.Variant, command.IsBodyOnly)
                    .GetAwaiter().GetResult();
                if (!isSilent && !command.IsBodyOnly)
                    Process.Start(new ProcessStartInfo(command.Output) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Environment.ExitCode = 1;
                if (isSilent)
                    WriteError(ex.Message, true);
                else
                    WriteErrorAndWait(ex.Message);
            }
            FileLogger.Flush();
            return true;
        }

        private static bool IsSavedProblem(string[] args) =>
            string.Join(' ', args).EndsWith(".cpc", StringComparison.OrdinalIgnoreCase);

        private static ConsoleKeyInfo WriteErrorAndWait(string message, string prompt = null)
        {
            WriteError(message, true);
            if (Console.IsInputRedirected)
                return default;

            prompt ??= Messages.PressAnyKeyToContinue;
            Console.WriteLine(prompt);
            return Console.ReadKey();
        }

        static string TryOpenOnStartup(string[] args, List<Line> Lines)
        {
            var fileName = string.Join(' ', args);
            if (!IsSavedProblem(args) || !File.Exists(fileName))
                return string.Empty;

            foreach (var line in File.ReadLines(fileName))
                Lines.Add(new Line(line));

            return Path.GetFileNameWithoutExtension(fileName);
        }

        static void Header(string Title, int drg)
        {
            try { Console.Clear(); } catch { }
            var ver = Assembly.GetExecutingAssembly()
                .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "";
            var plusIndex = ver.IndexOf('+');
            if (plusIndex >= 0) ver = ver[..plusIndex];
            Console.WriteLine(new string('—', _width));
            Console.WriteLine(string.Format(Messages.Welcome_To_Calcpad_Command_Line_Interpreter, ver));
            Console.WriteLine(" Copyright (c) 2026-2027 CalcpadCE Contributors");
            Console.WriteLine(" Copyright (c) 2014-2026 Nedelcho Ganchovski");
            Console.Write($"\r\n {Messages.Commands}: NEW OPEN SAVE LIST EXIT RESET CLS DEL ");
            switch (drg)
            {
                case 0:
                    Console.ForegroundColor = ConsoleColor.Green;
                    Console.Write("DEG ");
                    Console.ResetColor();
                    Console.Write("RAD ");
                    Console.Write("GRA ");
                    break;
                case 1:
                    Console.Write("DEG ");
                    Console.ForegroundColor = ConsoleColor.Green;
                    Console.Write("RAD ");
                    Console.ResetColor();
                    Console.Write("GRA ");
                    break;
                default:
                    Console.Write("DEG ");
                    Console.Write("RAD ");
                    Console.ForegroundColor = ConsoleColor.Green;
                    Console.Write("GRA ");
                    Console.ResetColor();
                    break;
            }
            Console.Write("SETTINGS LICENSE HELP\r\n");
            Console.WriteLine(new string('—', _width));
            if (Title.Length > 0)
                Console.WriteLine(" " + Title + ":\n");
            else
                Console.WriteLine($" {Messages.Enter_Math_Expressions_Or_Commands_Or_Type_HELP_For_Further_Instructions}:\n");
        }

        static bool Calculate(MathParser mp, string Prompt, ref Line L)
        {
            try
            {
                var Buffer = GetVariables(Prompt, L.Input);
                var Tokens = Buffer.Split('\'');
                L.Output = string.Empty;
                for (int i = 0; i < Tokens.Length; i++)
                {
                    if (i % 2 == 0)
                    {
                        if (Tokens[i].Length > 0)
                        {
                            var s = WorksheetReader.ReplaceCStyleOperators(Tokens[i].Replace(" ", ""));
                            mp.Parse(s);
                            mp.Calculate();
                            L.Output += mp.ToString().Trim() + ' ';
                        }
                    }
                    else
                        L.Output += Tokens[i].Trim() + ' ';
                }
                var Output = Prompt + L.Output.PadRight(_width - 8);
                Console.WriteLine(Output);
                mp.SaveAnswer();
                return true;
            }
            catch (Exception ex)
            {
                WriteError($"{Prompt + L.Input} {Messages.Error}: {ex.Message}", true);
                return false;
            }
        }

        static void Render(MathParser mp, List<Line> Lines, bool Reset)
        {
            if (Reset)
                mp.ClearCustomUnits();

            for (int i = 0; i < Lines.Count; i++)
            {
                var LineNo = (i + 1).ToString().PadLeft(3) + Prompt;
                if (Reset)
                {
                    Line L = Lines[i];
                    Calculate(mp, LineNo, ref L);
                    Lines[i] = L;
                }
                else
                    Console.WriteLine(LineNo + Lines[i].Output);

            }
        }

        static string GetVariables(string Prompt, string Input)
        {
            var i = 0;
            while (i >= 0)
            {
                i = Input.IndexOf('?');
                if (i >= 0)
                {
                    Console.Write(Prompt + Input[..i].Replace("\'", string.Empty));
                    var Variable = Console.ReadLine();
                    Input = Input[..i] + Variable + Input[(i + 1)..];
                    Console.SetCursorPosition(0, Console.CursorTop - 1);
                }
            }
            return Input;
        }

        static string Open(string Prompt, List<Line> Lines)
        {
            var FilePath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) + $"{_dirSeparator}cpc";
            if (!Directory.Exists(FilePath))
            {
                WriteError($"{Prompt}OPEN {Messages.There_Are_No_Saved_Problems}\r\n", false);
                return null;
            }
            Console.Write($"{Prompt}OPEN {Messages.Problem_Title} ");
            var Title = Console.ReadLine();
            var FileName = FilePath + _dirSeparator + Title + ".cpc";
            if (File.Exists(FileName))
            {
                Lines.Clear();
                using StreamReader sr = new(FileName);
                while (!sr.EndOfStream)
                    Lines.Add(new Line(sr.ReadLine()));

                return Title;
            }
            else
            {
                WriteError(Prompt + string.Format(Messages.Problem_0_Does_Not_Exist, Title), true);
                return null;
            }
        }

        static string Save(string Title, string Prompt, List<Line> Lines)
        {
            var FilePath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) + $"{_dirSeparator}cpc";
            if (!Directory.Exists(FilePath))
                Directory.CreateDirectory(FilePath);

            Console.SetCursorPosition(0, Console.CursorTop - 1);
            Prompt += "SAVE" + Messages.Problem_Title;
            if (Title.Length > 0)
                Prompt += $" ({Title}): ";
            else
                Prompt += ": ";
            Console.Write(Prompt);
            var NewTitle = Console.ReadLine();
            if (NewTitle.Length == 0)
                NewTitle = Title;

            if (NewTitle.Length > 0)
            {
                var FileName = FilePath + _dirSeparator + NewTitle + ".cpc";
                using StreamWriter sw = new(FileName);
                foreach (Line L in Lines)
                    sw.WriteLine(L.Input);
            }
            return NewTitle;
        }

        static void List(string Prompt)
        {
            string FilePath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) + $"{_dirSeparator}cpc";
            if (!Directory.Exists(FilePath))
            {
                WriteError(Prompt + Messages.There_Are_No_Saved_Problems, true);
                return;
            }
            List<string> Lines = Directory.EnumerateFiles(FilePath).ToList();
            foreach (string s in Lines)
                Console.WriteLine(Path.GetFileNameWithoutExtension(s));

            Console.WriteLine();
        }

        private static void WriteError(string message, bool line)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            if (line)
                Console.WriteLine(message);
            else
                Console.Write(message);

            Console.ResetColor();
        }

        private static bool Execute(string fileName, string args = "")
        {
            var proc = new Process();
            var psi = new ProcessStartInfo
            {
                UseShellExecute = OperatingSystem.IsWindows(),
                FileName = fileName,
                Arguments = args
            };
            proc.StartInfo = psi;
            try
            {
                Console.WriteLine(Messages.Loading_The_Settings_File);
                var result = proc.Start();
                proc.WaitForExit();
                return result;
            }
            catch (Exception Ex)
            {
                WriteError(Ex.Message, true);
                return false;
            }
        }

        private static string GetCurrentCultureName()
        {
            var overrideName = Environment.GetEnvironmentVariable("CALCPAD_CULTURE");
            if (overrideName is "en" or "bg" or "zh")
                return overrideName;

            string lang = Thread.CurrentThread.CurrentCulture.TwoLetterISOLanguageName;
            if (lang is "en" or "bg" or "zh")
                return lang;
            return "en";
        }
    }
}
