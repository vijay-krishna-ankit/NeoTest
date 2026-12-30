using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace CodeCoverage
{
    internal static class OpenCoverReader
    {
        public static IDictionary<string, CoverageLineSet> Read(string reportPath)
        {
            var document = XDocument.Load(reportPath);
            var files = document.Descendants().Where(element => element.Name.LocalName == "File")
                .Select(element => new { Id = (string)element.Attribute("uid"), Path = (string)element.Attribute("fullPath") })
                .Where(file => !string.IsNullOrWhiteSpace(file.Id) && !string.IsNullOrWhiteSpace(file.Path))
                .ToDictionary(file => file.Id, file => file.Path, StringComparer.OrdinalIgnoreCase);
            var result = new Dictionary<string, CoverageLineSet>(StringComparer.OrdinalIgnoreCase);
            foreach (var point in document.Descendants().Where(element => element.Name.LocalName == "SequencePoint" || element.Name.LocalName == "BranchPoint"))
            {
                var fileId = (string)point.Attribute("fileid");
                var line = (int?)point.Attribute("sl");
                var visits = (int?)point.Attribute("vc") ?? 0;
                if (!line.HasValue || !files.TryGetValue(fileId ?? string.Empty, out var path)) continue;
                var localPath = CoveragePathMapper.Normalize(path);
                if (string.IsNullOrWhiteSpace(localPath)) continue;
                if (!result.TryGetValue(localPath, out var lines)) result[localPath] = lines = new CoverageLineSet();
                if (point.Name.LocalName == "SequencePoint")
                {
                    lines.Reportable.Add(line.Value);
                    if (visits > 0) lines.Covered.Add(line.Value);
                    if (!lines.LineHits.TryGetValue(line.Value, out var currentVisits) || visits > currentVisits)
                        lines.LineHits[line.Value] = visits;
                }
                else
                {
                    if (!lines.Branches.TryGetValue(line.Value, out var branch)) branch = new BranchCoverage(0, 0);
                    lines.Branches[line.Value] = new BranchCoverage(branch.Covered + (visits > 0 ? 1 : 0), branch.Total + 1);
                }
            }
            foreach (var method in document.Descendants().Where(element => element.Name.LocalName == "Method"))
            {
                var fullName = method.Elements().FirstOrDefault(element => element.Name.LocalName == "Name")?.Value;
                if (string.IsNullOrWhiteSpace(fullName)) continue;
                var separator = fullName.IndexOf("::", StringComparison.Ordinal);
                if (separator < 0) continue;
                var classStart = fullName.LastIndexOf(' ', separator);
                var key = fullName.Substring(classStart + 1);
                var name = fullName.Substring(separator + 2);
                var byFile = new Dictionary<string, MethodCoverage>(StringComparer.OrdinalIgnoreCase);
                var branchCounts = new Dictionary<string, Dictionary<int, int[]>>(StringComparer.OrdinalIgnoreCase);
                foreach (var point in method.Descendants().Where(element => element.Name.LocalName == "SequencePoint" || element.Name.LocalName == "BranchPoint"))
                {
                    var line = (int?)point.Attribute("sl");
                    var fileId = (string)point.Attribute("fileid");
                    if (!line.HasValue || !files.TryGetValue(fileId ?? string.Empty, out var path)) continue;
                    path = CoveragePathMapper.Normalize(path);
                    if (!byFile.TryGetValue(path, out var detail)) byFile[path] = detail = new MethodCoverage { Name = name };
                    var visited = ((int?)point.Attribute("vc") ?? 0) > 0;
                    if (point.Name.LocalName == "SequencePoint")
                    {
                        detail.Reportable.Add(line.Value);
                        if (visited) detail.Covered.Add(line.Value);
                    }
                    else
                    {
                        if (!branchCounts.TryGetValue(path, out var counts)) branchCounts[path] = counts = new Dictionary<int, int[]>();
                        if (!counts.TryGetValue(line.Value, out var pair)) counts[line.Value] = pair = new int[2];
                        pair[1]++;
                        if (visited) pair[0]++;
                    }
                }
                foreach (var file in byFile)
                {
                    if (file.Value.Reportable.Count == 0 || !result.TryGetValue(file.Key, out var lines)) continue;
                    if (branchCounts.TryGetValue(file.Key, out var counts))
                        foreach (var branch in counts) file.Value.Branches[branch.Key] = new BranchCoverage(branch.Value[0], branch.Value[1]);
                    if (!lines.Methods.TryGetValue(key, out var existing)) lines.Methods[key] = existing = new MethodCoverage { Name = name };
                    existing.Merge(file.Value);
                }
            }
            return result;
        }
    }
}
