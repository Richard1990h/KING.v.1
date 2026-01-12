using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace CodeGenAI.Repair;

public static class FixPromptBuilder
{
    public static string Build(
        IReadOnlyList<SourceFile> files,
        BuildResult build,
        TestResult? tests,
        RepairLoopOptions options)
    {
        var sb = new StringBuilder();

        sb.AppendLine("You are a senior C# engineer and build-fix specialist.");
        sb.AppendLine("Your task: fix the code so it compiles and tests pass.");
        sb.AppendLine();
        sb.AppendLine("Rules:");
        sb.AppendLine("1) Return ONLY JSON with shape: {\"files\":[{\"path\":\"...\",\"content\":\"...\"}],\"notes\":\"...\"}");
        sb.AppendLine("2) Include ONLY files that changed.");
        sb.AppendLine("3) Make the smallest correct change.");
        sb.AppendLine("4) Do not introduce new dependencies unless required.");
        sb.AppendLine("5) Do not remove features unless necessary to fix.");
        sb.AppendLine();

        sb.AppendLine("Build diagnostics:");
        foreach (var d in build.Diagnostics.Take(60))
        {
            sb.AppendLine($"- [{d.Severity}] {d.Id} {d.FilePath}:{d.Line}:{d.Column} {d.Message}");
        }
        if (build.Diagnostics.Count > 60) sb.AppendLine($"(and {build.Diagnostics.Count - 60} more...)");

        if (tests is not null)
        {
            sb.AppendLine();
            sb.AppendLine("Test output:");
            var output = tests.Output ?? string.Empty;
            sb.AppendLine(output.Length > 4000 ? output[..4000] : output);
        }

        sb.AppendLine();
        sb.AppendLine("Project files (path then content):");

        foreach (var f in files.OrderBy(f => f.Path))
        {
            // Include key files that influence compile/runtime, especially UI-related ones.
            if (!(f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ||
                  f.Path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ||
                  f.Path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase) ||
                  f.Path.EndsWith(".cshtml", StringComparison.OrdinalIgnoreCase) ||
                  f.Path.StartsWith("appsettings", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            sb.AppendLine();
            sb.AppendLine($"=== FILE: {f.Path} ===");

            var content = f.Content ?? string.Empty;
            if (content.Length > options.MaxFileCharsInPrompt)
                content = content[..options.MaxFileCharsInPrompt] + "\n// ...(truncated)...";

            sb.AppendLine(content);
        }

        return sb.ToString();
    }
}
