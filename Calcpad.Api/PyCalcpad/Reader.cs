using Calcpad.Core;
using System;
using System.Collections.Generic;
using System.IO;

namespace Calcpad
{
    internal static class Reader
    {
        internal static string Read(string fileName)
        {
            if (!Path.GetExtension(fileName).Equals(".cpdz", StringComparison.OrdinalIgnoreCase))
                return WorksheetReader.Read(File.ReadAllText(fileName));

            using var fs = File.OpenRead(fileName);
            return WorksheetReader.Read(Zip.Decompress(fs));
        }

        internal static string Include(string fileName, Queue<string> _) =>
            MacroParser.FilterIncludedContent(File.ReadAllText(fileName));
    }
}
