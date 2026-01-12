using System;
using System.Threading;
using System.Threading.Tasks;
using CodeGenAI.Repair;

namespace CodeGenRepair;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || Array.Exists(args, a => a == "-h" || a == "--help"))
        {
            PrintUsage();
            return 1;
        }

        var projectPath = args[0];
        if (!Directory.Exists(projectPath))
        {
            Console.Error.WriteLine($"Error: Directory '{projectPath}' does not exist.");
            return 1;
        }

        var options = new RepairLoopOptions();

        for (var i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--max-attempts" when i + 1 < args.Length && int.TryParse(args[i + 1], out var max):
                    options = options with { MaxAttempts = max };
                    i++;
                    break;
                case "--run-tests":
                    options = options with { RunTests = true };
                    break;
            }
        }

        Console.WriteLine($"🔁 Starting repair loop for '{projectPath}'...");
        Console.WriteLine($"   MaxAttempts={options.MaxAttempts}, RunTests={options.RunTests}, RequireCleanBuild={options.RequireCleanBuild}");

        // Prefer local Ollama when configured; fall back to OpenAI.
        var modelClient = new HybridModelClient();

        try
        {
            var outcome = await DirectoryRepairRunner.RepairDirectoryAsync(
                projectPath,
                modelClient,
                options,
                testRunner: null,
                ct: CancellationToken.None);

            Console.WriteLine();
            Console.WriteLine("=== REPAIR SUMMARY ===");
            Console.WriteLine($"Success: {outcome.Success}");
            Console.WriteLine($"Attempts: {outcome.Attempts.Count}");

            foreach (var attempt in outcome.Attempts)
            {
                var build = attempt.Build;
                var errors = build.Diagnostics.Count(d => string.Equals(d.Severity, "Error", StringComparison.OrdinalIgnoreCase));
                var warnings = build.Diagnostics.Count(d => string.Equals(d.Severity, "Warning", StringComparison.OrdinalIgnoreCase));
                Console.WriteLine($"- Attempt {attempt.AttemptNumber}: BuildSuccess={build.Success}, Errors={errors}, Warnings={warnings}");
            }

            if (!string.IsNullOrWhiteSpace(outcome.LastModelNotes))
            {
                Console.WriteLine();
                Console.WriteLine("Model notes:");
                Console.WriteLine(outcome.LastModelNotes);
            }

            Console.WriteLine();
            Console.WriteLine("Final files written back to project directory.");

            return outcome.Success ? 0 : 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("❌ Repair loop failed: " + ex.Message);
            return 3;
        }
    }

    private static void PrintUsage()
    {
        Console.WriteLine("Usage:");
        Console.WriteLine("  dotnet run --project CodeGenRepair -- <project-path> [--max-attempts N] [--run-tests]");
        Console.WriteLine();
        Console.WriteLine("Examples:");
        Console.WriteLine("  dotnet run --project CodeGenRepair -- ./GeneratedProject");
        Console.WriteLine("  dotnet run --project CodeGenRepair -- ./GeneratedProject --max-attempts 8");
    }
}
