using System;
using System.IO;

namespace CaeGlobals
{
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class PmxOrOnlyAttribute : Attribute { }

    public static class ProjectFile
    {
        public const string Standard = ".pmx";
        public const string Extension = ".pmxsh";
        public const string SaveError = "Use a .pmx or .pmxsh project file.";

        public static bool Matches(string path, string extension) =>
            string.Equals(Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase);

        public static bool IsProject(string path) => Matches(path, Extension) || Matches(path, Standard);

        public static string SavePath(string path, string extension = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            // CLI validation runs before the model and scripts determine the mode.
            if (!Path.HasExtension(path)) return extension == null ? path : Path.ChangeExtension(path, extension);
            if (!IsProject(path)) throw new CaeException(UiText.Get(SaveError));
            if (extension != null && !Matches(path, extension))
                throw new CaeException(UiText.Get("Required file extension") + ": " + extension);
            return path;
        }
    }
}
