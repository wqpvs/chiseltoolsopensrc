using System;
using System.IO;
using System.Linq;

namespace chisel.src
{
    // separate filesystem state from the client dialog.
    internal class PortfolioDirectory
    {
        public string RootPath { get; }
        public string CurrentPath { get; private set; }
        public bool IncludeSubfolders { get; set; }
        public string RelativePath => Path.GetRelativePath(RootPath, CurrentPath);

        public PortfolioDirectory(string rootPath)
        {
            RootPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
            CurrentPath = RootPath;
        }

        public void Refresh()
        {
            if (!Directory.Exists(CurrentPath)) { CurrentPath = RootPath; }
        }

        public string[] GetSubfolders()
        {
            Refresh();
            return Directory.GetDirectories(CurrentPath, "*", Options(false))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();
        }

        public string[] GetFiles(string pattern)
        {
            Refresh();
            // search pattern must never change the directory being searched.
            pattern = (pattern ?? "").Replace("\\", "").Replace("/", "");
            if (pattern.Length == 0) { pattern = "*"; }
            return Directory.GetFiles(CurrentPath, pattern, Options(IncludeSubfolders))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();
        }

        public void OpenSubfolder(string path)
        {
            if (GetSubfolders().Contains(path)) { CurrentPath = path; }
        }

        public void GoUp()
        {
            Refresh();
            if (RelativePath != ".") { CurrentPath = Path.GetDirectoryName(CurrentPath); }
        }

        public void GoToRoot()
        {
            CurrentPath = RootPath;
        }

        public string GetSaveFilename(string filename)
        {
            Refresh();
            if (string.IsNullOrWhiteSpace(filename)) { throw new ArgumentException("A filename is required."); }
            filename = filename.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(filename) || Path.EndsInDirectorySeparator(filename))
            {
                throw new ArgumentException("Use a relative filename inside the portfolio.");
            }

            string[] parts = filename.Split(Path.DirectorySeparatorChar);
            if (parts.Last() == "." || parts.Last() == "..")
            {
                throw new ArgumentException("The path must name a file.");
            }
            foreach (string part in parts)
            {
                if (part == "." || part == ".." || part.Length == 0) { continue; }
                if (part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    (OperatingSystem.IsWindows() && (part.EndsWith(".") || part.EndsWith(" "))))
                {
                    throw new ArgumentException("The filename contains invalid characters.");
                }
            }

            string path = Path.GetFullPath(Path.Combine(CurrentPath, filename));
            StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            string rootPrefix = Path.EndsInDirectorySeparator(RootPath) ? RootPath : RootPath + Path.DirectorySeparatorChar;
            if (!path.StartsWith(rootPrefix, comparison))
            {
                throw new ArgumentException("The save path must stay inside the portfolio.");
            }

            for (string entry = path; !string.Equals(entry, RootPath, comparison); entry = Path.GetDirectoryName(entry))
            {
                try
                {
                    if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0)
                    {
                        throw new ArgumentException("Saving through symbolic links is not supported.");
                    }
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
            return Path.GetRelativePath(RootPath, path);
        }

        public void SaveFile(string filename, Action<TextWriter> write)
        {
            string path = Path.Combine(RootPath, GetSaveFilename(filename));
            // validate path befor creating directory or opening file
            if (Directory.Exists(path)) { throw new IOException("The filename is already a folder."); }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var writer = new StreamWriter(path, false))
            {
                write(writer);
            }
        }

        private static EnumerationOptions Options(bool recursive)
        {
            return new EnumerationOptions
            {
                RecurseSubdirectories = recursive,
                IgnoreInaccessible = true,
                // ignore symlinks outside the portfolio or into loops
                AttributesToSkip = FileAttributes.ReparsePoint,
                MatchType = MatchType.Win32
            };
        }
    }
}
