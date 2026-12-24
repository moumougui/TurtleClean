using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace GeekPlus
{
    public static class DiskSizeCalculator
    {
        private const int FILE_ATTRIBUTE_DIRECTORY = 0x10;
        private const int FILE_ATTRIBUTE_REPARSE_POINT = 0x400;
        private const int FIND_FIRST_EX_LARGE_FETCH = 2;
        private static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        private enum FINDEX_INFO_LEVELS
        {
            FindExInfoStandard = 0,
            FindExInfoBasic = 1
        }

        private enum FINDEX_SEARCH_OPS
        {
            FindExSearchNameMatch = 0
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WIN32_FIND_DATAW
        {
            public uint dwFileAttributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftCreationTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftLastAccessTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME ftLastWriteTime;
            public uint nFileSizeHigh;
            public uint nFileSizeLow;
            public uint dwReserved0;
            public uint dwReserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string cFileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
            public string cAlternateFileName;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindFirstFileExW(
            string lpFileName,
            FINDEX_INFO_LEVELS fInfoLevelId,
            out WIN32_FIND_DATAW lpFindFileData,
            FINDEX_SEARCH_OPS fSearchOp,
            IntPtr lpSearchFilter,
            int dwAdditionalFlags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool FindNextFileW(IntPtr hFindFile, out WIN32_FIND_DATAW lpFindFileData);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FindClose(IntPtr hFindFile);

        public static void CalculateAppSize(InstalledApp app, CancellationToken token)
        {
            if (app == null) return;
            app.SizeCalculating = true;
            long totalBytes = 0;
            int totalFiles = 0;

            try
            {
                for (int i = 0; i < app.RelatedPaths.Count; i++)
                {
                    if (token.IsCancellationRequested) return;
                    PathSizeEntry entry = app.RelatedPaths[i];
                    if (string.IsNullOrEmpty(entry.Path) || !Directory.Exists(entry.Path))
                    {
                        entry.Exists = false;
                        entry.SizeBytes = 0;
                        entry.FileCount = 0;
                        continue;
                    }

                    int files = 0;
                    long bytes = ComputeDirectorySizeFast(entry.Path, token, out files);
                    entry.Exists = true;
                    entry.SizeBytes = bytes;
                    entry.FileCount = files;
                    totalBytes += bytes;
                    totalFiles += files;
                }

                app.ActualDiskBytes = totalBytes;
                app.TotalFileCount = totalFiles;
                app.SizeCalculated = true;
            }
            finally
            {
                app.SizeCalculating = false;
            }
        }

        public static long ComputeDirectorySizeFast(string rootDir, CancellationToken token, out int fileCount)
        {
            fileCount = 0;
            if (string.IsNullOrEmpty(rootDir) || !Directory.Exists(rootDir)) return 0;

            long total = 0;
            var stack = new Stack<string>();
            stack.Push(rootDir);

            while (stack.Count > 0)
            {
                if (token.IsCancellationRequested) break;
                string current = stack.Pop();
                string searchPath = current.StartsWith(@"\\?\")
                    ? (current.EndsWith("\\") ? current + "*" : current + "\\*")
                    : @"\\?\" + (current.EndsWith("\\") ? current + "*" : current + "\\*");

                WIN32_FIND_DATAW findData;
                IntPtr handle = FindFirstFileExW(
                    searchPath,
                    FINDEX_INFO_LEVELS.FindExInfoBasic,
                    out findData,
                    FINDEX_SEARCH_OPS.FindExSearchNameMatch,
                    IntPtr.Zero,
                    FIND_FIRST_EX_LARGE_FETCH);

                if (handle == INVALID_HANDLE_VALUE)
                    continue;

                try
                {
                    do
                    {
                        string name = findData.cFileName;
                        if (name == "." || name == "..") continue;

                        uint attrs = findData.dwFileAttributes;
                        // Skip reparse points (symlinks/junctions) to avoid infinite loops and double counting
                        if ((attrs & FILE_ATTRIBUTE_REPARSE_POINT) != 0)
                            continue;

                        if ((attrs & FILE_ATTRIBUTE_DIRECTORY) != 0)
                        {
                            string child = current.EndsWith("\\") ? current + name : current + "\\" + name;
                            stack.Push(child);
                        }
                        else
                        {
                            long size = ((long)findData.nFileSizeHigh << 32) | (uint)findData.nFileSizeLow;
                            total += size;
                            fileCount++;
                        }
                    }
                    while (FindNextFileW(handle, out findData));
                }
                finally
                {
                    FindClose(handle);
                }
            }

            return total;
        }
    }
}
