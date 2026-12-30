using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace CodeCoverage
{
    internal static class CoverageFileFilters
    {
        public static bool ShouldInclude(string path, WorkerRequest options)
        {
            if (!options.ExcludeGeneratedFiles || string.IsNullOrWhiteSpace(path)) return true;
            var fileName = Path.GetFileName(path);
            return !options.GeneratedFilePatterns.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(pattern => pattern.Trim())
                .Any(pattern => Regex.IsMatch(fileName, "^" + Regex.Escape(pattern).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase));
        }
    }
}
