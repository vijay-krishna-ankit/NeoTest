using System;
using System.Collections.Generic;

namespace CodeCoverage
{
    // The editor reads the worker's latest changed-line snapshot.
    internal static class DiffCoverage
    {
        private static volatile Dictionary<string, HashSet<int>> changedLines =
            new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);

        public static void Replace(Dictionary<string, HashSet<int>> lines) =>
            changedLines = new Dictionary<string, HashSet<int>>(lines, StringComparer.OrdinalIgnoreCase);

        public static bool IsChangedLine(string path, int line) =>
            changedLines.TryGetValue(CoveragePathMapper.Normalize(path), out var lines) && lines.Contains(line);

        public static bool HasChangedLines(string path) =>
            changedLines.TryGetValue(CoveragePathMapper.Normalize(path), out var lines) && lines.Count > 0;

        public static void Clear() =>
            changedLines = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
    }
}
