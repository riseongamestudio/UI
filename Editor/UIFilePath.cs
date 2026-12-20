using System;
using System.IO;

namespace RiseOn.UI.Editor {
    internal static class UIFilePath {
        internal static string ForIO(string path) {
            if (Path.DirectorySeparatorChar is not '\\' || string.IsNullOrEmpty(path)) return path;
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal)) return path;
            // Unity asset paths stay project relative. Unity's Windows Mono needs a verbatim path when opening a long physical path.
            const int MaxWindowsPath = 260;
            var fullPath = Path.GetFullPath(path);
            return fullPath.Length < MaxWindowsPath ? path
                : fullPath.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + fullPath[2..] : @"\\?\" + fullPath;
        }
    }
}