using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace HexTools.Core
{
    /// <summary>A kind of file with the differences between two versions of a ROM.</summary>
    public interface IPatchFormat
    {
        string Name { get; }

        /// <summary>With the dot, such as ".ips".</summary>
        string Extension { get; }

        /// <summary>Describes how to get from one version to the other.</summary>
        /// <exception cref="InvalidOperationException">The format cannot describe this.</exception>
        byte[] Create(byte[] original, byte[] changed);

        /// <summary>Returns the changed version. The original stays as it is.</summary>
        /// <exception cref="InvalidDataException">The patch is damaged, or in another format.</exception>
        byte[] Apply(byte[] original, byte[] patch);
    }

    /// <summary>The patch formats which can be read and written.</summary>
    public static class PatchFormats
    {
        public static IReadOnlyList<IPatchFormat> All { get; } = new IPatchFormat[] { new IpsPatch() };

        /// <summary>The format of a file by its extension, or null when it is not a patch.</summary>
        public static IPatchFormat Find(string path) =>
            string.IsNullOrEmpty(path) ? null : All.FirstOrDefault(f => path.EndsWith(f.Extension, StringComparison.OrdinalIgnoreCase));

        /// <summary>For the dialogs which open and save files.</summary>
        public static string Filter => string.Join("|", All.Select(f => $"{f.Name} patches|*{f.Extension}"));
    }
}
