using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace CodeGenAI.Repair;

public interface IModelClient
{
    // Implement this to call your LLM (OpenAI, Ollama, etc.).
    Task<string> CompleteAsync(string prompt, CancellationToken ct);
}

public sealed class RepairOrchestrator
{
    private readonly IModelClient _model;
    private readonly RepairLoopOptions _options;

    public RepairOrchestrator(IModelClient model, RepairLoopOptions options)
    {
        _model = model;
        _options = options;
    }

    public async Task<RepairOutcome> RunAsync(
        IReadOnlyList<SourceFile> initialFiles,
        Func<IReadOnlyList<SourceFile>, Task<TestResult?>>? testRunner,
        CancellationToken ct)
    {
        var files = initialFiles;
        var attempts = new List<RepairAttempt>();
        string? lastNotes = null;

        for (var i = 1; i <= _options.MaxAttempts; i++)
        {
            var build = RoslynBuildRunner.Compile(files);
            TestResult? tests = null;

            if (build.Success && _options.RunTests && testRunner is not null)
                tests = await testRunner(files);

            attempts.Add(new RepairAttempt(i, build, tests));

            var okBuild = build.Success;
            var okTests = tests is null || tests.Success;

            if ((!_options.RequireCleanBuild || okBuild) && okTests)
            {
                return new RepairOutcome(true, files, attempts, lastNotes);
            }

            // Build or tests failed – ask the model for a fix.
            var prompt = FixPromptBuilder.Build(files, build, tests, _options);
            var raw = await _model.CompleteAsync(prompt, ct);

            FixResponse parsed;
            try
            {
                parsed = JsonSerializer.Deserialize<FixResponse>(raw, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                }) ?? new FixResponse(new List<FixFile>(), null);
            }
            catch
            {
                // If the model returned non-JSON, force a smaller retry next loop.
                parsed = new FixResponse(new List<FixFile>(), "Model returned invalid JSON.");
            }

            lastNotes = parsed.Notes;

            if (parsed.Files.Count == 0)
            {
                // No changes: break early
                break;
            }

            files = PatchApplier.Apply(files, parsed.Files);
        }

        return new RepairOutcome(false, files, attempts, lastNotes);
    }
}
