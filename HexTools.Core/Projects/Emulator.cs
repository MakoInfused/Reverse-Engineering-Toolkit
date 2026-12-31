using System.Diagnostics;
using System.IO;

namespace HexTools.Core
{
    /// <summary>Starts a ROM in an emulator.</summary>
    public static class Emulator
    {
        /// <summary>Stands for the path of the ROM in the arguments. Quotes are added when they are missing, and so is the whole path.</summary>
        public const string RomPlaceholder = "{rom}";

        /// <summary>Most emulators, such as Snes9x, start the game when they only get its path.</summary>
        public const string DefaultArguments = "\"" + RomPlaceholder + "\"";

        public static string CreateArguments(string arguments, string rom)
        {
            arguments = (arguments ?? "").Trim();
            if (arguments.IndexOf(RomPlaceholder, System.StringComparison.OrdinalIgnoreCase) < 0) arguments = (arguments + " " + DefaultArguments).Trim();
            int at = 0;
            while ((at = arguments.IndexOf(RomPlaceholder, at, System.StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                string before = arguments.Substring(0, at), after = arguments.Substring(at + RomPlaceholder.Length);
                string path = before.EndsWith("\"") && after.StartsWith("\"") ? rom : "\"" + rom + "\"";
                arguments = before + path + after;
                at += path.Length;
            }
            return arguments;
        }

        public static ProcessStartInfo CreateStart(string program, string arguments, string rom) => new ProcessStartInfo
        {
            FileName = program,
            Arguments = CreateArguments(arguments, rom),
            // Many emulators look for their settings there.
            WorkingDirectory = Path.GetDirectoryName(program) ?? "",
            UseShellExecute = false
        };
    }
}
