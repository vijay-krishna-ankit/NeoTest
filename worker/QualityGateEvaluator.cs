using System.Collections.Generic;
using System.Linq;

namespace CodeCoverage
{
    internal static class QualityGateEvaluator
    {
        public static string Evaluate(IEnumerable<CoverageLineSet> files, WorkerRequest options)
        {
            var coveredLines = files.Sum(file => file.Covered.Count);
            var totalLines = files.Sum(file => file.Reportable.Count);
            var coveredBranches = files.Sum(file => file.Branches.Values.Sum(branch => branch.Covered));
            var totalBranches = files.Sum(file => file.Branches.Values.Sum(branch => branch.Total));
            var failures = new List<string>();
            if (options.MinimumSolutionLineCoverage > 0)
            {
                if (totalLines == 0) failures.Add("line coverage is unavailable");
                else if (coveredLines * 100.0 / totalLines < options.MinimumSolutionLineCoverage)
                    failures.Add("line " + (coveredLines * 100.0 / totalLines).ToString("0.0") + "% < " + options.MinimumSolutionLineCoverage + "%");
            }
            if (options.MinimumSolutionBranchCoverage > 0)
            {
                if (totalBranches == 0) failures.Add("branch coverage is unavailable");
                else if (coveredBranches * 100.0 / totalBranches < options.MinimumSolutionBranchCoverage)
                    failures.Add("branch " + (coveredBranches * 100.0 / totalBranches).ToString("0.0") + "% < " + options.MinimumSolutionBranchCoverage + "%");
            }
            if (options.MinimumSolutionLineCoverage == 0 && options.MinimumSolutionBranchCoverage == 0)
                return "Quality gates are disabled.";
            return failures.Count == 0 ? "Quality gates passed." : "Quality gates failed: " + string.Join("; ", failures) + ".";
        }
    }
}
