using System.Collections.Generic;
using System.Runtime.Serialization;

namespace CodeCoverage
{
    [DataContract]
    internal sealed class CoverageLineSet
    {
        [DataMember] public HashSet<int> Covered { get; private set; } = new HashSet<int>();
        [DataMember] public HashSet<int> Reportable { get; private set; } = new HashSet<int>();
        [DataMember] public HashSet<int> Failed { get; private set; } = new HashSet<int>();
        [DataMember] public Dictionary<int, FailedTestLocation> FailureNavigation { get; private set; } = new Dictionary<int, FailedTestLocation>();
        [DataMember] public Dictionary<int, BranchCoverage> Branches { get; private set; } = new Dictionary<int, BranchCoverage>();
        [DataMember] public Dictionary<int, int> LineHits { get; private set; } = new Dictionary<int, int>();
        [DataMember] public Dictionary<string, MethodCoverage> Methods { get; private set; } = new Dictionary<string, MethodCoverage>();
    }

    [DataContract]
    internal sealed class MethodCoverage
    {
        [DataMember] public string Name { get; set; }
        [DataMember] public HashSet<int> Reportable { get; private set; } = new HashSet<int>();
        [DataMember] public HashSet<int> Covered { get; private set; } = new HashSet<int>();
        [DataMember] public Dictionary<int, BranchCoverage> Branches { get; private set; } = new Dictionary<int, BranchCoverage>();

        public void Merge(MethodCoverage other)
        {
            Reportable.UnionWith(other.Reportable);
            Covered.UnionWith(other.Covered);
            foreach (var branch in other.Branches)
                if (!Branches.TryGetValue(branch.Key, out var current) || branch.Value.Total > current.Total
                    || (branch.Value.Total == current.Total && branch.Value.Covered > current.Covered))
                    Branches[branch.Key] = branch.Value;
        }
    }

    [DataContract]
    internal sealed class BranchCoverage
    {
        public BranchCoverage(int covered, int total)
        {
            Covered = covered;
            Total = total;
        }

        [DataMember] public int Covered { get; private set; }
        [DataMember] public int Total { get; private set; }
    }

    [DataContract]
    internal sealed class FailedTestLocation
    {
        public FailedTestLocation(string testName, string failurePath, int failureLine, string testPath, int testLine)
        {
            TestName = testName;
            FailurePath = failurePath;
            FailureLine = failureLine;
            TestPath = testPath;
            TestLine = testLine;
        }

        [DataMember] public string TestName { get; private set; }
        [DataMember] public string FailurePath { get; private set; }
        [DataMember] public int FailureLine { get; private set; }
        [DataMember] public string TestPath { get; private set; }
        [DataMember] public int TestLine { get; private set; }
    }

    [DataContract]
    internal sealed class FileCoverageSummary
    {
        public FileCoverageSummary(string path, int coveredLines, int totalLines, int coveredBranches, int totalBranches,
            int failureCount, bool isStale)
        {
            Path = path;
            CoveredLines = coveredLines;
            TotalLines = totalLines;
            CoveredBranches = coveredBranches;
            TotalBranches = totalBranches;
            FailureCount = failureCount;
            IsStale = isStale;
        }

        [DataMember]
        public string Path { get; private set; }
        [DataMember]
        public int CoveredLines { get; private set; }
        [DataMember]
        public int TotalLines { get; private set; }
        [DataMember]
        public int CoveredBranches { get; private set; }
        [DataMember]
        public int TotalBranches { get; private set; }
        [DataMember]
        public int FailureCount { get; private set; }
        [DataMember]
        public bool IsStale { get; private set; }
    }
}
