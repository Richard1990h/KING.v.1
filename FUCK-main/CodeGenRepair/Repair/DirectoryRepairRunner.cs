using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CodeGenAI.Repair;

public static class DirectoryRepairRunner
{
    public static List<SourceFile> LoadDirectory(string rootPath)
    {
        var files = new List<SourceFile>();
        var root = Path.GetFullPath(rootPath);

        var patterns = new[] { "*.cs", "*.csproj", "*.razor", "*.cshtml", "appsettings*.json" };
        foreach (var pattern in patterns)
        {
            foreach (var file in Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories))
            {
                var relPath = Path.GetRelativePath(root, file).Replace("\\", "/");
                var content = File.ReadAllText(file);
                files.Add(new SourceFile(relPath, content));
            }
        }

        return files;
    }

    public static void SaveDirectory(string rootPath, IReadOnlyList<SourceFile> files)
    {
        var root = Path.GetFullPath(rootPath);
        foreach (var f in files)
        {
            var fullPath = Path.Combine(root, f.Path.Replace("/", Path.DirectorySeparatorChar.ToString()));
            var dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(fullPath, f.Content ?? string.Empty);
        }
    }

    public static async Task<RepairOutcome> RepairDirectoryAsync(
        string rootPath,
        IModelClient modelClient,
        RepairLoopOptions options,
        Func<IReadOnlyList<SourceFile>, Task<TestResult?>>? testRunner,
        CancellationToken ct)
    {
        var files = LoadDirectory(rootPath);
        var orchestrator = new RepairOrchestrator(modelClient, options);
        var outcome = await orchestrator.RunAsync(files, testRunner, ct);
        SaveDirectory(rootPath, outcome.FinalFiles);
        return outcome;
    }
}
