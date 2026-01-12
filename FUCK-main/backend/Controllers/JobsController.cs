using Microsoft.AspNetCore.Mvc;
using System.IO.Compression;
using System.Text.Json;
using System.Text;
using CodeGenAI.Repair;


namespace CodeGenApi.Controllers;

[ApiController]
[Route("api")]
public class JobsController : ControllerBase
{
    private readonly JobStore _jobStore;
    private readonly ArtifactStore _artifactStore;
    private readonly LlmClient _llmClient;
    private readonly CodeExecutionService _executionService;
    private readonly BuildDiagnosticsStore _diagnosticsStore;
    private readonly TemplateStore _templateStore;
    private readonly IServiceProvider _serviceProvider;

    public JobsController(JobStore jobStore, ArtifactStore artifactStore, LlmClient llmClient,
        CodeExecutionService executionService, BuildDiagnosticsStore diagnosticsStore, 
        TemplateStore templateStore, IServiceProvider serviceProvider)
    {
        _jobStore = jobStore;
        _artifactStore = artifactStore;
        _llmClient = llmClient;
        _executionService = executionService;
        _diagnosticsStore = diagnosticsStore;
        _templateStore = templateStore;
        _serviceProvider = serviceProvider;
    }

    [HttpGet]
    public IActionResult Root() => Ok(new { message = "AI Code Generator API (C#) v3.0", version = "3.0.0", features = new[] { "compiler-driven-validation", "build-gate", "convergence-tracking", "fallback-templates", "template-library" } });

    [HttpGet("health")]
    public async Task<IActionResult> Health()
    {
        var ollamaAvailable = await _llmClient.CheckOllamaAvailable();
        return Ok(new 
        { 
            status = "healthy", 
            ollamaAvailable, 
            ollamaModel = _llmClient.DetectedModel,
            availableModels = _llmClient.AvailableModels,
            fallbackAvailable = _llmClient.HasFallback, 
            templateCount = _templateStore.Count,
            runtime = "dotnet",
            version = "3.0.0",
            projectTypes = new[] { "console", "winforms", "wpf", "webapi", "blazor" }
        });
    }

    [HttpPost("jobs")]
    public IActionResult CreateJob([FromBody] JobCreateRequest request)
    {
        var job = new Job { Prompt = request.Prompt, Framework = request.Framework };
        _jobStore.Add(job);

        var scopeFactory = _serviceProvider.GetRequiredService<IServiceScopeFactory>();
        _ = Task.Run(async () =>
        {
            using var scope = scopeFactory.CreateScope();
            var orchestrator = scope.ServiceProvider.GetRequiredService<OrchestratorService>();
            await orchestrator.ExecuteJobAsync(job.Id);
        });

        return Ok(new { id = job.Id, prompt = job.Prompt, status = job.Status.ToString().ToLower(), createdAt = job.CreatedAt });
    }

    [HttpPost("jobs/{jobId}/extend")]
    public IActionResult ExtendJob(string jobId, [FromBody] ExtendRequest request)
    {
        var existingJob = _jobStore.Get(jobId);
        if (existingJob == null) return NotFound(new { detail = "Job not found" });

        var newJob = new Job
        {
            Prompt = request.Prompt,
            Framework = existingJob.Framework,
            Files = new Dictionary<string, string>(existingJob.Files),
            ParentJobId = jobId,
            OriginalPrompt = existingJob.Prompt
        };
        _jobStore.Add(newJob);

        foreach (var (fp, content) in existingJob.Files)
            _artifactStore.StoreFile(newJob.Id, fp, content);

        var scopeFactory = _serviceProvider.GetRequiredService<IServiceScopeFactory>();
        _ = Task.Run(async () =>
        {
            using var scope = scopeFactory.CreateScope();
            var orchestrator = scope.ServiceProvider.GetRequiredService<OrchestratorService>();
            await orchestrator.ExtendJobAsync(newJob.Id, existingJob.Files, existingJob.Prompt);
        });

        return Ok(new { id = newJob.Id, prompt = newJob.Prompt, status = newJob.Status.ToString().ToLower(), parentJobId = jobId });
    }

    [HttpGet("jobs/{jobId}")]
    public IActionResult GetJob(string jobId)
    {
        var job = _jobStore.Get(jobId);
        if (job == null) return NotFound(new { detail = "Job not found" });
        
        // Get build diagnostics
        var diagnostics = _diagnosticsStore.GetLatest(jobId);
        var allDiagnostics = _diagnosticsStore.GetAll(jobId);
        
        return Ok(new 
        { 
            id = job.Id, 
            prompt = job.Prompt, 
            status = job.Status.ToString().ToLower(),
            files = job.Files,
            logs = job.Logs,
            currentAgent = job.CurrentAgent,
            error = job.Error,
            buildPassed = job.BuildPassed,
            buildAttempts = allDiagnostics.Count,
            lastBuildErrors = diagnostics?.ErrorCount ?? 0,
            lastBuildWarnings = diagnostics?.WarningCount ?? 0,
            isConverging = _diagnosticsStore.IsConverging(jobId),
            createdAt = job.CreatedAt,
            completedAt = job.CompletedAt
        });
    }

    [HttpGet("jobs")]
    public IActionResult ListJobs([FromQuery] int limit = 20, [FromQuery] int skip = 0)
    {
        var jobs = _jobStore.GetAll(skip, limit).Select(j => new 
        { 
            id = j.Id, 
            prompt = j.Prompt, 
            status = j.Status.ToString().ToLower(),
            buildPassed = j.BuildPassed,
            createdAt = j.CreatedAt 
        });
        return Ok(new { jobs });
    }

    [HttpGet("jobs/{jobId}/files")]
    public IActionResult GetJobFiles(string jobId)
    {
        var files = _artifactStore.GetAllFiles(jobId);
        if (files.Count == 0)
        {
            var job = _jobStore.Get(jobId);
            files = job?.Files ?? new();
        }
        return Ok(new { files });
    }

    [HttpGet("jobs/{jobId}/file/{*filePath}")]
    public IActionResult GetFileContent(string jobId, string filePath)
    {
        var content = _artifactStore.GetFile(jobId, filePath);
        if (content == null)
        {
            var job = _jobStore.Get(jobId);
            content = job?.Files?.GetValueOrDefault(filePath);
        }
        return content == null ? NotFound(new { detail = "File not found" }) : Ok(new { filePath, content });
    }

    [HttpGet("jobs/{jobId}/diagnostics")]
    public IActionResult GetDiagnostics(string jobId)
    {
        var job = _jobStore.Get(jobId);
        if (job == null) return NotFound(new { detail = "Job not found" });

        var allDiagnostics = _diagnosticsStore.GetAll(jobId);
        var exportDiagnostics = _artifactStore.GetExportDiagnostics(jobId);

        return Ok(new
        {
            jobId,
            buildPassed = job.BuildPassed,
            totalAttempts = allDiagnostics.Count,
            isConverging = _diagnosticsStore.IsConverging(jobId),
            attempts = allDiagnostics.Select(d => new
            {
                attemptNumber = d.AttemptNumber,
                buildSuccess = d.BuildSuccess,
                errorCount = d.ErrorCount,
                warningCount = d.WarningCount,
                errorsByCategory = d.ErrorsByCategory,
                timestamp = d.Timestamp
            }),
            lastErrors = exportDiagnostics?.LastErrors.Select(e => new
            {
                code = e.Code,
                message = e.Message,
                file = e.File,
                line = e.Line,
                category = e.Category.ToString()
            }),
            fixAttemptLog = exportDiagnostics?.FixAttemptLog
        });
    }

    [HttpGet("jobs/{jobId}/export")]
    public IActionResult ExportJob(string jobId, [FromQuery] bool acknowledgeBuildFailure = false)
    {
        var job = _jobStore.Get(jobId);
        if (job == null) return NotFound(new { detail = "Job not found" });

        var files = _artifactStore.GetAllFiles(jobId);
        if (files.Count == 0)
        {
            files = job.Files ?? new();
        }

        if (files.Count == 0) return NotFound(new { detail = "No files to export" });

        // BUILD GATE: Warn if build failed
        var exportDiagnostics = _artifactStore.GetExportDiagnostics(jobId);
        if (!job.BuildPassed && !acknowledgeBuildFailure)
        {
            return Ok(new
            {
                warning = true,
                message = "⚠️ This project does not compile successfully.",
                buildPassed = false,
                errorCount = exportDiagnostics?.LastErrors?.Count ?? 0,
                instruction = "Add ?acknowledgeBuildFailure=true to download anyway. The ZIP will include a diagnostics report.",
                diagnosticsPreview = exportDiagnostics?.LastErrors?.Take(5).Select(e => $"{e.Code}: {e.Message}")
            });
        }

        var memoryStream = new MemoryStream();
        using (var archive = new ZipArchive(memoryStream, ZipArchiveMode.Create, true))
        {
            // Add project files
            foreach (var (filePath, content) in files)
            {
                var entry = archive.CreateEntry(filePath);
                using var writer = new StreamWriter(entry.Open());
                writer.Write(content);
            }

            // If build failed, include diagnostics folder
            if (!job.BuildPassed && exportDiagnostics != null)
            {
                // build_errors.txt
                var errorsEntry = archive.CreateEntry("_codegen_diagnostics/build_errors.txt");
                using (var writer = new StreamWriter(errorsEntry.Open()))
                {
                    writer.WriteLine("=== BUILD ERRORS ===");
                    writer.WriteLine($"Generated: {DateTime.UtcNow:u}");
                    writer.WriteLine($"Total Attempts: {exportDiagnostics.BuildAttempts.Count}");
                    writer.WriteLine($"Final Status: BUILD FAILED");
                    writer.WriteLine();
                    
                    foreach (var error in exportDiagnostics.LastErrors)
                    {
                        writer.WriteLine($"[{error.Category}] {error.Code} ({error.File}:{error.Line}): {error.Message}");
                    }
                }

                // last_compiler_output.txt
                var outputEntry = archive.CreateEntry("_codegen_diagnostics/last_compiler_output.txt");
                using (var writer = new StreamWriter(outputEntry.Open()))
                {
                    writer.Write(exportDiagnostics.LastCompilerOutput);
                }

                // fix_attempt_log.json
                var logEntry = archive.CreateEntry("_codegen_diagnostics/fix_attempt_log.json");
                using (var writer = new StreamWriter(logEntry.Open()))
                {
                    writer.Write(JsonSerializer.Serialize(new
                    {
                        totalAttempts = exportDiagnostics.BuildAttempts.Count,
                        fixLog = exportDiagnostics.FixAttemptLog,
                        attempts = exportDiagnostics.BuildAttempts.Select(d => new
                        {
                            attempt = d.AttemptNumber,
                            errors = d.ErrorCount,
                            warnings = d.WarningCount,
                            errorsByCategory = d.ErrorsByCategory
                        })
                    }, new JsonSerializerOptions { WriteIndented = true }));
                }

                // README.txt
                var readmeEntry = archive.CreateEntry("_codegen_diagnostics/README.txt");
                using (var writer = new StreamWriter(readmeEntry.Open()))
                {
                    writer.WriteLine("=== CODEGEN DIAGNOSTICS ===");
                    writer.WriteLine();
                    writer.WriteLine("This project failed to build automatically.");
                    writer.WriteLine("Review the files in this folder to understand and fix the issues:");
                    writer.WriteLine();
                    writer.WriteLine("- build_errors.txt: List of compiler errors");
                    writer.WriteLine("- last_compiler_output.txt: Full compiler output");
                    writer.WriteLine("- fix_attempt_log.json: History of fix attempts");
                    writer.WriteLine();
                    writer.WriteLine("Common fixes:");
                    writer.WriteLine("1. Run 'dotnet build' to see current errors");
                    writer.WriteLine("2. Check for missing 'using' statements");
                    writer.WriteLine("3. Ensure Main method exists in Program.cs");
                    writer.WriteLine("4. Verify .csproj has <OutputType>Exe</OutputType>");
                }
            }
        }
        
        memoryStream.Position = 0;

        var filename = job.BuildPassed 
            ? $"project-{jobId[..8]}.zip" 
            : $"project-{jobId[..8]}-INCOMPLETE.zip";

        return File(memoryStream, "application/zip", filename);
    }

    [HttpPost("jobs/{jobId}/execute")]
    public async Task<IActionResult> ExecuteJob(string jobId, [FromBody] ExecuteJobRequest? request)
    {
        var job = _jobStore.Get(jobId);
        if (job == null) return NotFound(new { detail = "Job not found" });

        var result = await _executionService.ExecuteAsync(jobId, request?.EntryFile);
        
        return Ok(new
        {
            success = result.Success,
            output = result.Output,
            error = result.Error,
            execution_type = result.ExecutionType,
            is_interactive = result.IsInteractive,
            build_passed = result.BuildPassed,
            compiler_errors = result.CompilerErrors.Select(e => new
            {
                code = e.Code,
                message = e.Message,
                file = e.File,
                line = e.Line,
                category = e.Category.ToString()
            })
        });
    }

    [HttpGet("jobs/{jobId}/web-preview")]
    public IActionResult WebPreview(string jobId, [FromQuery] string? entryFile = null)
    {
        var files = _artifactStore.GetAllFiles(jobId);
        if (files.Count == 0)
        {
            return NotFound(new { detail = "No files available for this job" });
        }

        // Determine main HTML file
        string? htmlFile = null;
        if (!string.IsNullOrEmpty(entryFile) && files.ContainsKey(entryFile))
        {
            htmlFile = entryFile;
        }
        else
        {
            htmlFile = files.Keys
                .Where(f => f.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".htm", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f)
                .FirstOrDefault();
        }

        if (htmlFile == null)
        {
            return NotFound(new { detail = "No HTML entry file found for this job" });
        }

        var htmlContent = files[htmlFile];

        // Collect CSS and JS files
        var cssFiles = files
            .Where(kv => kv.Key.EndsWith(".css", StringComparison.OrdinalIgnoreCase))
            .OrderBy(kv => kv.Key)
            .Select(kv => kv.Value)
            .ToList();

        var jsFiles = files
            .Where(kv => kv.Key.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
            .OrderBy(kv => kv.Key)
            .Select(kv => kv.Value)
            .ToList();

        var sb = new StringBuilder();

        // Insert CSS/JS before closing </body> or </html> if present
        var insertIndex = htmlContent.IndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        if (insertIndex < 0)
        {
            insertIndex = htmlContent.IndexOf("</html>", StringComparison.OrdinalIgnoreCase);
        }

        if (insertIndex >= 0)
        {
            sb.Append(htmlContent.Substring(0, insertIndex));
        }
        else
        {
            sb.Append("<!doctype html><html><head><meta charset=\"utf-8\" /><title>Web Preview</title></head><body>");
            sb.Append(htmlContent);
        }

        // Inline CSS
        foreach (var css in cssFiles)
        {
            sb.AppendLine("<style>");
            sb.AppendLine(css);
            sb.AppendLine("</style>");
        }

        // Inline JS
        foreach (var js in jsFiles)
        {
            sb.AppendLine("<script>");
            sb.AppendLine(js);
            sb.AppendLine("</script>");
        }

        if (insertIndex >= 0)
        {
            sb.Append(htmlContent.Substring(insertIndex));
        }
        else
        {
            sb.Append("</body></html>");
        }

        var fullHtml = sb.ToString();
        return Content(fullHtml, "text/html; charset=utf-8");
    }


    [HttpPost("jobs/{jobId}/retry-build")]
    public async Task<IActionResult> RetryBuild(string jobId)
    {
        var job = _jobStore.Get(jobId);
        if (job == null) return NotFound(new { detail = "Job not found" });

        // Re-run execution
        var result = await _executionService.ExecuteAsync(jobId);

        // Update job status
        _jobStore.Update(jobId, j =>
        {
            j.BuildPassed = result.BuildPassed;
            if (result.BuildPassed)
            {
                j.Status = JobStatus.Completed;
                j.Error = null;
            }
        });

        return Ok(new
        {
            success = result.Success,
            buildPassed = result.BuildPassed,
            errorCount = result.CompilerErrors.Count(e => e.Severity == "error"),
            output = result.Output,
            error = result.Error
        });

    [HttpPost("jobs/{jobId}/repair")]
    public async Task<IActionResult> RepairJob(string jobId)
    {
        var job = _jobStore.Get(jobId);
        if (job == null) return NotFound(new { detail = "Job not found" });

        var files = _artifactStore.GetAllFiles(jobId);
        if (files.Count == 0)
        {
            files = job.Files ?? new Dictionary<string, string>();
        }

        if (files.Count == 0)
        {
            return BadRequest(new { detail = "No files to repair for this job" });
        }

        var sourceFiles = files.Select(kvp => new SourceFile(kvp.Key, kvp.Value ?? string.Empty)).ToList();
        var options = new RepairLoopOptions
        {
            MaxAttempts = 5,
            RequireCleanBuild = true,
            RunTests = false
        };

        var modelClient = new HybridModelClient();
        var orchestrator = new RepairOrchestrator(modelClient, options);
        var outcome = await orchestrator.RunAsync(sourceFiles, testRunner: null, ct: HttpContext.RequestAborted);

        // Update artifacts and job files with repaired versions
        var updatedFiles = new Dictionary<string, string>();
        foreach (var f in outcome.FinalFiles)
        {
            updatedFiles[f.Path] = f.Content ?? string.Empty;
            _artifactStore.StoreFile(jobId, f.Path, f.Content ?? string.Empty);
        }

        _jobStore.Update(jobId, j =>
        {
            j.Files = updatedFiles;
        });

        return Ok(new
        {
            success = outcome.Success,
            attempts = outcome.Attempts.Select(a => new
            {
                attemptNumber = a.AttemptNumber,
                buildSuccess = a.Build.Success,
                errors = a.Build.Diagnostics.Count(d => d.Severity == "Error"),
                warnings = a.Build.Diagnostics.Count(d => d.Severity == "Warning")
            }),
            lastNotes = outcome.LastModelNotes
        });
    }

    }
}
