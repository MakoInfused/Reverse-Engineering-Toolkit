using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HexTools.Core
{
    /// <summary>
    /// A project file: which ROM is changed, the patch with the changes, and the emulator to try them. The ROM itself is never written.
    /// The file is JSON and the same for every editor, which only chooses the extension.
    /// Paths are complete, or start at the folder of the project file.
    /// </summary>
    [JsonObject(MemberSerialization.OptIn)]
    public sealed class RomProject
    {
        public const int CurrentVersion = 1;

        [JsonProperty(Order = 0)] public int Version { get; private set; } = CurrentVersion;
        [JsonProperty(Order = 1)] public string BaseRom { get; set; }

        /// <summary>The checksum of the ROM for which the patch was made. Without it, every ROM is taken.</summary>
        [JsonProperty(Order = 2)] public string BaseRomCrc32 { get; set; }
        [JsonProperty(Order = 3)] public string Patch { get; set; }
        [JsonProperty(Order = 4)] public string Emulator { get; set; }

        /// <summary>See <see cref="Core.Emulator.RomPlaceholder"/>.</summary>
        [JsonProperty(Order = 5)] public string EmulatorArguments { get; set; } = Core.Emulator.DefaultArguments;

        /// <summary>What other programs have added to the file. It is kept.</summary>
        [JsonExtensionData] private IDictionary<string, JToken> _others = new Dictionary<string, JToken>();

        /// <summary>Where the project file is.</summary>
        public string Path { get; set; }

        public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
        public string BaseRomPath => Resolve(BaseRom);
        public string PatchPath => Resolve(Patch);
        public string EmulatorPath => Resolve(Emulator);

        /// <summary>The ROM without the changes, as it was when the project was opened.</summary>
        public byte[] BaseData { get; private set; }

        public RomProject Clone()
        {
            var copy = (RomProject)MemberwiseClone();
            copy._others = new Dictionary<string, JToken>(_others);
            return copy;
        }

        #region File

        public static RomProject Load(string path)
        {
            try
            {
                var project = JsonConvert.DeserializeObject<RomProject>(File.ReadAllText(path)) ?? throw new InvalidDataException("The project file is empty.");
                if (project.Version > CurrentVersion) throw new InvalidDataException("The project file is from a newer version of the program.");
                project.Path = System.IO.Path.GetFullPath(path);
                return project;
            }
            catch (JsonException ex) { throw new InvalidDataException("The file is not a project file. " + ex.Message, ex); }
        }

        public void Save()
        {
            Version = CurrentVersion;
            SafeFile.Write(Path, new UTF8Encoding(false).GetBytes(JsonConvert.SerializeObject(this, Formatting.Indented)));
        }

        #endregion

        #region Paths

        /// <summary>The complete path of something in the project file, or null when it is empty.</summary>
        public string Resolve(string stored) => Resolve(Path == null ? null : System.IO.Path.GetDirectoryName(Path), stored);

        public static string Resolve(string folder, string stored)
        {
            if (string.IsNullOrWhiteSpace(stored)) return null;
            stored = stored.Trim().Trim('"');
            return System.IO.Path.GetFullPath(folder == null ? stored : System.IO.Path.Combine(folder, stored));
        }

        /// <summary>The way from a folder to a file. Files on another drive keep their complete path.</summary>
        public static string ToRelative(string folder, string path)
        {
            char separator = System.IO.Path.DirectorySeparatorChar;
            string[] Split(string p) => System.IO.Path.GetFullPath(p).TrimEnd(separator, System.IO.Path.AltDirectorySeparatorChar).Split(separator, System.IO.Path.AltDirectorySeparatorChar);
            if (!string.Equals(System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(folder)), System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(path)), StringComparison.OrdinalIgnoreCase)) return path;
            string[] from = Split(folder), to = Split(path);
            int same = 0;
            while (same < from.Length && same < to.Length - 1 && string.Equals(from[same], to[same], StringComparison.OrdinalIgnoreCase)) same++;
            return string.Join(separator.ToString(), Enumerable.Repeat("..", from.Length - same).Concat(to.Skip(same)));
        }

        /// <summary>True for a file in this folder or in one below.</summary>
        public static bool IsInside(string folder, string path) =>
            System.IO.Path.GetFullPath(path).StartsWith(System.IO.Path.GetFullPath(folder).TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        #endregion

        #region ROM

        private IPatchFormat Format => PatchFormats.Find(Patch) ?? throw new InvalidDataException(string.IsNullOrWhiteSpace(Patch)
            ? "The project has no patch." : $"“{System.IO.Path.GetFileName(Patch)}” is not a patch. These can be used: {string.Join(", ", PatchFormats.All.Select(f => f.Extension))}");

        public static string Checksum(byte[] data) => Crc32.Compute(data).ToString("X8");

        /// <summary>True when the ROM is not the one for which the patch was made.</summary>
        public bool IsOtherRom => BaseData != null && !string.IsNullOrWhiteSpace(BaseRomCrc32) && !string.Equals(BaseRomCrc32.Trim(), Checksum(BaseData), StringComparison.OrdinalIgnoreCase);

        /// <summary>Reads the original ROM.</summary>
        public void LoadBase()
        {
            string path = BaseRomPath ?? throw new InvalidDataException("The project has no base ROM.");
            if (!File.Exists(path)) throw new FileNotFoundException("The base ROM was not found: " + path, path);
            BaseData = File.ReadAllBytes(path);
        }

        /// <summary>The ROM with the changes of the patch. Without a patch file, it is the original one.</summary>
        public byte[] Build()
        {
            var format = Format;
            if (BaseData == null) LoadBase();
            return File.Exists(PatchPath) ? format.Apply(BaseData, File.ReadAllBytes(PatchPath)) : (byte[])BaseData.Clone();
        }

        /// <summary>Returns the patch for a changed ROM. It was tried, so it really leads to this one.</summary>
        public byte[] CreatePatch(byte[] changed)
        {
            var format = Format;
            if (BaseData == null) LoadBase();
            var patch = format.Create(BaseData, changed);
            if (!format.Apply(BaseData, patch).SequenceEqual(changed)) throw new InvalidOperationException("The patch does not lead to the same ROM, so it was not saved.");
            return patch;
        }

        #endregion
    }
}
