using System;
using System.IO;

namespace HexTools.Core.Audio
{
    /// <summary>Loads and saves sound files. The ending of the name selects the format.</summary>
    public static class AudioFile
    {
        /// <summary>The filter for a window which selects files to open.</summary>
        public const string OpenFilter = "Sound files|*.wav;*.ogg|WAV files|*.wav|OGG files|*.ogg";

        /// <summary>The filter for a window which selects where to save.</summary>
        public const string SaveFilter = "WAV file|*.wav|OGG file|*.ogg";

        public static AudioClip Load(string path)
        {
            using (var stream = File.OpenRead(path))
            {
                // The content decides, because files are often renamed.
                var first = stream.ReadByte();
                stream.Position = 0;
                return first == 'O' ? OggFile.Read(stream) : WaveFile.Read(stream);
            }
        }

        public static void Save(string path, AudioClip clip)
        {
            using (var stream = File.Create(path))
            {
                if (string.Equals(Path.GetExtension(path), ".ogg", StringComparison.OrdinalIgnoreCase)) OggFile.Write(stream, clip);
                else WaveFile.Write(stream, clip);
            }
        }
    }
}
