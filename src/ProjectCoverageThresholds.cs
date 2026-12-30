using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace CodeCoverage
{
    internal static class ProjectCoverageThresholds
    {
        public static string Evaluate(string projectName, int coveredLines, int totalLines, int coveredBranches, int totalBranches)
        {
            var target = GetTarget(projectName);
            if (target.Line == 0 && target.Branch == 0) return string.Empty;
            var failures = new System.Collections.Generic.List<string>();
            if (IsBelow(target.Line, coveredLines, totalLines)) failures.Add("line < " + target.Line.ToString("0.#") + "%");
            if (IsBelow(target.Branch, coveredBranches, totalBranches)) failures.Add("branch < " + target.Branch.ToString("0.#") + "%");
            return failures.Count == 0 ? "Target met" : "Target: " + string.Join(", ", failures);
        }

        public static bool IsFileBelowTarget(string projectName, int coveredLines, int totalLines, int coveredBranches, int totalBranches)
        {
            var target = GetTarget(projectName);
            if (target.Line == 0 && target.Branch == 0)
                return totalLines > 0 && IsBelow(CoverageStyle.WarningCoverageThreshold, coveredLines, totalLines);
            return IsBelow(target.Line, coveredLines, totalLines) || IsBelow(target.Branch, coveredBranches, totalBranches);
        }

        private static bool IsBelow(double threshold, int covered, int total) =>
            threshold > 0 && (total == 0 || covered * 100.0 / total < threshold);

        private static (double Line, double Branch) GetTarget(string projectName)
        {
            foreach (var entry in CoverageStyle.ProjectCoverageThresholds.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = entry.Split(new[] { "=>" }, StringSplitOptions.None);
                if (parts.Length != 2 || !Matches(projectName, parts[0].Trim())) continue;
                var thresholds = parts[1].Split(',').Select(value => value.Trim()).ToArray();
                TryPercent(thresholds, 0, out var lineThreshold);
                TryPercent(thresholds, 1, out var branchThreshold);
                return (lineThreshold, branchThreshold);
            }
            return (0, 0);
        }

        private static bool TryPercent(string[] values, int index, out double value)
        {
            value = 0;
            if (index < values.Length && double.TryParse(values[index], NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)
                && parsed >= 0 && parsed <= 100)
            {
                value = parsed;
                return true;
            }
            return false;
        }

        private static bool Matches(string name, string pattern)
            => Regex.IsMatch(name, "^" + Regex.Escape(pattern).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase);
    }
}
