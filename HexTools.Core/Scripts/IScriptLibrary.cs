using System;
using System.Collections.Generic;

namespace HexTools.Core
{
    /// <summary>The scripts of a game, whatever they are stored as. This is all that a control for editing them needs to know.</summary>
    public interface IScriptLibrary
    {
        /// <summary>The commands which can be used.</summary>
        ScriptFormat Format { get; }

        /// <summary>The scripts as they are in the ROM now, or null.</summary>
        ScriptProgram Program { get; }

        /// <summary>Changes the scripts as one undo step. When something is wrong with the result, the ROM stays as it is.</summary>
        /// <exception cref="InvalidOperationException">The change is not possible. The message says why.</exception>
        void Edit(IChangeSource source, Action<ScriptProgram> edit);

        /// <summary>True when the scripts are bytes of commands which can also be edited like that.</summary>
        bool HasBytes { get; }

        /// <summary>True when commands can get names which are kept in the ROM.</summary>
        bool CanName { get; }

        /// <summary>False when only values can be changed in this script, for example because it is a part of the program.</summary>
        bool CanChange(ScriptHome home);

        /// <summary>The names of the scripts which change together with this one when a value of the command is changed, besides those who run the same script. Empty for none.</summary>
        IReadOnlyList<string> FindSharers(ScriptLine line);

        /// <summary>For the last column of the list: the bytes of the command, or something else about it.</summary>
        string DescribeShort(ScriptLine line);

        /// <summary>The same for the details of the command. The second string is a remark.</summary>
        Tuple<string, string> DescribeLine(ScriptLine line);

        /// <summary>Where the script is.</summary>
        string DescribePlace(ScriptHome home);
        string DescribeSpace(ScriptHome home);
    }
}
