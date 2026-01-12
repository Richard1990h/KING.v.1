using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CodeGenAI.Repair;

public static class DictionaryRepairRunner
{
    public static List<SourceFile> FromDictionary(Dictionary<string, string> files)
    {
        return files
            .Select(kvp => new SourceFile(kvp.Key.Replace("\\", "/"), kvp.Value ?? string.Empty))
            .ToList();
    }

    public static Dictionary<string, string> ToDictionary(IReadOnlyList<SourceFile> files)
    {
        return files.ToDictionary(
            f => f.Path.Replace("/", "\\"),
            f => f.Content ?? string.Empty,
            StringComparer.OrdinalIgnoreCase);
    }

    public static async Task<RepairOutcome> RepairDictionaryAsync(
        Dictionary<string, string> files,
        IModelClient modelClient,
        RepairLoopOptions options,
        Func<IReadOnlyList<SourceFile>, Task<TestResult?>>? testRunner,
        CancellationToken ct)
    {
        var sourceFiles = FromDictionary(files);
        var orchestrator = new RepairOrchestrator(modelClient, options);
        var outcome = await orchestrator.RunAsync(sourceFiles, testRunner, ct);
        return outcome;
    }
}
