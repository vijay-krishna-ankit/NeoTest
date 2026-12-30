using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Runtime.Serialization;
using System.Text;

namespace CodeCoverage
{
    internal static class WorkerProtocol
    {
        private static DataContractJsonSerializer CreateSerializer<T>() =>
            new DataContractJsonSerializer(typeof(T), new DataContractJsonSerializerSettings
            {
                UseSimpleDictionaryFormat = true,
                MaxItemsInObjectGraph = int.MaxValue
            });

        public static string Write<T>(T value)
        {
            using (var stream = new MemoryStream())
            {
                CreateSerializer<T>().WriteObject(stream, value);
                return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length)
                    .Replace("\r", "\\r").Replace("\n", "\\n");
            }
        }

        public static T Read<T>(string line)
        {
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(line)))
                return (T)CreateSerializer<T>().ReadObject(stream);
        }
    }

    [DataContract]
    internal sealed class WorkerRequest
    {
        public WorkerRequest() { }
        [DataMember]
        public string Action { get; set; }
        [DataMember]
        public string SolutionDirectory { get; set; }
        [DataMember]
        public string ResultsDirectory { get; set; }
        [DataMember]
        public string ReportPathMappings { get; set; }
        [DataMember]
        public int ParallelTestResultWindowSeconds { get; set; }
        [DataMember]
        public int RetainMissingResultsSeconds { get; set; }
        [DataMember]
        public bool ExcludeGeneratedFiles { get; set; }
        [DataMember]
        public string GeneratedFilePatterns { get; set; }
        [DataMember]
        public string DiffBaseReference { get; set; }
        [DataMember]
        public int MinimumSolutionLineCoverage { get; set; }
        [DataMember]
        public int MinimumSolutionBranchCoverage { get; set; }
        [DataMember]
        public string TestCommand { get; set; }
        [DataMember]
        public int TestCommandTimeoutSeconds { get; set; }
        [DataMember]
        public string ExportPath { get; set; }
        [DataMember]
        public FileCoverageSummary[] ExportFiles { get; set; }
        [DataMember]
        public int Revision { get; set; }
    }

    [DataContract]
    internal sealed class WorkerUpdate
    {
        public WorkerUpdate() { }
        [DataMember]
        public string Status { get; set; }
        [DataMember(EmitDefaultValue = false)]
        public string TestRunStatus { get; set; }
        [DataMember(EmitDefaultValue = false)]
        public string TestRunOutput { get; set; }
        [DataMember(EmitDefaultValue = false)]
        public int? CompletedTests { get; set; }
        [DataMember(EmitDefaultValue = false)]
        public int? TotalTests { get; set; }
        [DataMember(EmitDefaultValue = false)]
        public bool? IsTestRunning { get; set; }
        [DataMember]
        public Dictionary<string, CoverageLineSet> Results { get; set; }
        [DataMember]
        public Dictionary<string, HashSet<int>> ChangedLines { get; set; }
        [DataMember]
        public long GeneratedUtcTicks { get; set; }
        [DataMember]
        public int Revision { get; set; }
    }
}
