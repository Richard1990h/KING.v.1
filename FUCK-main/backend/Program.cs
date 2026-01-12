using System.Text.Json;
using System.Text.Json.Serialization;
using System.IO.Compression;
using System.Diagnostics;
using System.Text;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MySqlConnector;
using Dapper;
using CodeGenApi.Controllers;

var builder = WebApplication.CreateBuilder(args);

// Add services
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyHeader()
              .AllowAnyMethod();
    });
});

// MySQL Connection String
var mysqlHost = Environment.GetEnvironmentVariable("MYSQL_HOST") ?? "localhost";
var mysqlPort = Environment.GetEnvironmentVariable("MYSQL_PORT") ?? "3306";
var mysqlUser = Environment.GetEnvironmentVariable("MYSQL_USER") ?? "root";
var mysqlPass = Environment.GetEnvironmentVariable("MYSQL_PASSWORD") ?? "";
var mysqlDb = Environment.GetEnvironmentVariable("MYSQL_DATABASE") ?? "codegen_db";
var connectionString = $"Server={mysqlHost};Port={mysqlPort};User={mysqlUser};Password={mysqlPass};Database={mysqlDb};";

builder.Services.AddSingleton(new MySqlConnectionString(connectionString));
builder.Services.AddSingleton<JobStore>();
builder.Services.AddSingleton<TaskQueueService>();
builder.Services.AddSingleton<ArtifactStore>();
builder.Services.AddSingleton<LlmClient>();
builder.Services.AddSingleton<WebSocketManager>();
builder.Services.AddSingleton<BuildDiagnosticsStore>();
builder.Services.AddSingleton<SharedAgentStateStore>();
builder.Services.AddSingleton<ProjectValidator>();
builder.Services.AddSingleton<FallbackTemplateService>();
builder.Services.AddSingleton<CodeExecutionService>();
builder.Services.AddSingleton<TemplateStore>();
builder.Services.AddScoped<PlannerAgent>();
builder.Services.AddScoped<DeveloperAgent>();
builder.Services.AddScoped<TesterAgent>();
builder.Services.AddScoped<OrchestratorService>();

var app = builder.Build();

// Initialize database
using (var scope = app.Services.CreateScope())
{
    var jobStore = scope.ServiceProvider.GetRequiredService<JobStore>();
    await jobStore.InitializeDatabaseAsync();
}

app.UseCors();
app.UseWebSockets();
app.UseRouting();

// WebSocket endpoint
app.Map("/api/ws/{jobId}", async (HttpContext context, string jobId, WebSocketManager wsManager) =>
{
    if (context.WebSockets.IsWebSocketRequest)
    {
        var ws = await context.WebSockets.AcceptWebSocketAsync();
        await wsManager.HandleConnectionAsync(ws, jobId);
    }
    else
    {
        context.Response.StatusCode = 400;
    }
});

app.MapControllers();

Console.WriteLine("🚀 AI Code Generator Backend (C#) v3.0 - Compiler-Driven Build System");
Console.WriteLine($"📦 MySQL Database: {mysqlDb}@{mysqlHost}:{mysqlPort}");
app.Run("http://0.0.0.0:8001");

// ============ WEBSOCKET MANAGER ============
public class WebSocketManager
{
    private readonly ConcurrentDictionary<string, ConcurrentBag<WebSocket>> _connections = new();

    public async Task HandleConnectionAsync(WebSocket socket, string jobId)
    {
        if (!_connections.ContainsKey(jobId))
            _connections[jobId] = new ConcurrentBag<WebSocket>();
        _connections[jobId].Add(socket);

        var buffer = new byte[1024 * 4];
        try
        {
            while (socket.State == WebSocketState.Open)
            {
                var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                if (result.MessageType == WebSocketMessageType.Close)
                    break;
            }
        }
        catch { }
        finally
        {
            if (_connections.TryGetValue(jobId, out var sockets))
            {
                var newBag = new ConcurrentBag<WebSocket>(sockets.Where(s => s != socket));
                _connections[jobId] = newBag;
            }
            if (socket.State == WebSocketState.Open)
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closed", CancellationToken.None);
        }
    }

    public async Task SendToJobAsync(string jobId, object message)
    {
        if (!_connections.TryGetValue(jobId, out var sockets)) return;
        
        var json = JsonSerializer.Serialize(message, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        var bytes = Encoding.UTF8.GetBytes(json);
        
        foreach (var socket in sockets.Where(s => s.State == WebSocketState.Open))
        {
            try
            {
                await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
            }
            catch { }
        }
    }
}

// ============ MYSQL CONNECTION ============
public class MySqlConnectionString
{
    public string Value { get; }
    public MySqlConnectionString(string value) => Value = value;
}

// ============ ENUMS ============
public enum JobStatus { Pending, Planning, Running, Validating, Completed, Failed, CompletedWithWarnings }
public enum TaskStatus { Queued, Running, Completed, Failed }
public enum ErrorCategory { Structural, Namespace, Dependency, Syntax, Runtime, Unknown }
public enum ProjectType { Console, WinForms, WPF, WebApi, ClassLibrary, Unknown }

// ============ BUILD DIAGNOSTICS ============
public class BuildDiagnostics
{
    public string JobId { get; set; } = "";
    public int AttemptNumber { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    public bool BuildSuccess { get; set; }
    public bool RunSuccess { get; set; }
    public int ErrorCount { get; set; }
    public int WarningCount { get; set; }
    public string RawStdout { get; set; } = "";
    public string RawStderr { get; set; } = "";
    public List<CompilerError> Errors { get; set; } = new();
    public Dictionary<ErrorCategory, int> ErrorsByCategory { get; set; } = new();
    public List<string> FilesChanged { get; set; } = new();
    public int LinesChanged { get; set; }
    public Dictionary<string, string> FileDiffs { get; set; } = new(); // File path -> diff content
}

public class CompilerError
{
    public string Code { get; set; } = "";
    public string Message { get; set; } = "";
    public string File { get; set; } = "";
    public int Line { get; set; }
    public int Column { get; set; }
    public ErrorCategory Category { get; set; }
    public string Severity { get; set; } = "error";
}

// ============ SHARED AGENT STATE ============
// Explicit shared state between Planner, Developer, and Tester agents
public class SharedAgentState
{
    public string JobId { get; set; } = "";
    public ProjectType DetectedProjectType { get; set; } = ProjectType.Unknown;
    public ValidationResult? LastValidation { get; set; }
    public ExecutionResult? LastExecution { get; set; }
    public FixPlan? CurrentFixPlan { get; set; }
    public int FixAttemptNumber { get; set; }
    public List<BuildDiagnostics> BuildHistory { get; set; } = new();
    public Dictionary<string, string> PreviousFileVersions { get; set; } = new();
    public List<string> AppliedFixes { get; set; } = new();
    public bool IsConverging { get; set; } = true;
    public string? FallbackReason { get; set; }
    
    // Summary for LLM context
    public string GetContextSummary()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== AGENT STATE (Attempt {FixAttemptNumber}) ===");
        sb.AppendLine($"Project Type: {DetectedProjectType}");
        sb.AppendLine($"Converging: {IsConverging}");
        
        if (LastExecution != null)
        {
            sb.AppendLine($"Last Build: {(LastExecution.BuildPassed ? "PASSED" : "FAILED")}");
            sb.AppendLine($"Error Count: {LastExecution.CompilerErrors.Count}");
        }
        
        if (BuildHistory.Count > 0)
        {
            sb.AppendLine("\n=== ERROR TREND ===");
            foreach (var h in BuildHistory.TakeLast(3))
            {
                sb.AppendLine($"  Attempt {h.AttemptNumber}: {h.ErrorCount} errors");
            }
        }
        
        if (AppliedFixes.Count > 0)
        {
            sb.AppendLine("\n=== FIXES APPLIED ===");
            foreach (var fix in AppliedFixes.TakeLast(5))
            {
                sb.AppendLine($"  - {fix}");
            }
        }
        
        return sb.ToString();
    }
}

public class SharedAgentStateStore
{
    private readonly ConcurrentDictionary<string, SharedAgentState> _states = new();

    public SharedAgentState GetOrCreate(string jobId)
    {
        return _states.GetOrAdd(jobId, _ => new SharedAgentState { JobId = jobId });
    }

    public void Update(string jobId, Action<SharedAgentState> update)
    {
        var state = GetOrCreate(jobId);
        update(state);
    }

    public void Clear(string jobId) => _states.TryRemove(jobId, out _);
}

public class BuildDiagnosticsStore
{
    private readonly ConcurrentDictionary<string, List<BuildDiagnostics>> _diagnostics = new();

    public void Store(string jobId, BuildDiagnostics diagnostics)
    {
        if (!_diagnostics.ContainsKey(jobId))
            _diagnostics[jobId] = new List<BuildDiagnostics>();
        _diagnostics[jobId].Add(diagnostics);
    }

    public List<BuildDiagnostics> GetAll(string jobId) =>
        _diagnostics.TryGetValue(jobId, out var list) ? list : new();

    public BuildDiagnostics? GetLatest(string jobId) =>
        _diagnostics.TryGetValue(jobId, out var list) && list.Count > 0 ? list[^1] : null;

    public bool IsConverging(string jobId)
    {
        if (!_diagnostics.TryGetValue(jobId, out var list) || list.Count < 2)
            return true; // Assume converging if not enough data
        
        var last = list[^1];
        var prev = list[^2];
        return last.ErrorCount < prev.ErrorCount;
    }

    public void Clear(string jobId) => _diagnostics.TryRemove(jobId, out _);
}

// ============ PROJECT VALIDATION ============
public class ValidationResult
{
    public bool IsValid { get; set; }
    public bool HasCriticalErrors { get; set; }
    public List<ValidationIssue> Issues { get; set; } = new();
    public ProjectType DetectedType { get; set; } = ProjectType.Unknown;
}

public class ValidationIssue
{
    public string Code { get; set; } = "";
    public string Message { get; set; } = "";
    public string File { get; set; } = "";
    public ErrorCategory Category { get; set; }
    public bool IsCritical { get; set; }
    public string? SuggestedFix { get; set; }
}

public class ProjectValidator
{
    // Structural error patterns that should NOT go to LLM
    private static readonly Dictionary<string, (ErrorCategory Category, string Description, bool Critical)> KnownErrorPatterns = new()
    {
        ["CS5001"] = (ErrorCategory.Structural, "No entry point (Main method) found", true),
        ["NETSDK1136"] = (ErrorCategory.Structural, "OutputType mismatch", true),
        ["MSB1009"] = (ErrorCategory.Structural, "Missing project file", true),
        ["CS0246"] = (ErrorCategory.Namespace, "Type or namespace not found", false),
        ["CS0234"] = (ErrorCategory.Namespace, "Namespace does not exist", false),
        ["NU1101"] = (ErrorCategory.Dependency, "Unable to find package", false),
        ["NU1102"] = (ErrorCategory.Dependency, "Package version not found", false),
        ["CS1002"] = (ErrorCategory.Syntax, "Missing semicolon", false),
        ["CS1513"] = (ErrorCategory.Syntax, "Missing closing brace", false),
        ["CS1026"] = (ErrorCategory.Syntax, "Missing parenthesis", false),
        ["CS0103"] = (ErrorCategory.Namespace, "Name does not exist in context", false),
    };

    public ValidationResult ValidateProject(Dictionary<string, string> files)
    {
        var result = new ValidationResult { IsValid = true };
        
        // Check for .csproj file
        var csprojFile = files.Keys.FirstOrDefault(f => f.EndsWith(".csproj"));
        if (csprojFile == null)
        {
            result.Issues.Add(new ValidationIssue
            {
                Code = "VAL001",
                Message = "No .csproj file found",
                Category = ErrorCategory.Structural,
                IsCritical = true,
                SuggestedFix = "Generate a valid .csproj file with proper OutputType"
            });
            result.IsValid = false;
            result.HasCriticalErrors = true;
            return result;
        }

        var csprojContent = files[csprojFile];
        result.DetectedType = DetectProjectType(csprojContent);

        // Validate OutputType for executables
        if (!csprojContent.Contains("<OutputType>"))
        {
            if (result.DetectedType == ProjectType.Console)
            {
                result.Issues.Add(new ValidationIssue
                {
                    Code = "VAL002",
                    Message = "Missing OutputType in .csproj - executable projects require <OutputType>Exe</OutputType>",
                    File = csprojFile,
                    Category = ErrorCategory.Structural,
                    IsCritical = true,
                    SuggestedFix = "Add <OutputType>Exe</OutputType> to PropertyGroup"
                });
            }
        }

        // Check for .cs files
        var csFiles = files.Keys.Where(f => f.EndsWith(".cs")).ToList();
        if (csFiles.Count == 0)
        {
            result.Issues.Add(new ValidationIssue
            {
                Code = "VAL003",
                Message = "No C# source files found",
                Category = ErrorCategory.Structural,
                IsCritical = true,
                SuggestedFix = "Generate at least a Program.cs file"
            });
            result.IsValid = false;
            result.HasCriticalErrors = true;
            return result;
        }

        // Check for entry point (Main method) in executable projects
        if (result.DetectedType == ProjectType.Console || result.DetectedType == ProjectType.WinForms || result.DetectedType == ProjectType.WPF)
        {
            var hasMainMethod = false;
            var hasTopLevelStatements = false;
            var mainMethodCount = 0;

            foreach (var csFile in csFiles)
            {
                var content = files[csFile];
                
                // Check for traditional Main method
                if (Regex.IsMatch(content, @"static\s+(async\s+)?void\s+Main\s*\(", RegexOptions.IgnoreCase) ||
                    Regex.IsMatch(content, @"static\s+(async\s+)?Task\s+Main\s*\(", RegexOptions.IgnoreCase) ||
                    Regex.IsMatch(content, @"static\s+(async\s+)?int\s+Main\s*\(", RegexOptions.IgnoreCase))
                {
                    hasMainMethod = true;
                    mainMethodCount += Regex.Matches(content, @"static\s+(async\s+)?(void|Task|int)\s+Main\s*\(", RegexOptions.IgnoreCase).Count;
                }

                // Check for top-level statements (C# 9+) - simplified check
                if (csFile.Contains("Program.cs") && !content.Contains("class ") && !content.Contains("namespace "))
                {
                    // Could be top-level statements
                    hasTopLevelStatements = content.Trim().Length > 0;
                }
            }

            if (!hasMainMethod && !hasTopLevelStatements)
            {
                result.Issues.Add(new ValidationIssue
                {
                    Code = "VAL004",
                    Message = "No entry point found - executable projects require a Main method or top-level statements",
                    Category = ErrorCategory.Structural,
                    IsCritical = true,
                    SuggestedFix = "Add 'static void Main(string[] args)' method to Program.cs"
                });
                result.HasCriticalErrors = true;
            }

            if (mainMethodCount > 1)
            {
                result.Issues.Add(new ValidationIssue
                {
                    Code = "VAL005",
                    Message = $"Multiple entry points found ({mainMethodCount} Main methods)",
                    Category = ErrorCategory.Structural,
                    IsCritical = true,
                    SuggestedFix = "Keep only one Main method across all files"
                });
                result.HasCriticalErrors = true;
            }
        }

        // Check for empty files
        foreach (var (path, content) in files)
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                result.Issues.Add(new ValidationIssue
                {
                    Code = "VAL006",
                    Message = $"Empty file: {path}",
                    File = path,
                    Category = ErrorCategory.Structural,
                    IsCritical = path.EndsWith(".cs") || path.EndsWith(".csproj")
                });
            }
        }

        // Check that .cs files are in correct location relative to .csproj
        var csprojDir = Path.GetDirectoryName(csprojFile)?.Replace("\\", "/") ?? "";
        foreach (var csFile in csFiles)
        {
            var csDir = Path.GetDirectoryName(csFile)?.Replace("\\", "/") ?? "";
            if (!csDir.StartsWith(csprojDir))
            {
                result.Issues.Add(new ValidationIssue
                {
                    Code = "VAL007",
                    Message = $"Source file {csFile} is outside project directory {csprojDir}",
                    File = csFile,
                    Category = ErrorCategory.Structural,
                    IsCritical = false,
                    SuggestedFix = "Move source files into the project directory"
                });
            }
        }

        // VAL008: Source file auto-discovery check - ensure .cs files are included in .csproj
        // Modern SDK-style projects auto-include, but check for explicit exclusions
        if (csprojContent.Contains("<Compile Remove=") || csprojContent.Contains("<None Remove="))
        {
            // Check if any of our .cs files are explicitly excluded
            foreach (var csFile in csFiles)
            {
                var fileName = Path.GetFileName(csFile);
                var relativePath = csFile.Replace(csprojDir + "/", "");
                if (csprojContent.Contains($"<Compile Remove=\"{relativePath}\"") ||
                    csprojContent.Contains($"<Compile Remove=\"{fileName}\"") ||
                    csprojContent.Contains($"<None Remove=\"{relativePath}\""))
                {
                    result.Issues.Add(new ValidationIssue
                    {
                        Code = "VAL008",
                        Message = $"Source file {csFile} appears to be excluded from compilation",
                        File = csFile,
                        Category = ErrorCategory.Structural,
                        IsCritical = true,
                        SuggestedFix = "Remove the <Compile Remove> or <None Remove> entry from .csproj"
                    });
                    result.HasCriticalErrors = true;
                }
            }
        }

        // VAL009: Check for EnableDefaultCompileItems=false which disables auto-include
        if (csprojContent.Contains("<EnableDefaultCompileItems>false</EnableDefaultCompileItems>"))
        {
            // If auto-include is disabled, check that files are explicitly included
            var hasExplicitIncludes = csprojContent.Contains("<Compile Include=");
            if (!hasExplicitIncludes)
            {
                result.Issues.Add(new ValidationIssue
                {
                    Code = "VAL009",
                    Message = "EnableDefaultCompileItems is false but no explicit <Compile Include> entries found",
                    File = csprojFile,
                    Category = ErrorCategory.Structural,
                    IsCritical = true,
                    SuggestedFix = "Either remove EnableDefaultCompileItems=false or add <Compile Include> for each .cs file"
                });
                result.HasCriticalErrors = true;
            }
        }

        result.IsValid = !result.HasCriticalErrors && result.Issues.All(i => !i.IsCritical);
        return result;
    }

    public ProjectType DetectProjectType(string csprojContent)
    {
        if (csprojContent.Contains("UseWindowsForms") || csprojContent.Contains("WinForms"))
            return ProjectType.WinForms;
        if (csprojContent.Contains("UseWPF") || csprojContent.Contains("WPF"))
            return ProjectType.WPF;
        if (csprojContent.Contains("Microsoft.NET.Sdk.Web"))
            return ProjectType.WebApi;
        if (csprojContent.Contains("<OutputType>Library</OutputType>"))
            return ProjectType.ClassLibrary;
        if (csprojContent.Contains("<OutputType>Exe</OutputType>") || csprojContent.Contains("Microsoft.NET.Sdk"))
            return ProjectType.Console;
        return ProjectType.Unknown;
    }

    public ErrorCategory ClassifyError(string errorCode, string errorMessage)
    {
        if (KnownErrorPatterns.TryGetValue(errorCode, out var pattern))
            return pattern.Category;

        var msgLower = errorMessage.ToLower();
        if (msgLower.Contains("namespace") || msgLower.Contains("type") && msgLower.Contains("not found"))
            return ErrorCategory.Namespace;
        if (msgLower.Contains("package") || msgLower.Contains("nuget"))
            return ErrorCategory.Dependency;
        if (msgLower.Contains("main") || msgLower.Contains("entry point") || msgLower.Contains("outputtype"))
            return ErrorCategory.Structural;
        if (msgLower.Contains("semicolon") || msgLower.Contains("brace") || msgLower.Contains("syntax"))
            return ErrorCategory.Syntax;

        return ErrorCategory.Unknown;
    }

    public bool IsStructuralError(string errorCode) =>
        KnownErrorPatterns.TryGetValue(errorCode, out var p) && p.Category == ErrorCategory.Structural;

    public List<CompilerError> ParseCompilerOutput(string stdout, string stderr)
    {
        var errors = new List<CompilerError>();
        var combined = stdout + "\n" + stderr;
        
        // Pattern: file(line,col): error CS1234: message
        var regex = new Regex(@"([^(]+)\((\d+),(\d+)\):\s*(error|warning)\s+(\w+):\s*(.+)", RegexOptions.Multiline);
        
        foreach (Match match in regex.Matches(combined))
        {
            var error = new CompilerError
            {
                File = match.Groups[1].Value.Trim(),
                Line = int.TryParse(match.Groups[2].Value, out var line) ? line : 0,
                Column = int.TryParse(match.Groups[3].Value, out var col) ? col : 0,
                Severity = match.Groups[4].Value,
                Code = match.Groups[5].Value,
                Message = match.Groups[6].Value.Trim()
            };
            error.Category = ClassifyError(error.Code, error.Message);
            errors.Add(error);
        }

        // Also catch simpler error patterns
        var simpleRegex = new Regex(@"error\s+(\w+):\s*(.+)", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        foreach (Match match in simpleRegex.Matches(combined))
        {
            if (!errors.Any(e => e.Code == match.Groups[1].Value))
            {
                var error = new CompilerError
                {
                    Code = match.Groups[1].Value,
                    Message = match.Groups[2].Value.Trim(),
                    Severity = "error"
                };
                error.Category = ClassifyError(error.Code, error.Message);
                errors.Add(error);
            }
        }

        return errors;
    }
}

// ============ FALLBACK TEMPLATES ============
public class FallbackTemplateService
{
    public Dictionary<string, string> GetMinimalTemplate(ProjectType type, string projectName = "MyApp")
    {
        return type switch
        {
            ProjectType.Console => GetConsoleTemplate(projectName),
            ProjectType.WinForms => GetWinFormsTemplate(projectName),
            ProjectType.WebApi => GetWebApiTemplate(projectName),
            ProjectType.ClassLibrary => GetClassLibraryTemplate(projectName),
            _ => GetConsoleTemplate(projectName)
        };
    }

    private Dictionary<string, string> GetConsoleTemplate(string name)
    {
        return new Dictionary<string, string>
        {
            [$"{name}/{name}.csproj"] = $@"<Project Sdk=""Microsoft.NET.Sdk"">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
</Project>",
            [$"{name}/Program.cs"] = "// Minimal console application - recovered from build failure\n" +
                                    "using System;\n\n" +
                                    "namespace MyApp\n" +
                                    "{\n" +
                                    "    class Program\n" +
                                    "    {\n" +
                                    "        static void Main(string[] args)\n" +
                                    "        {\n" +
                                    "            Console.WriteLine(\"WARNING: This is a recovered minimal console template.\");\n" +
                                    "            Console.WriteLine(\"The original generated project failed to build after multiple automatic fix attempts.\");\n" +
                                    "            Console.WriteLine(\"Export the project and inspect the _codegen_diagnostics folder for detailed compiler errors and fix history.\");\n" +
                                    "        }\n" +
                                    "    }\n" +
                                    "}"
        };
    }

    private Dictionary<string, string> GetWinFormsTemplate(string name)
    {
        return new Dictionary<string, string>
        {
            [$"{name}/{name}.csproj"] = $@"<Project Sdk=""Microsoft.NET.Sdk"">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net8.0-windows</TargetFramework>
    <Nullable>enable</Nullable>
    <UseWindowsForms>true</UseWindowsForms>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
</Project>",
            [$"{name}/Program.cs"] = @"// Minimal WinForms application - recovered from build failure
using System;
using System.Windows.Forms;

namespace MyApp
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            ApplicationConfiguration.Initialize();
            Application.Run(new MainForm());
        }
    }
}",
            [$"{name}/MainForm.cs"] = @"using System.Windows.Forms;

namespace MyApp
{
    public class MainForm : Form
    {
        public MainForm()
        {
            Text = ""My Application - Recovered Template"";
            Width = 400;
            Height = 300;
            StartPosition = FormStartPosition.CenterScreen;
            
            var label = new Label
            {
                Text = ""This is a minimal WinForms template.\nRecovered after build failures."",
                Dock = DockStyle.Fill,
                TextAlign = System.Drawing.ContentAlignment.MiddleCenter
            };
            Controls.Add(label);
        }
    }
}"
        };
    }

    private Dictionary<string, string> GetWebApiTemplate(string name)
    {
        return new Dictionary<string, string>
        {
            [$"{name}/{name}.csproj"] = $@"<Project Sdk=""Microsoft.NET.Sdk.Web"">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
</Project>",
            [$"{name}/Program.cs"] = "// Minimal Web API - recovered from build failure\n" +
                                    "var builder = WebApplication.CreateBuilder(args);\n" +
                                    "var app = builder.Build();\n\n" +
                                    "app.MapGet(\"/\", () => \"Recovered minimal API template after repeated build failures. See _codegen_diagnostics in the export for full error details.\");\n" +
                                    "app.MapGet(\"/health\", () => new { status = \"healthy\", message = \"Recovered template\" });\n\n" +
                                    "app.Run();"
        };
    }

    private Dictionary<string, string> GetClassLibraryTemplate(string name)
    {
        return new Dictionary<string, string>
        {
            [$"{name}/{name}.csproj"] = $@"<Project Sdk=""Microsoft.NET.Sdk"">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
</Project>",
            [$"{name}/Class1.cs"] = @"// Minimal class library - recovered from build failure
namespace MyApp
{
    public class Class1
    {
        public string GetMessage() => ""Hello from recovered template!"";
    }
}"
        };
    }
}

// ============ MYSQL JOB STORE ============
public class JobStore
{
    private readonly string _connectionString;
    private readonly ConcurrentDictionary<string, Job> _cache = new();

    public JobStore(MySqlConnectionString connStr)
    {
        _connectionString = connStr.Value;
    }

    public async Task InitializeDatabaseAsync()
    {
        var connStrWithoutDb = _connectionString.Replace("Database=codegen_db;", "");
        try
        {
            using var conn = new MySqlConnection(connStrWithoutDb);
            await conn.OpenAsync();
            await conn.ExecuteAsync("CREATE DATABASE IF NOT EXISTS codegen_db CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;");
            Console.WriteLine("✅ Database 'codegen_db' ready");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"⚠️ Could not create database: {ex.Message}");
            Console.WriteLine("📝 Using in-memory storage as fallback");
            return;
        }

        try
        {
            using var conn = new MySqlConnection(_connectionString);
            await conn.OpenAsync();
            await conn.ExecuteAsync(@"
                CREATE TABLE IF NOT EXISTS jobs (
                    id VARCHAR(36) PRIMARY KEY,
                    prompt TEXT NOT NULL,
                    framework VARCHAR(100),
                    parent_job_id VARCHAR(36),
                    original_prompt TEXT,
                    status VARCHAR(20) NOT NULL DEFAULT 'Pending',
                    files LONGTEXT,
                    logs LONGTEXT,
                    current_agent VARCHAR(50),
                    current_task VARCHAR(255),
                    error TEXT,
                    build_passed BOOLEAN DEFAULT FALSE,
                    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
                    completed_at DATETIME
                ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
            ");
            
            // Add build_passed column if it doesn't exist (for existing databases)
            try
            {
                await conn.ExecuteAsync(@"
                    ALTER TABLE jobs ADD COLUMN build_passed BOOLEAN DEFAULT FALSE;
                ");
                Console.WriteLine("✅ Added build_passed column to jobs table");
            }
            catch
            {
                // Column already exists, ignore
            }
            
            Console.WriteLine("✅ Jobs table ready");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"⚠️ Could not create tables: {ex.Message}");
        }
    }

    public async Task AddAsync(Job job)
    {
        _cache[job.Id] = job;
        try
        {
            using var conn = new MySqlConnection(_connectionString);
            await conn.OpenAsync();
            await conn.ExecuteAsync(@"
                INSERT INTO jobs (id, prompt, framework, parent_job_id, original_prompt, status, files, logs, build_passed, created_at)
                VALUES (@Id, @Prompt, @Framework, @ParentJobId, @OriginalPrompt, @Status, @FilesJson, @LogsJson, @BuildPassed, @CreatedAt)",
                new
                {
                    job.Id, job.Prompt, job.Framework, job.ParentJobId, job.OriginalPrompt,
                    Status = job.Status.ToString(),
                    FilesJson = JsonSerializer.Serialize(job.Files),
                    LogsJson = JsonSerializer.Serialize(job.Logs),
                    job.BuildPassed,
                    job.CreatedAt
                });
        }
        catch (Exception ex) { Console.WriteLine($"DB Insert error: {ex.Message}"); }
    }

    public void Add(Job job)
    {
        _cache[job.Id] = job;
        _ = Task.Run(async () => await AddAsync(job));
    }

    public Job? Get(string id) => _cache.TryGetValue(id, out var job) ? job : null;

    public void Update(string id, Action<Job> update)
    {
        if (_cache.TryGetValue(id, out var job))
        {
            update(job);
            _ = Task.Run(async () => await SaveAsync(job));
        }
    }

    private async Task SaveAsync(Job job)
    {
        try
        {
            using var conn = new MySqlConnection(_connectionString);
            await conn.OpenAsync();
            await conn.ExecuteAsync(@"
                UPDATE jobs SET status=@Status, files=@FilesJson, logs=@LogsJson, current_agent=@CurrentAgent,
                current_task=@CurrentTask, error=@Error, build_passed=@BuildPassed, completed_at=@CompletedAt WHERE id=@Id",
                new
                {
                    job.Id, Status = job.Status.ToString(),
                    FilesJson = JsonSerializer.Serialize(job.Files),
                    LogsJson = JsonSerializer.Serialize(job.Logs),
                    job.CurrentAgent, job.CurrentTask, job.Error, job.BuildPassed, job.CompletedAt
                });
        }
        catch (Exception ex) { Console.WriteLine($"DB Update error: {ex.Message}"); }
    }

    public List<Job> GetAll(int skip = 0, int limit = 20) =>
        _cache.Values.OrderByDescending(j => j.CreatedAt).Skip(skip).Take(limit).ToList();
}

// ============ MODELS ============
public class Job
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Prompt { get; set; } = "";
    public string? Framework { get; set; }
    public string? ParentJobId { get; set; }
    public string? OriginalPrompt { get; set; }
    public JobStatus Status { get; set; } = JobStatus.Pending;
    public List<string> TaskIds { get; set; } = new();
    public Dictionary<string, string> Files { get; set; } = new();
    public List<string> Logs { get; set; } = new();
    public string? CurrentAgent { get; set; }
    public string? CurrentTask { get; set; }
    public string? Error { get; set; }
    public bool BuildPassed { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
}

public class FileTask
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string JobId { get; set; } = "";
    public string FilePath { get; set; } = "";
    public string Description { get; set; } = "";
    public List<string> Dependencies { get; set; } = new();
    public TaskStatus Status { get; set; } = TaskStatus.Queued;
    public string? Content { get; set; }
    public string? Error { get; set; }
}

public class JobCreateRequest { public string Prompt { get; set; } = ""; public string? Framework { get; set; } }
public class ExtendRequest { public string Prompt { get; set; } = ""; }
public class ExecuteJobRequest { public string? EntryFile { get; set; } }

public class ExecutionResult
{
    public bool Success { get; set; }
    public string Output { get; set; } = "";
    public string? Error { get; set; }
    public string ExecutionType { get; set; } = "console";
    public bool IsInteractive { get; set; }
    public bool BuildPassed { get; set; }
    public List<CompilerError> CompilerErrors { get; set; } = new();
    public string RawStdout { get; set; } = "";
    public string RawStderr { get; set; } = "";
}

public class TaskCreate
{
    [JsonPropertyName("file_path")] public string FilePath { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("dependencies")] public List<string>? Dependencies { get; set; }
}

public class FixPlan
{
    [JsonPropertyName("strategy")] public string Strategy { get; set; } = "fix_source";
    [JsonPropertyName("reason")] public string Reason { get; set; } = "";
    [JsonPropertyName("files_to_modify")] public List<string> FilesToModify { get; set; } = new();
    [JsonPropertyName("specific_fixes")] public List<SpecificFix> SpecificFixes { get; set; } = new();
    public bool RequiresLlm { get; set; } = true;
    public ErrorCategory PrimaryErrorCategory { get; set; } = ErrorCategory.Unknown;
}

public class SpecificFix
{
    [JsonPropertyName("file")] public string File { get; set; } = "";
    [JsonPropertyName("action")] public string Action { get; set; } = "";
    [JsonPropertyName("details")] public string Details { get; set; } = "";
}

// ============ TASK QUEUE SERVICE ============
public class TaskQueueService
{
    private readonly Dictionary<string, Queue<FileTask>> _queues = new();
    private readonly Dictionary<string, FileTask> _tasks = new();
    private readonly object _lock = new();

    public void CreateQueue(string jobId) { lock (_lock) { if (!_queues.ContainsKey(jobId)) _queues[jobId] = new Queue<FileTask>(); } }
    public void AddTask(FileTask task) { lock (_lock) { if (!_queues.ContainsKey(task.JobId)) CreateQueue(task.JobId); _tasks[task.Id] = task; _queues[task.JobId].Enqueue(task); } }
    public FileTask? GetNextTask(string jobId) { lock (_lock) { return _queues.TryGetValue(jobId, out var q) && q.Count > 0 ? q.Dequeue() : null; } }
    public bool IsEmpty(string jobId) { lock (_lock) { return !_queues.ContainsKey(jobId) || _queues[jobId].Count == 0; } }
    public void Cleanup(string jobId) { lock (_lock) { _queues.Remove(jobId); foreach (var id in _tasks.Where(x => x.Value.JobId == jobId).Select(x => x.Key).ToList()) _tasks.Remove(id); } }
}

// ============ ARTIFACT STORE ============
public class ArtifactStore
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, string>> _artifacts = new();
    private readonly ConcurrentDictionary<string, ExportDiagnostics> _exportDiagnostics = new();

    public void StoreFile(string jobId, string filePath, string content)
    {
        if (!_artifacts.ContainsKey(jobId)) _artifacts[jobId] = new ConcurrentDictionary<string, string>();
        _artifacts[jobId][filePath] = content;
    }

    public string? GetFile(string jobId, string filePath) =>
        _artifacts.TryGetValue(jobId, out var files) && files.TryGetValue(filePath, out var c) ? c : null;

    public Dictionary<string, string> GetAllFiles(string jobId) =>
        _artifacts.TryGetValue(jobId, out var files) ? new Dictionary<string, string>(files) : new();

    public void SetExportDiagnostics(string jobId, ExportDiagnostics diagnostics) =>
        _exportDiagnostics[jobId] = diagnostics;

    public ExportDiagnostics? GetExportDiagnostics(string jobId) =>
        _exportDiagnostics.TryGetValue(jobId, out var d) ? d : null;

    public void Cleanup(string jobId)
    {
        _artifacts.TryRemove(jobId, out _);
        _exportDiagnostics.TryRemove(jobId, out _);
    }
}

public class ExportDiagnostics
{
    public bool BuildPassed { get; set; }
    public List<BuildDiagnostics> BuildAttempts { get; set; } = new();
    public List<CompilerError> LastErrors { get; set; } = new();
    public string LastCompilerOutput { get; set; } = "";
    public List<string> FixAttemptLog { get; set; } = new();
}

// ============ LLM CLIENT ============
public class LlmClient
{
    private readonly string _ollamaUrl;
    private readonly string? _emergentKey;
    private readonly HttpClient _httpClient;
    private bool? _ollamaAvailable;
    private string? _detectedModel;
    private List<string> _availableModels = new();

    private const string EmergentProxyUrl = "https://integrations.emergentagent.com/llm/chat/completions";
    private static readonly string[] PreferredCodeModels = new[]
    {
        "deepseek-coder", "codellama", "starcoder", "wizardcoder", "phind-codellama",
        "codegemma", "codestral", "qwen2.5-coder", "granite-code",
        "llama3", "llama2", "mistral", "mixtral", "gemma", "phi", "qwen"
    };

    public LlmClient()
    {
        _ollamaUrl = Environment.GetEnvironmentVariable("OLLAMA_URL") ?? "http://localhost:11434";
        _emergentKey = Environment.GetEnvironmentVariable("EMERGENT_LLM_KEY");
        _httpClient = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
    }

    public string? DetectedModel => _detectedModel;
    public List<string> AvailableModels => _availableModels;
    public bool HasFallback => !string.IsNullOrEmpty(_emergentKey);

    public async Task<bool> CheckOllamaAvailable()
    {
        if (_ollamaAvailable.HasValue) return _ollamaAvailable.Value;
        try
        {
            var response = await _httpClient.GetAsync($"{_ollamaUrl}/api/tags");
            if (response.IsSuccessStatusCode)
            {
                var json = await response.Content.ReadFromJsonAsync<JsonElement>();
                _availableModels = new List<string>();
                if (json.TryGetProperty("models", out var models))
                    foreach (var model in models.EnumerateArray())
                        if (model.TryGetProperty("name", out var name))
                            _availableModels.Add(name.GetString() ?? "");

                _detectedModel = SelectBestModel(_availableModels);
                _ollamaAvailable = !string.IsNullOrEmpty(_detectedModel);

                if (_ollamaAvailable == true)
                {
                    Console.WriteLine($"🤖 Ollama detected with {_availableModels.Count} model(s)");
                    Console.WriteLine($"📦 Available: {string.Join(", ", _availableModels)}");
                    Console.WriteLine($"✅ Selected: {_detectedModel}");
                }
            }
            else _ollamaAvailable = false;
        }
        catch { _ollamaAvailable = false; }
        return _ollamaAvailable ?? false;
    }

    private string? SelectBestModel(List<string> models)
    {
        if (models.Count == 0) return null;
        foreach (var preferred in PreferredCodeModels)
        {
            var match = models.FirstOrDefault(m => m.ToLower().Contains(preferred.ToLower()));
            if (match != null) return match;
        }
        return models.FirstOrDefault();
    }

    public async Task<string> GenerateAsync(string prompt, string system = "")
    {
        if (await CheckOllamaAvailable() && !string.IsNullOrEmpty(_detectedModel))
            return await OllamaGenerateAsync(prompt, system);
        if (!string.IsNullOrEmpty(_emergentKey))
            return await EmergentGenerateAsync(prompt, system);
        throw new Exception("No LLM available. Install Ollama or set EMERGENT_LLM_KEY");
    }

    private async Task<string> OllamaGenerateAsync(string prompt, string system)
    {
        var payload = new { model = _detectedModel, prompt, system, stream = false };
        var response = await _httpClient.PostAsJsonAsync($"{_ollamaUrl}/api/generate", payload);
        
        if (!response.IsSuccessStatusCode)
        {
            var errorText = await response.Content.ReadAsStringAsync();
            throw new Exception($"Ollama error ({response.StatusCode}): {errorText}");
        }
        
        var responseText = await response.Content.ReadAsStringAsync();
        try
        {
            var result = JsonSerializer.Deserialize<JsonElement>(responseText);
            return result.GetProperty("response").GetString() ?? "";
        }
        catch (JsonException ex)
        {
            Console.WriteLine($"⚠️ Ollama response parse error: {ex.Message}");
            throw new Exception($"Invalid response from Ollama: {responseText[..Math.Min(200, responseText.Length)]}");
        }
    }

    private async Task<string> EmergentGenerateAsync(string prompt, string system)
    {
        var payload = new
        {
            model = "gpt-4o",
            messages = new object[]
            {
                new { role = "system", content = string.IsNullOrEmpty(system) ? "You are an expert code generator." : system },
                new { role = "user", content = prompt }
            },
            max_tokens = 4096
        };
        var request = new HttpRequestMessage(HttpMethod.Post, EmergentProxyUrl);
        request.Headers.Add("Authorization", $"Bearer {_emergentKey}");
        request.Content = JsonContent.Create(payload);

        var response = await _httpClient.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            var errorBody = await response.Content.ReadAsStringAsync();
            throw new Exception($"Emergent LLM error ({response.StatusCode}): {errorBody}");
        }

        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        return result.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
    }
}

// ============ CODE EXECUTION SERVICE ============
public class CodeExecutionService
{
    private readonly ArtifactStore _artifactStore;
    private readonly ProjectValidator _validator;
    private readonly BuildDiagnosticsStore _diagnosticsStore;

    public CodeExecutionService(ArtifactStore artifactStore, ProjectValidator validator, BuildDiagnosticsStore diagnosticsStore)
    {
        _artifactStore = artifactStore;
        _validator = validator;
        _diagnosticsStore = diagnosticsStore;
    }

    public async Task<ExecutionResult> ExecuteAsync(string jobId, string? entryFile = null)
    {
        var files = _artifactStore.GetAllFiles(jobId);
        if (files.Count == 0)
            return new ExecutionResult { Success = false, Error = "No files to execute" };

        // If caller specified an explicit entry file, respect its extension
        if (!string.IsNullOrEmpty(entryFile) && files.ContainsKey(entryFile))
        {
            var lower = entryFile.ToLowerInvariant();
            if (lower.EndsWith(".html") || lower.EndsWith(".htm"))
                return await ExecuteWebProjectAsync(jobId, files, entryFile);
            if (lower.EndsWith(".js"))
                return await ExecuteJavaScriptAsync(jobId, files, entryFile);
            if (lower.EndsWith(".py"))
                return await ExecutePythonAsync(jobId, files, entryFile);
            if (lower.EndsWith(".csproj"))
                return await ExecuteCSharpAsync(jobId, files);
        }

        var hasCsproj = files.Keys.Any(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase));
        var hasJs = files.Keys.Any(f => f.EndsWith(".js", StringComparison.OrdinalIgnoreCase));
        var hasHtml = files.Keys.Any(f => f.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".htm", StringComparison.OrdinalIgnoreCase));
        var hasPython = files.Keys.Any(f => f.EndsWith(".py", StringComparison.OrdinalIgnoreCase));

        // If this looks like a static web project, prefer web execution over C# console output
        if (hasHtml)
        {
            var csCount = files.Keys.Count(f =>
                f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ||
                f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ||
                f.EndsWith(".sln", StringComparison.OrdinalIgnoreCase));
            var webCount = files.Keys.Count(f =>
                f.EndsWith(".html", StringComparison.OrdinalIgnoreCase) ||
                f.EndsWith(".htm", StringComparison.OrdinalIgnoreCase) ||
                f.EndsWith(".css", StringComparison.OrdinalIgnoreCase) ||
                f.EndsWith(".js", StringComparison.OrdinalIgnoreCase));

            if (!hasCsproj || webCount >= csCount)
                return await ExecuteWebProjectAsync(jobId, files, null);
        }

        if (hasCsproj)
            return await ExecuteCSharpAsync(jobId, files);

        if (hasJs)
            return await ExecuteJavaScriptAsync(jobId, files, entryFile);

        if (hasPython)
            return await ExecutePythonAsync(jobId, files, entryFile);

        return new ExecutionResult { Success = false, Error = "Unknown project type" };
    }

    private async Task<ExecutionResult> ExecuteCSharpAsync(string jobId, Dictionary<string, string> files)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"codegen_{jobId}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            foreach (var (path, content) in files)
            {
                var fullPath = Path.Combine(tempDir, path);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                await File.WriteAllTextAsync(fullPath, content);
            }

            var csprojFile = files.Keys.First(f => f.EndsWith(".csproj"));
            var csprojPath = Path.Combine(tempDir, csprojFile);
            var projectDir = Path.GetDirectoryName(csprojPath) ?? tempDir;
            var csprojContent = files[csprojFile];

            bool isWindowsUI = csprojContent.Contains("WinForms") || csprojContent.Contains("WPF") ||
                               csprojContent.Contains("UseWindowsForms") || csprojContent.Contains("WindowsDesktop");
            bool isLibrary = csprojContent.Contains("<OutputType>Library</OutputType>");

            // Run build with full output capture
            var buildResult = await RunProcessWithFullOutputAsync("dotnet", $"build \"{csprojPath}\" -c Release -v normal", projectDir, 120);
            
            // Parse compiler errors
            var compilerErrors = _validator.ParseCompilerOutput(buildResult.Stdout, buildResult.Stderr);
            
            // Store diagnostics
            var diagnostics = new BuildDiagnostics
            {
                JobId = jobId,
                AttemptNumber = _diagnosticsStore.GetAll(jobId).Count + 1,
                BuildSuccess = buildResult.ExitCode == 0,
                RawStdout = buildResult.Stdout,
                RawStderr = buildResult.Stderr,
                Errors = compilerErrors,
                ErrorCount = compilerErrors.Count(e => e.Severity == "error"),
                WarningCount = compilerErrors.Count(e => e.Severity == "warning")
            };
            
            // Categorize errors
            foreach (var cat in Enum.GetValues<ErrorCategory>())
            {
                var count = compilerErrors.Count(e => e.Category == cat && e.Severity == "error");
                if (count > 0) diagnostics.ErrorsByCategory[cat] = count;
            }
            
            _diagnosticsStore.Store(jobId, diagnostics);

            if (buildResult.ExitCode != 0)
            {
                var fullError = $"Build failed with {diagnostics.ErrorCount} error(s):\n\n";
                fullError += "=== COMPILER OUTPUT ===\n";
                fullError += buildResult.Stdout;
                if (!string.IsNullOrEmpty(buildResult.Stderr))
                    fullError += "\n=== STDERR ===\n" + buildResult.Stderr;
                
                return new ExecutionResult 
                { 
                    Success = false, 
                    Output = buildResult.Stdout, 
                    Error = fullError,
                    BuildPassed = false,
                    CompilerErrors = compilerErrors,
                    RawStdout = buildResult.Stdout,
                    RawStderr = buildResult.Stderr
                };
            }

            // Build succeeded
            if (isWindowsUI)
                return new ExecutionResult 
                { 
                    Success = true, 
                    Output = buildResult.Stdout + "\n\n✅ Windows UI app built successfully!", 
                    ExecutionType = "desktop",
                    BuildPassed = true,
                    RawStdout = buildResult.Stdout
                };

            if (isLibrary)
                return new ExecutionResult 
                { 
                    Success = true, 
                    Output = buildResult.Stdout + "\n\n✅ Class library built successfully!", 
                    ExecutionType = "library",
                    BuildPassed = true,
                    RawStdout = buildResult.Stdout
                };

            // Try to run executable
            var programFile = files.Keys.FirstOrDefault(f => f.Contains("Program") && f.EndsWith(".cs"));
            var isInteractive = programFile != null && files.GetValueOrDefault(programFile, "").Contains("Console.ReadLine");

            try
            {
                var runResult = await RunProcessWithFullOutputAsync("dotnet", $"run --project \"{csprojPath}\" --no-build -c Release", projectDir, isInteractive ? 5 : 30);
                
                return new ExecutionResult 
                { 
                    Success = runResult.ExitCode == 0, 
                    Output = runResult.Stdout, 
                    Error = runResult.ExitCode != 0 ? runResult.Stderr : null, 
                    IsInteractive = isInteractive,
                    BuildPassed = true,
                    ExecutionType = "console",
                    RawStdout = runResult.Stdout,
                    RawStderr = runResult.Stderr
                };
            }
            catch (TimeoutException)
            {
                return isInteractive
                    ? new ExecutionResult { Success = true, Output = "Program started (interactive mode)", IsInteractive = true, BuildPassed = true }
                    : new ExecutionResult { Success = false, Error = "Execution timed out", BuildPassed = true };
            }
        }
        finally { try { Directory.Delete(tempDir, true); } catch { } }
    }

    private Task<ExecutionResult> ExecuteWebProjectAsync(string jobId, Dictionary<string, string> files, string? entryFile)
    {
        var htmlFile = entryFile;
        if (string.IsNullOrEmpty(htmlFile))
        {
            htmlFile = files.Keys.FirstOrDefault(f =>
                f.EndsWith(".html", StringComparison.OrdinalIgnoreCase) ||
                f.EndsWith(".htm", StringComparison.OrdinalIgnoreCase));
        }

        var jsFiles = files.Keys
            .Where(f => f.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f)
            .ToList();
        var cssFiles = files.Keys
            .Where(f => f.EndsWith(".css", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f)
            .ToList();

        var sb = new StringBuilder();
        sb.AppendLine("Static web project generated.");
        if (!string.IsNullOrEmpty(htmlFile))
            sb.AppendLine($"Main HTML file: {htmlFile}");
        if (cssFiles.Count > 0)
            sb.AppendLine($"CSS files: {string.Join(", ", cssFiles)}");
        if (jsFiles.Count > 0)
            sb.AppendLine($"JavaScript files: {string.Join(", ", jsFiles)}");

        sb.AppendLine();
        sb.AppendLine("To run this project:");
        if (!string.IsNullOrEmpty(htmlFile))
        {
            sb.AppendLine($"1. Export/download the files.");
            sb.AppendLine($"2. Open '{htmlFile}' in your web browser.");
            sb.AppendLine("3. Ensure all referenced CSS and JS files are in the same relative paths.");
        }
        else
        {
            sb.AppendLine("1. Export/download the files.");
            sb.AppendLine("2. Open the main HTML file in your web browser.");
        }

        var output = sb.ToString();

        return Task.FromResult(new ExecutionResult
        {
            Success = true,
            Output = output,
            Error = null,
            ExecutionType = "web",
            IsInteractive = false,
            BuildPassed = true,
            CompilerErrors = new List<CompilerError>(),
            RawStdout = output,
            RawStderr = string.Empty
        });
    }

    private async Task<ExecutionResult> ExecutePythonAsync(string jobId, Dictionary<string, string> files, string? entryFile)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"codegen_{jobId}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            foreach (var (path, content) in files)
            {
                var fullPath = Path.Combine(tempDir, path);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                await File.WriteAllTextAsync(fullPath, content);
            }

            var entry = entryFile ?? files.Keys.FirstOrDefault(f =>
                f.Equals("main.py", StringComparison.OrdinalIgnoreCase) ||
                f.Equals("app.py", StringComparison.OrdinalIgnoreCase) ||
                f.EndsWith(".py", StringComparison.OrdinalIgnoreCase));
            if (entry == null) return new ExecutionResult { Success = false, Error = "No Python entry file found" };

            var result = await RunProcessWithFullOutputAsync("python", Path.Combine(tempDir, entry), tempDir, 60);
            return new ExecutionResult
            {
                Success = result.ExitCode == 0,
                Output = result.Stdout,
                Error = result.ExitCode != 0 ? result.Stderr : null,
                ExecutionType = "python",
                BuildPassed = true,
                RawStdout = result.Stdout,
                RawStderr = result.Stderr
            };
        }
        finally { try { Directory.Delete(tempDir, true); } catch { } }
    }

    private async Task<ExecutionResult> ExecuteJavaScriptAsync(string jobId, Dictionary<string, string> files, string? entryFile)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"codegen_{jobId}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            foreach (var (path, content) in files)
            {
                var fullPath = Path.Combine(tempDir, path);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                await File.WriteAllTextAsync(fullPath, content);
            }

            var entry = entryFile ?? files.Keys.FirstOrDefault(f => f == "index.js" || f.EndsWith(".js"));
            if (entry == null) return new ExecutionResult { Success = false, Error = "No JS entry file found" };

            var result = await RunProcessWithFullOutputAsync("node", Path.Combine(tempDir, entry), tempDir, 30);
            return new ExecutionResult 
            { 
                Success = result.ExitCode == 0, 
                Output = result.Stdout, 
                Error = result.ExitCode != 0 ? result.Stderr : null,
                ExecutionType = "node",
                BuildPassed = true,
                RawStdout = result.Stdout,
                RawStderr = result.Stderr
            };
        }
        finally { try { Directory.Delete(tempDir, true); } catch { } }
    }

    private async Task<(int ExitCode, string Stdout, string Stderr)> RunProcessWithFullOutputAsync(string fileName, string arguments, string workingDir, int timeoutSeconds)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName, 
            Arguments = arguments, 
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true, 
            RedirectStandardError = true, 
            UseShellExecute = false, 
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = psi };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        process.OutputDataReceived += (s, e) => { if (e.Data != null) stdout.AppendLine(e.Data); };
        process.ErrorDataReceived += (s, e) => { if (e.Data != null) stderr.AppendLine(e.Data); };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        if (!await Task.Run(() => process.WaitForExit(timeoutSeconds * 1000)))
        {
            process.Kill();
            throw new TimeoutException();
        }

        return (process.ExitCode, stdout.ToString(), stderr.ToString());
    }
}

// ============ PLANNER AGENT ============
public class PlannerAgent
{
    private readonly LlmClient _llm;
    private readonly WebSocketManager _ws;
    private readonly ProjectValidator _validator;

    private const string SystemPrompt = @"You are a Project Planner. Output ONLY a JSON array of file tasks.

RULES:
1. Output ONLY JSON - no explanations, no code, no markdown
2. Format: [{""file_path"": ""path/to/file.ext"", ""description"": ""..."", ""dependencies"": []}]
3. For C# projects, include .csproj and Program.cs.
4. For Web projects, include index.html (and optionally styles.css, script.js).
5. If the user asks for a SINGLE FILE, only output ONE task for that file.
6. Detect the project type from the prompt.

Example for a calculator app (C#):
[{""file_path"": ""Calculator/Calculator.csproj"", ""description"": ""Project file"", ""dependencies"": []}, {""file_path"": ""Calculator/Program.cs"", ""description"": ""Calculator logic"", ""dependencies"": [""Calculator/Calculator.csproj""]}]

Example for a calculator app (Web Single File):
[{""file_path"": ""index.html"", ""description"": ""Complete calculator in one file"", ""dependencies"": []}]

Output ONLY the JSON array:";

    public PlannerAgent(LlmClient llm, WebSocketManager ws, ProjectValidator validator) 
    { 
        _llm = llm; 
        _ws = ws; 
        _validator = validator;
    }

    public async Task<List<TaskCreate>> PlanAsync(string prompt, string jobId)
    {
        await _ws.SendToJobAsync(jobId, new { type = "agent_status", agent = "planner", status = "active", message = "Planning project structure..." });
        try
        {
            // Extract a project name from the prompt
            var projectName = ExtractProjectName(prompt);
            
            var response = await _llm.GenerateAsync($"Create JSON task list for: {prompt}", SystemPrompt);
            response = CleanJson(response);
            
            List<TaskCreate>? tasks = null;
            
            // Try to parse JSON
            try
            {
                tasks = JsonSerializer.Deserialize<List<TaskCreate>>(response);
            }
            catch (JsonException)
            {
                // Try to extract JSON from response
                var jsonStart = response.IndexOf('[');
                var jsonEnd = response.LastIndexOf(']');
                if (jsonStart >= 0 && jsonEnd > jsonStart)
                {
                    try
                    {
                        var jsonPart = response.Substring(jsonStart, jsonEnd - jsonStart + 1);
                        tasks = JsonSerializer.Deserialize<List<TaskCreate>>(jsonPart);
                    }
                    catch { }
                }
            }
            
            // FALLBACK: If LLM didn't return valid JSON, create default plan
            if (tasks == null || tasks.Count == 0)
            {
                Console.WriteLine($"⚠️ LLM didn't return valid JSON, using default plan for: {projectName}");
                tasks = CreateDefaultPlan(projectName, prompt);
            }

            // Ensure we have required files for executable projects
            tasks = EnsureRequiredFiles(tasks);
            // Ensure we have at least one basic test file
            tasks = EnsureBasicTests(tasks, projectName);

            await _ws.SendToJobAsync(jobId, new { type = "agent_status", agent = "planner", status = "completed", message = $"Created {tasks.Count} tasks" });
            return tasks;
        }
        catch (Exception ex)
        {
            await _ws.SendToJobAsync(jobId, new { type = "agent_status", agent = "planner", status = "error", message = ex.Message });
            throw;
        }
    }

    private string ExtractProjectName(string prompt)
    {
        // Try to extract a meaningful project name from the prompt
        var words = prompt.ToLower();
        
        if (words.Contains("calculator")) return "Calculator";
        if (words.Contains("todo")) return "TodoApp";
        if (words.Contains("game") || words.Contains("guess")) return "Game";
        if (words.Contains("quiz")) return "Quiz";
        if (words.Contains("converter")) return "Converter";
        if (words.Contains("rock") && words.Contains("paper")) return "RockPaperScissors";
        if (words.Contains("chat")) return "ChatApp";
        if (words.Contains("note")) return "NotesApp";
        
        // Default: extract first noun-like word
        var match = Regex.Match(prompt, @"\b([A-Z][a-z]+)\b");
        if (match.Success) return match.Groups[1].Value + "App";
        
        return "MyApp";
    }

    private List<TaskCreate> CreateDefaultPlan(string projectName, string prompt)
    {
        return new List<TaskCreate>
        {
            new TaskCreate
            {
                FilePath = $"{projectName}/{projectName}.csproj",
                Description = "C# project file with OutputType Exe",
                Dependencies = new List<string>()
            },
            new TaskCreate
            {
                FilePath = $"{projectName}/Program.cs",
                Description = $"Main program implementing: {prompt}",
                Dependencies = new List<string> { $"{projectName}/{projectName}.csproj" }
            }
        };
    }

    private List<TaskCreate> EnsureRequiredFiles(List<TaskCreate> tasks)
    {
        var hasCsproj = tasks.Any(t => t.FilePath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase));
        var hasHtml = tasks.Any(t => t.FilePath.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || t.FilePath.EndsWith(".htm", StringComparison.OrdinalIgnoreCase));
        var hasJs = tasks.Any(t => t.FilePath.EndsWith(".js", StringComparison.OrdinalIgnoreCase));
        var hasPy = tasks.Any(t => t.FilePath.EndsWith(".py", StringComparison.OrdinalIgnoreCase));

        // If it's clearly a web project or python/js, don't force C# files
        if (hasHtml || (hasJs && !hasCsproj) || hasPy)
        {
            return tasks;
        }

        var hasProgramCs = tasks.Any(t => t.FilePath.Contains("Program") && t.FilePath.EndsWith(".cs"));

        if (!hasCsproj)
        {
            tasks.Insert(0, new TaskCreate 
            { 
                FilePath = "MyApp/MyApp.csproj", 
                Description = "Project file with OutputType Exe for console application",
                Dependencies = new List<string>()
            });
        }

        if (!hasProgramCs)
        {
            var csprojPath = tasks.FirstOrDefault(t => t.FilePath.EndsWith(".csproj"))?.FilePath ?? "MyApp/MyApp.csproj";
            var projectDir = Path.GetDirectoryName(csprojPath)?.Replace("\\", "/") ?? "MyApp";
            
            tasks.Add(new TaskCreate 
            { 
                FilePath = $"{projectDir}/Program.cs", 
                Description = "Main entry point with static void Main method",
                Dependencies = new List<string> { csprojPath }
            });
        }

        return tasks;
    }

    private List<TaskCreate> EnsureBasicTests(List<TaskCreate> tasks, string projectName)
    {
        // If planner already created tests, respect them
        var hasTests = tasks.Any(t =>
            t.FilePath.Contains("Tests/", StringComparison.OrdinalIgnoreCase) ||
            t.FilePath.Contains("Test.cs", StringComparison.OrdinalIgnoreCase));

        if (hasTests)
            return tasks;

        var csprojPath = tasks.FirstOrDefault(t => t.FilePath.EndsWith(".csproj"))?.FilePath
                         ?? $"{projectName}/{projectName}.csproj";
        var projectDir = Path.GetDirectoryName(csprojPath)?.Replace("\\", "/") ?? projectName;

        tasks.Add(new TaskCreate
        {
            FilePath = $"{projectDir}/{projectName}Tests.cs",
            Description = $"Basic tests for {projectName}",
            Dependencies = new List<string> { csprojPath }
        });

        return tasks;
    }

    public async Task<FixPlan> AnalyzeErrorAsync(string jobId, Dictionary<string, string> files, ExecutionResult execResult, List<BuildDiagnostics> previousAttempts)
    {
        await _ws.SendToJobAsync(jobId, new { type = "agent_status", agent = "planner", status = "active", message = "Analyzing build errors..." });

        var plan = new FixPlan();
        var errors = execResult.CompilerErrors;

        // Categorize errors
        var structuralErrors = errors.Where(e => e.Category == ErrorCategory.Structural).ToList();
        var namespaceErrors = errors.Where(e => e.Category == ErrorCategory.Namespace).ToList();
        var dependencyErrors = errors.Where(e => e.Category == ErrorCategory.Dependency).ToList();
        var syntaxErrors = errors.Where(e => e.Category == ErrorCategory.Syntax).ToList();

        // Priority 1: Structural errors (don't use LLM, use deterministic fixes)
        if (structuralErrors.Any())
        {
            plan.Strategy = "structural_fix";
            plan.PrimaryErrorCategory = ErrorCategory.Structural;
            plan.RequiresLlm = false;
            plan.Reason = $"Structural issues: {string.Join(", ", structuralErrors.Select(e => e.Code).Distinct())}";
            
            foreach (var error in structuralErrors)
            {
                if (error.Code == "CS5001") // No entry point
                {
                    plan.SpecificFixes.Add(new SpecificFix 
                    { 
                        File = files.Keys.FirstOrDefault(f => f.Contains("Program") && f.EndsWith(".cs")) ?? "",
                        Action = "add_main_method",
                        Details = "Add static void Main(string[] args) method"
                    });
                }
                else if (error.Code == "NETSDK1136" || error.Message.Contains("OutputType"))
                {
                    plan.SpecificFixes.Add(new SpecificFix 
                    { 
                        File = files.Keys.FirstOrDefault(f => f.EndsWith(".csproj")) ?? "",
                        Action = "fix_output_type",
                        Details = "Add <OutputType>Exe</OutputType> to PropertyGroup"
                    });
                }
            }
            
            plan.FilesToModify = plan.SpecificFixes.Select(f => f.File).Where(f => !string.IsNullOrEmpty(f)).Distinct().ToList();
            return plan;
        }

        // Priority 2: Namespace/type errors (deterministic where possible)
        if (namespaceErrors.Any())
        {
            plan.Strategy = "namespace_fix";
            plan.PrimaryErrorCategory = ErrorCategory.Namespace;
            
            // Check if we can fix deterministically (common missing usings)
            var canFixDeterministically = namespaceErrors.All(e => 
                e.Code == "CS0246" || e.Code == "CS0234" || e.Code == "CS0103");
            
            plan.RequiresLlm = !canFixDeterministically;
            plan.Reason = $"Namespace/type issues: {namespaceErrors.Count} errors";
            plan.FilesToModify = namespaceErrors.Select(e => e.File).Where(f => !string.IsNullOrEmpty(f)).Distinct().ToList();
            
            // Add deterministic fix actions
            if (canFixDeterministically)
            {
                foreach (var file in plan.FilesToModify.Where(f => f.EndsWith(".cs")))
                {
                    plan.SpecificFixes.Add(new SpecificFix
                    {
                        File = file,
                        Action = "add_using",
                        Details = "Add missing using statements"
                    });
                }
            }
            
            // If no specific files, target all .cs files
            if (plan.FilesToModify.Count == 0)
                plan.FilesToModify = files.Keys.Where(f => f.EndsWith(".cs")).ToList();
                
            return plan;
        }

        // Priority 3: Dependency errors
        if (dependencyErrors.Any())
        {
            plan.Strategy = "dependency_fix";
            plan.PrimaryErrorCategory = ErrorCategory.Dependency;
            plan.RequiresLlm = false;
            plan.Reason = $"Package/dependency issues: {dependencyErrors.Count} errors";
            plan.FilesToModify = files.Keys.Where(f => f.EndsWith(".csproj")).ToList();
            
            foreach (var error in dependencyErrors)
            {
                plan.SpecificFixes.Add(new SpecificFix 
                { 
                    File = files.Keys.FirstOrDefault(f => f.EndsWith(".csproj")) ?? "",
                    Action = "fix_package_reference",
                    Details = $"Remove or fix: {error.Message}"
                });
            }
            return plan;
        }

        // Priority 4: Syntax errors (LLM can fix these)
        if (syntaxErrors.Any())
        {
            plan.Strategy = "syntax_fix";
            plan.PrimaryErrorCategory = ErrorCategory.Syntax;
            plan.RequiresLlm = true;
            plan.Reason = $"Syntax errors: {syntaxErrors.Count} errors";
            plan.FilesToModify = syntaxErrors.Select(e => e.File).Where(f => !string.IsNullOrEmpty(f)).Distinct().ToList();
            
            if (plan.FilesToModify.Count == 0)
                plan.FilesToModify = files.Keys.Where(f => f.EndsWith(".cs")).ToList();
                
            return plan;
        }

        // Fallback: General fix
        plan.Strategy = "general_fix";
        plan.RequiresLlm = true;
        plan.Reason = "General build errors";
        plan.FilesToModify = files.Keys.Where(f => f.EndsWith(".cs")).ToList();

        // Check for ReadKey issues
        var combined = (execResult.Error ?? "" + execResult.Output).ToLower();
        if (combined.Contains("console.readkey") || combined.Contains("cannot read keys"))
        {
            plan.Strategy = "fix_source";
            plan.RequiresLlm = false;
            plan.SpecificFixes.Add(new SpecificFix { Action = "remove_readkey" });
        }

        return plan;
    }

    private string CleanJson(string response)
    {
        response = response.Trim();
        if (response.StartsWith("```"))
        {
            var lines = response.Split('\n');
            response = string.Join('\n', lines.Skip(1).TakeWhile(l => l.Trim() != "```"));
        }
        return response.Trim();
    }
}

// ============ DEVELOPER AGENT ============
public class DeveloperAgent
{
    private readonly LlmClient _llm;
    private readonly WebSocketManager _ws;
    private readonly ProjectValidator _validator;
    private readonly SharedAgentStateStore _sharedStateStore;
    private const string SystemPrompt = @"You are an Expert Full-Stack Developer. Write COMPLETE, PRODUCTION-READY code.

CRITICAL RULES:
1. Output ONLY the file content - NO markdown, NO explanations, NO ```
2. Write COMPLETE implementations - NO TODOs, NO placeholders
3. For C# files: Include ALL necessary using statements, use net8.0, and ensure proper Main method.
4. For HTML files: Include all CSS and JS if requested as a single file.
5. DO NOT use Console.ReadKey() or Console.ReadLine() at the end of C# programs.
6. Ensure the code is clean, readable, and follows best practices for the specific language.

For .csproj files, use this template:
<Project Sdk=""Microsoft.NET.Sdk"">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
	</Project>
Output ONLY raw file content.@";

    public DeveloperAgent(LlmClient llm, WebSocketManager ws, ProjectValidator validator, SharedAgentStateStore sharedStateStore) 
    { 
        _llm = llm; 
        _ws = ws; 
        _validator = validator;
        _sharedStateStore = sharedStateStore;
    }

    public async Task<string> WriteFileAsync(FileTask task, string jobId, Dictionary<string, string> context)
    {
        await _ws.SendToJobAsync(jobId, new { type = "agent_status", agent = "developer", status = "active", message = $"Writing {task.FilePath}..." });

        string content;
        
        // For .csproj files, use a template directly - don't trust LLM
        if (task.FilePath.EndsWith(".csproj"))
        {
            content = GenerateCsprojContent(task.FilePath);
        }
        else
        {
            var contextStr = task.Dependencies.Count > 0
                ? "\n\nREFERENCE FILES:\n" + string.Join("\n", task.Dependencies.Where(context.ContainsKey).Select(d => $"--- {d} ---\n{context[d][..Math.Min(1500, context[d].Length)]}"))
                : "";

            var language = GetLanguageForFile(task.FilePath);
            var prompt = $"Write COMPLETE {language} code for: {task.FilePath}\nDescription: {task.Description}{contextStr}\n\nOutput ONLY the code, no explanations:";
            content = await _llm.GenerateAsync(prompt, SystemPrompt);
            content = CleanCode(content, task.FilePath);

            // Post-process to ensure quality
            content = PostProcessContent(task.FilePath, content);
            
            // Validate the content based on file type
            content = ValidateAndSanitizeContent(task.FilePath, content, task.Description);
        }

        await _ws.SendToJobAsync(jobId, new { type = "agent_status", agent = "developer", status = "completed", message = $"Done: {task.FilePath}" });
        return content;
    }

    private string ValidateAndSanitizeContent(string filePath, string content, string description)
    {
        // Validate .csproj files
        if (filePath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            return ValidateCsproj(content, filePath);
        }
        
        // Validate .cs files
        if (filePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            return ValidateCsFile(content, filePath, description);
        }
        
        return content;
    }

    private string ValidateCsproj(string content, string filePath)
    {
        var trimmed = content.TrimStart();
        
        // Check if it starts with <Project
        if (!trimmed.StartsWith("<Project", StringComparison.Ordinal))
        {
            // Try to extract <Project>...</Project> block
            var match = Regex.Match(content, @"<Project[\s\S]*?</Project>", RegexOptions.Singleline);
            if (match.Success)
            {
                content = match.Value;
            }
            else
            {
                Console.WriteLine($"⚠️ .csproj doesn't start with <Project>, using fallback");
                return GenerateCsprojContent(filePath);
            }
        }
        
        // Validate XML
        try
        {
            XDocument.Parse(content);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"⚠️ .csproj is invalid XML ({ex.Message}), using fallback");
            return GenerateCsprojContent(filePath);
        }
        
        // Ensure OutputType is present
        if (!content.Contains("<OutputType>"))
        {
            content = content.Replace("<PropertyGroup>", "<PropertyGroup>\n    <OutputType>Exe</OutputType>");
        }
        
        return content;
    }

    private string ValidateCsFile(string content, string filePath, string description)
    {
        if (string.IsNullOrWhiteSpace(content) || content.Length < 30)
        {
            Console.WriteLine("⚠️ .cs file is too short, using fallback");
            return GenerateFallbackCode(filePath, description);
        }

        // Check for encoding issues FIRST
        if (HasEncodingIssues(content))
        {
            Console.WriteLine("⚠️ .cs file has encoding issues, sanitizing and checking again");
            content = SanitizeEncoding(content);

            // If still has issues after sanitization, use fallback
            if (content.Length < 30 || HasEncodingIssues(content))
            {
                Console.WriteLine("⚠️ .cs file still corrupted after sanitization, using fallback");
                return GenerateFallbackCode(filePath, description);
            }
        }

        // Check for obvious non-code content (instructions, explanations)
        var lowerContent = content.ToLower();
        var suspiciousPatterns = new[] { "critical rules", "example output", "here's", "here is", "i'll", "i will", "let me", "sure!", "certainly" };

        foreach (var pattern in suspiciousPatterns)
        {
            if (lowerContent.StartsWith(pattern))
            {
                Console.WriteLine("⚠️ .cs file contains instructions instead of code, using fallback");
                return GenerateFallbackCode(filePath, description);
            }
        }

        // Check it has some code indicators
        var hasCodeIndicators = content.Contains("using ") || content.Contains("namespace ") ||
                                content.Contains("class ") || content.Contains("void ") ||
                                content.Contains("static ") || content.Contains("public ");

        if (!hasCodeIndicators)
        {
            Console.WriteLine("⚠️ .cs file doesn't look like C# code, using fallback");
            return GenerateFallbackCode(filePath, description);
        }

        return content;
    }

    private static string GetLanguageForFile(string filePath)
    {
        var ext = Path.GetExtension(filePath).TrimStart('.').ToLowerInvariant();
        return ext switch
        {
            "cs" or "csproj" or "sln" => "C#",
            "html" or "htm" or "xhtml" => "HTML",
            "css" or "scss" or "sass" or "less" => "CSS",
            "js" or "jsx" or "mjs" or "cjs" => "JavaScript",
            "ts" or "tsx" or "mts" or "cts" => "TypeScript",
            "py" or "pyw" => "Python",
            "java" => "Java",
            "cshtml" => "Razor (C#)",
            "go" => "Go",
            "rs" => "Rust",
            "cpp" or "cc" or "cxx" or "h" or "hpp" or "hxx" or "c" => "C++",
            "php" or "phtml" => "PHP",
            "rb" or "rake" => "Ruby",
            "swift" => "Swift",
            "kt" or "kts" => "Kotlin",
            "lua" => "Lua",
            "dart" => "Dart",
            "sql" => "SQL",
            "json" => "JSON",
            "xml" or "xsl" or "xslt" or "xsd" or "svg" => "XML",
            "md" or "markdown" or "mdown" => "Markdown",
            _ => "source"
        };
    }


    private string GenerateCsprojContent(string filePath)
    {
        var projectName = Path.GetFileNameWithoutExtension(filePath);
        return $@"<Project Sdk=""Microsoft.NET.Sdk"">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <RootNamespace>{projectName}</RootNamespace>
  </PropertyGroup>
</Project>";
    }

    private string GenerateFallbackCode(string filePath, string description)
    {
        var fileName = Path.GetFileNameWithoutExtension(filePath);
        
        if (filePath.Contains("Program"))
        {
            return $@"using System;

namespace MyApp
{{
    class Program
    {{
        static void Main(string[] args)
        {{
            Console.WriteLine(""=== FALLBACK FOR: {description} ==="");
            Console.WriteLine(""The original generated Program.cs could not be validated after multiple fix attempts."");
            Console.WriteLine(""Export the project and inspect the _codegen_diagnostics folder for detailed errors and fix history."");
        }}
    }}
}}";
        }
        
        return $@"using System;

namespace MyApp
{{
    public class {fileName}
    {{
        // {description}
        // This fallback class was generated because the original file could not be recovered from build errors.
        public void Run()
        {{
            Console.WriteLine(""Running fallback implementation for {fileName}. See _codegen_diagnostics for details."");
        }}
    }}
}}";
    }

    public async Task<string> FixFileAsync(string jobId, string filePath, string content, FixPlan plan, ExecutionResult execResult, List<BuildDiagnostics> previousAttempts)
    {
        await _ws.SendToJobAsync(jobId, new { type = "agent_status", agent = "developer", status = "active", message = $"Fixing {filePath}..." });

        // Handle deterministic fixes first
        if (!plan.RequiresLlm)
        {
            var fixedContent = ApplyDeterministicFixes(filePath, content, plan, execResult);
            await _ws.SendToJobAsync(jobId, new { type = "agent_status", agent = "developer", status = "completed", message = $"Applied deterministic fix to {filePath}" });
            return fixedContent;
        }

        // Get shared state context
        var sharedState = _sharedStateStore.GetOrCreate(jobId);
        
        // Build comprehensive error context for LLM
        var errorContext = new StringBuilder();
        
        // Add shared state summary
        errorContext.AppendLine(sharedState.GetContextSummary());
        
        errorContext.AppendLine("\n=== COMPILER ERRORS ===");
        
        var relevantErrors = execResult.CompilerErrors
            .Where(e => string.IsNullOrEmpty(e.File) || e.File.EndsWith(Path.GetFileName(filePath)))
            .ToList();
        
        foreach (var error in relevantErrors.Take(10))
        {
            errorContext.AppendLine($"{error.Code} (Line {error.Line}, Col {error.Column}): {error.Message}");
            errorContext.AppendLine($"   Category: {error.Category}");
        }

        // Add previous attempt context with what was tried
        if (previousAttempts.Count > 0)
        {
            errorContext.AppendLine("\n=== PREVIOUS FIX ATTEMPTS ===");
            foreach (var attempt in previousAttempts.TakeLast(3))
            {
                errorContext.AppendLine($"Attempt {attempt.AttemptNumber}: {attempt.ErrorCount} errors, {attempt.WarningCount} warnings");
                if (attempt.ErrorsByCategory.Count > 0)
                {
                    errorContext.AppendLine($"   Categories: {string.Join(", ", attempt.ErrorsByCategory.Select(kv => $"{kv.Key}:{kv.Value}"))}");
                }
            }
        }

        // Add what fixes have been applied
        if (sharedState.AppliedFixes.Count > 0)
        {
            errorContext.AppendLine("\n=== FIXES ALREADY TRIED ===");
            foreach (var fix in sharedState.AppliedFixes.TakeLast(5))
            {
                errorContext.AppendLine($"   - {fix}");
            }
            errorContext.AppendLine("DO NOT repeat the same fixes. Try a DIFFERENT approach.");
        }

        errorContext.AppendLine($"\n=== RAW COMPILER OUTPUT ===\n{execResult.RawStdout[..Math.Min(1500, execResult.RawStdout.Length)]}");

        var prompt = $@"Fix this C# code. The build failed with the following errors:

{errorContext}

=== CURRENT CODE ({filePath}) ===
{content}

IMPORTANT:
- Fix ALL errors listed above
- Do NOT repeat fixes that have already been tried
- Output ONLY the corrected code, no explanations, no markdown:";

        var fixedCode = await _llm.GenerateAsync(prompt, "You are an expert C# debugger. Fix the code errors. Output ONLY code, no markdown, no explanations. Pay attention to what was already tried and don't repeat failing fixes.");
        fixedCode = CleanCode(fixedCode, filePath);
        fixedCode = PostProcessContent(filePath, fixedCode);
        
        // Validate the fixed code
        fixedCode = ValidateAndSanitizeContent(filePath, fixedCode, "fixed code");

        await _ws.SendToJobAsync(jobId, new { type = "agent_status", agent = "developer", status = "completed", message = $"Fixed: {filePath}" });
        return fixedCode;
    }

    private string ApplyDeterministicFixes(string filePath, string content, FixPlan plan, ExecutionResult execResult)
    {
        foreach (var fix in plan.SpecificFixes)
        {
            switch (fix.Action)
            {
                case "remove_readkey":
                    content = string.Join('\n', content.Split('\n')
                        .Where(l => !l.Contains("Console.ReadKey") && !l.ToLower().Contains("press any key")));
                    break;

                case "add_main_method":
                    if (filePath.EndsWith(".cs") && !content.Contains("static void Main") && !content.Contains("static async Task Main"))
                    {
                        // Try to add Main method to existing class
                        if (content.Contains("class Program") || content.Contains("class "))
                        {
                            // Find the class and add Main method
                            var classMatch = Regex.Match(content, @"(class\s+\w+\s*\{)");
                            if (classMatch.Success)
                            {
                                var mainMethod = @"
        static void Main(string[] args)
        {
            Console.WriteLine(""Hello, World!"");
        }
";
                                content = content.Insert(classMatch.Index + classMatch.Length, mainMethod);
                            }
                        }
                        else
                        {
                            // Wrap in a proper class
                            content = $@"using System;

namespace MyApp
{{
    class Program
    {{
        static void Main(string[] args)
        {{
            Console.WriteLine(""Application started"");
{IndentCode(content, 12)}
        }}
    }}
}}";
                        }
                    }
                    break;

                case "fix_output_type":
                    if (filePath.EndsWith(".csproj") && !content.Contains("<OutputType>"))
                    {
                        content = content.Replace("<PropertyGroup>", "<PropertyGroup>\n    <OutputType>Exe</OutputType>");
                    }
                    break;

                case "fix_package_reference":
                    // Remove problematic package references
                    var packageRegex = new Regex(@"<PackageReference Include=""[^""]*""\s*Version=""[^""]*""\s*/?>", RegexOptions.IgnoreCase);
                    // For now, keep packages but this could be extended to remove specific ones
                    break;
                
                case "add_using":
                    // Add missing using statements based on error
                    if (filePath.EndsWith(".cs"))
                    {
                        var missingUsings = new HashSet<string>();
                        foreach (var error in execResult.CompilerErrors.Where(e => e.Code == "CS0246" || e.Code == "CS0234"))
                        {
                            // Try to infer namespace from error message
                            var typeName = ExtractTypeName(error.Message);
                            var ns = InferNamespace(typeName);
                            if (!string.IsNullOrEmpty(ns) && !content.Contains($"using {ns};"))
                            {
                                missingUsings.Add(ns);
                            }
                        }
                        
                        if (missingUsings.Count > 0)
                        {
                            var usingsToAdd = string.Join("\n", missingUsings.Select(ns => $"using {ns};"));
                            if (content.StartsWith("using "))
                            {
                                content = usingsToAdd + "\n" + content;
                            }
                            else
                            {
                                content = usingsToAdd + "\n\n" + content;
                            }
                        }
                    }
                    break;

                case "fix_namespace":
                    // Fix namespace mismatch
                    if (filePath.EndsWith(".cs"))
                    {
                        var expectedNs = Path.GetDirectoryName(filePath)?.Replace("/", ".").Replace("\\", ".") ?? "MyApp";
                        if (expectedNs.StartsWith(".")) expectedNs = expectedNs.Substring(1);
                        if (string.IsNullOrEmpty(expectedNs)) expectedNs = "MyApp";
                        
                        // Replace incorrect namespace
                        content = Regex.Replace(content, @"namespace\s+\w+(\.\w+)*", $"namespace {expectedNs}");
                    }
                    break;
            }
        }

        return content;
    }

    private string ExtractTypeName(string errorMessage)
    {
        // Extract type name from error like "The type or namespace name 'X' could not be found"
        var match = Regex.Match(errorMessage, @"'(\w+)'");
        return match.Success ? match.Groups[1].Value : "";
    }

    private string InferNamespace(string typeName)
    {
        // Common type to namespace mappings
        var typeNamespaces = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["List"] = "System.Collections.Generic",
            ["Dictionary"] = "System.Collections.Generic",
            ["HashSet"] = "System.Collections.Generic",
            ["IEnumerable"] = "System.Collections.Generic",
            ["Task"] = "System.Threading.Tasks",
            ["CancellationToken"] = "System.Threading",
            ["Regex"] = "System.Text.RegularExpressions",
            ["StringBuilder"] = "System.Text",
            ["JsonSerializer"] = "System.Text.Json",
            ["HttpClient"] = "System.Net.Http",
            ["File"] = "System.IO",
            ["Path"] = "System.IO",
            ["Directory"] = "System.IO",
            ["Stream"] = "System.IO",
            ["Console"] = "System",
            ["Math"] = "System",
            ["DateTime"] = "System",
            ["TimeSpan"] = "System",
            ["Guid"] = "System",
            ["Exception"] = "System",
        };

        return typeNamespaces.TryGetValue(typeName, out var ns) ? ns : "";
    }

    private string IndentCode(string code, int spaces)
    {
        var indent = new string(' ', spaces);
        return string.Join('\n', code.Split('\n').Select(l => indent + l));
    }

    private string PostProcessContent(string filePath, string content)
    {
        // Skip post-processing for non-C# files
        if (!filePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !filePath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            return content;
        }

        // Ensure .csproj has OutputType for console apps
        if (filePath.EndsWith(".csproj"))
        {
            if (!content.Contains("<OutputType>") && content.Contains("Microsoft.NET.Sdk") && !content.Contains("Sdk.Web"))
            {
                content = content.Replace("<PropertyGroup>", "<PropertyGroup>\n    <OutputType>Exe</OutputType>");
            }
        }

        // Ensure Program.cs has entry point and proper structure
        if (filePath.Contains("Program") && filePath.EndsWith(".cs"))
        {
            // Remove Console.ReadKey if present
            content = string.Join('\n', content.Split('\n')
                .Where(l => !l.Contains("Console.ReadKey") && !l.ToLower().Contains("press any key to")));
            
            // Ensure there's a Main method
            if (!content.Contains("static void Main") && !content.Contains("static async Task Main") && !content.Contains("static int Main"))
            {
                // Check if it's top-level statements (no class declaration with just code)
                var hasClass = content.Contains("class ");
                
                if (!hasClass)
                {
                    // Wrap in proper structure
                    content = $@"using System;

namespace MyApp
{{
    class Program
    {{
        static void Main(string[] args)
        {{
{IndentCode(content.Trim(), 12)}
        }}
    }}
}}";
                }
                else
                {
                    // Has a class but no Main - add one
                    var classMatch = Regex.Match(content, @"(class\s+\w+\s*\{)");
                    if (classMatch.Success)
                    {
                        var mainMethod = @"
        static void Main(string[] args)
        {
            Console.WriteLine(""Program started"");
        }
";
                        content = content.Insert(classMatch.Index + classMatch.Length, mainMethod);
                    }
                }
            }
            
            // Ensure using System is present
            if (!content.Contains("using System"))
            {
                content = "using System;\n" + content;
            }
        }

        return content;
    }

    private string CleanCode(string content, string filePath = "")
    {
        if (string.IsNullOrEmpty(content)) return "";
        
        // FIRST: Sanitize encoding issues - remove non-ASCII problematic characters
        content = SanitizeEncoding(content);
        
        content = content.Trim();
        
        // Remove markdown code blocks (handle multiple formats)
        // Pattern: ```language\ncode\n``` or ```\ncode\n```
        var codeBlockMatch = Regex.Match(content, @"```(?:csharp|cs|xml|json)?\s*\n([\s\S]*?)```", RegexOptions.IgnoreCase);
        if (codeBlockMatch.Success)
        {
            content = codeBlockMatch.Groups[1].Value.Trim();
        }
        else if (content.StartsWith("```"))
        {
            var lines = content.Split('\n');
            content = string.Join('\n', lines.Skip(1).TakeWhile(l => l.Trim() != "```"));
        }
        
        // Remove trailing ``` if still present
        if (content.EndsWith("```"))
        {
            content = content[..^3].Trim();
        }
        
        // Remove language specifier at start like "csharp" or "cs" or "xml"
        var langPrefixes = new[] { "csharp\n", "cs\n", "xml\n", "json\n", "c#\n" };
        foreach (var prefix in langPrefixes)
        {
            if (content.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                content = content[prefix.Length..];
                break;
            }
        }
        
        // Sanitize again after extraction
        content = SanitizeEncoding(content);
        
        // For .csproj files, extract <Project> block
        if (filePath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            var projectMatch = Regex.Match(content, @"<Project[\s\S]*</Project>", RegexOptions.Singleline);
            if (projectMatch.Success)
            {
                return SanitizeEncoding(projectMatch.Value.Trim());
            }
        }
        
        // For .cs files, remove leading explanatory text
        if (filePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            // Find first code indicator
            var codeIndicators = new[] { "using ", "namespace ", "class ", "public ", "internal ", "static ", "[" };
            var firstCodeIndex = -1;
            
            foreach (var indicator in codeIndicators)
            {
                var idx = content.IndexOf(indicator);
                if (idx >= 0 && (firstCodeIndex < 0 || idx < firstCodeIndex))
                {
                    firstCodeIndex = idx;
                }
            }
            
            if (firstCodeIndex > 0 && firstCodeIndex < 500)
            {
                var beforeCode = content[..firstCodeIndex];
                // Check if text before is explanatory (no code chars)
                if (!beforeCode.Contains(";") && !beforeCode.Contains("{") && !beforeCode.Contains("}"))
                {
                    content = content[firstCodeIndex..];
                }
            }
        }
        
        return content.Trim();
    }

    /// <summary>
    /// Sanitizes encoding issues from LLM output - removes problematic Unicode characters
    /// </summary>
    private string SanitizeEncoding(string content)
    {
        if (string.IsNullOrEmpty(content)) return "";
        
        var sb = new StringBuilder(content.Length);
        
        foreach (var c in content)
        {
            // Allow standard ASCII printable characters, tabs, newlines, carriage returns
            if (c >= 32 && c <= 126) // Printable ASCII
            {
                sb.Append(c);
            }
            else if (c == '\t' || c == '\n' || c == '\r') // Whitespace
            {
                sb.Append(c);
            }
            else if (c >= 128 && c <= 255) // Extended ASCII - might be valid in strings
            {
                // Skip these - they often cause issues
                // Replace with space if in the middle of content
                if (sb.Length > 0 && sb[^1] != ' ')
                {
                    sb.Append(' ');
                }
            }
            // Skip all other Unicode characters (emojis, special symbols, corrupted chars)
        }
        
        var result = sb.ToString();
        
        // Clean up multiple spaces
        result = Regex.Replace(result, @"  +", " ");
        
        // Clean up space before semicolons/braces
        result = Regex.Replace(result, @"\s+;", ";");
        result = Regex.Replace(result, @"\s+\{", " {");
        result = Regex.Replace(result, @"\s+\}", " }");
        
        return result;
    }

    /// <summary>
    /// Checks if content has encoding issues that would break compilation
    /// </summary>
    private bool HasEncodingIssues(string content)
    {
        if (string.IsNullOrEmpty(content)) return false;
        
        foreach (var c in content)
        {
            // Check for characters outside normal code range
            if (c > 127 && c != '\t' && c != '\n' && c != '\r')
            {
                // Allow some common extended characters in string literals
                // But flag anything that looks like corrupted encoding
                if (c > 255 || (c >= 128 && c < 160)) // Control characters or high Unicode
                {
                    return true;
                }
            }
        }
        
        return false;
    }
}

// ============ TESTER AGENT (Enhanced) ============
public class TesterAgent
{
    private readonly WebSocketManager _ws;
    private readonly ProjectValidator _validator;
    private readonly BuildDiagnosticsStore _diagnosticsStore;

    public TesterAgent(WebSocketManager ws, ProjectValidator validator, BuildDiagnosticsStore diagnosticsStore) 
    { 
        _ws = ws; 
        _validator = validator;
        _diagnosticsStore = diagnosticsStore;
    }

    public async Task<ValidationResult> ValidateProjectAsync(string jobId, Dictionary<string, string> files)
    {
        await _ws.SendToJobAsync(jobId, new { type = "agent_status", agent = "tester", status = "active", message = "Validating project structure..." });

        var result = _validator.ValidateProject(files);

        var status = result.HasCriticalErrors ? "error" : (result.Issues.Count > 0 ? "warning" : "completed");
        var message = result.HasCriticalErrors 
            ? $"Critical: {result.Issues.Count(i => i.IsCritical)} issues" 
            : (result.Issues.Count > 0 ? $"{result.Issues.Count} warnings" : "Structure valid");

        await _ws.SendToJobAsync(jobId, new { type = "agent_status", agent = "tester", status, message });
        
        return result;
    }

    public async Task<(bool Success, string Report)> RunBuildTestAsync(string jobId, ExecutionResult execResult)
    {
        await _ws.SendToJobAsync(jobId, new { type = "agent_status", agent = "tester", status = "active", message = "Analyzing build results..." });

        var report = new StringBuilder();
        report.AppendLine("=== BUILD TEST REPORT ===");
        report.AppendLine($"Build Passed: {execResult.BuildPassed}");
        report.AppendLine($"Run Success: {execResult.Success}");
        report.AppendLine($"Total Errors: {execResult.CompilerErrors.Count(e => e.Severity == "error")}");
        report.AppendLine($"Total Warnings: {execResult.CompilerErrors.Count(e => e.Severity == "warning")}");

        if (execResult.CompilerErrors.Any())
        {
            report.AppendLine("\n=== ERROR BREAKDOWN ===");
            foreach (var category in Enum.GetValues<ErrorCategory>())
            {
                var count = execResult.CompilerErrors.Count(e => e.Category == category);
                if (count > 0)
                    report.AppendLine($"  {category}: {count}");
            }
        }

        // Check convergence
        if (!_diagnosticsStore.IsConverging(jobId))
        {
            report.AppendLine("\n⚠️ WARNING: Error count is NOT decreasing between fix attempts!");
        }

        var success = execResult.BuildPassed;
        var status = success ? "completed" : "error";
        var message = success ? "Build verification passed" : $"Build failed: {execResult.CompilerErrors.Count} errors";

        await _ws.SendToJobAsync(jobId, new { type = "agent_status", agent = "tester", status, message });

        return (success, report.ToString());
    }

    // Legacy compatibility
    public async Task<(bool Valid, List<string> Issues)> ValidateAsync(string jobId, Dictionary<string, string> files)
    {
        var result = await ValidateProjectAsync(jobId, files);
        return (result.IsValid, result.Issues.Select(i => $"{i.Code}: {i.Message}").ToList());
    }
}

// ============ ORCHESTRATOR SERVICE ============
public class OrchestratorService
{
    private readonly JobStore _jobStore;
    private readonly TaskQueueService _taskQueue;
    private readonly ArtifactStore _artifactStore;
    private readonly PlannerAgent _planner;
    private readonly DeveloperAgent _developer;
    private readonly TesterAgent _tester;
    private readonly CodeExecutionService _executor;
    private readonly WebSocketManager _ws;
    private readonly ProjectValidator _validator;
    private readonly BuildDiagnosticsStore _diagnosticsStore;
    private readonly SharedAgentStateStore _sharedStateStore;
    private readonly FallbackTemplateService _fallbackService;

    private const int MaxFixAttempts = 7;

    public OrchestratorService(JobStore jobStore, TaskQueueService taskQueue, ArtifactStore artifactStore,
        PlannerAgent planner, DeveloperAgent developer, TesterAgent tester, CodeExecutionService executor, 
        WebSocketManager ws, ProjectValidator validator, BuildDiagnosticsStore diagnosticsStore, 
        SharedAgentStateStore sharedStateStore, FallbackTemplateService fallbackService)
    {
        _jobStore = jobStore; _taskQueue = taskQueue; _artifactStore = artifactStore;
        _planner = planner; _developer = developer; _tester = tester; _executor = executor; _ws = ws;
        _validator = validator; _diagnosticsStore = diagnosticsStore; 
        _sharedStateStore = sharedStateStore; _fallbackService = fallbackService;
    }

    public async Task ExecuteJobAsync(string jobId)
    {
        var fixAttemptLog = new List<string>();
        var sharedState = _sharedStateStore.GetOrCreate(jobId);
        
        try
        {
            _jobStore.Update(jobId, j => { j.Status = JobStatus.Planning; j.CurrentAgent = "planner"; });
            await LogAsync(jobId, "🎯 Starting project planning...");

            var job = _jobStore.Get(jobId);
            if (job == null) throw new Exception("Job not found");

            var taskCreates = await _planner.PlanAsync(job.Prompt, jobId);
            await LogAsync(jobId, $"📋 Planner created {taskCreates.Count} file tasks");

            _taskQueue.CreateQueue(jobId);
            foreach (var tc in taskCreates)
            {
                var task = new FileTask { JobId = jobId, FilePath = tc.FilePath, Description = tc.Description, Dependencies = tc.Dependencies ?? new() };
                _taskQueue.AddTask(task);
                await _ws.SendToJobAsync(jobId, new { type = "task_created", filePath = task.FilePath });
            }

            _jobStore.Update(jobId, j => { j.Status = JobStatus.Running; j.CurrentAgent = "developer"; });

            var files = new Dictionary<string, string>();
            while (!_taskQueue.IsEmpty(jobId))
            {
                var task = _taskQueue.GetNextTask(jobId);
                if (task == null) break;

                await LogAsync(jobId, $"✍️ Writing: {task.FilePath}");
                try
                {
                    var content = await _developer.WriteFileAsync(task, jobId, files);
                    _artifactStore.StoreFile(jobId, task.FilePath, content);
                    files[task.FilePath] = content;
                    await _ws.SendToJobAsync(jobId, new { type = "file_created", file_path = task.FilePath, content = content[..Math.Min(500, content.Length)] });
                }
                catch (Exception ex) 
                { 
                    await LogAsync(jobId, $"❌ Failed to write {task.FilePath}: {ex.Message}"); 
                }
            }

            _jobStore.Update(jobId, j => j.Files = files);

            // VALIDATION PHASE
            _jobStore.Update(jobId, j => { j.Status = JobStatus.Validating; j.CurrentAgent = "tester"; });
            
            // Step 1: Validate project structure BEFORE build
            await LogAsync(jobId, "🔍 Validating project structure...");
            var validationResult = await _tester.ValidateProjectAsync(jobId, files);
            
            // Update shared state with validation result
            sharedState.LastValidation = validationResult;
            sharedState.DetectedProjectType = validationResult.DetectedType;

            if (validationResult.HasCriticalErrors)
            {
                await LogAsync(jobId, $"⚠️ Structure validation found {validationResult.Issues.Count(i => i.IsCritical)} critical issues");
                foreach (var issue in validationResult.Issues.Where(i => i.IsCritical))
                {
                    await LogAsync(jobId, $"   🔴 {issue.Code}: {issue.Message}");
                    fixAttemptLog.Add($"Validation: {issue.Code} - {issue.Message}");
                    sharedState.AppliedFixes.Add($"Detected: {issue.Code}");
                }

                // Try to fix structural issues before build
                files = await FixStructuralIssuesAsync(jobId, files, validationResult, fixAttemptLog);
                _jobStore.Update(jobId, j => j.Files = files);
            }

            // Step 2: Attempt build and run
            await LogAsync(jobId, "🔨 Building and testing code...");
            var execResult = await _executor.ExecuteAsync(jobId);
            
            // Update shared state with execution result
            sharedState.LastExecution = execResult;

            // Step 3: Fix loop with convergence tracking
            var attempts = _diagnosticsStore.GetAll(jobId);
            sharedState.BuildHistory = attempts;
            
            if (!execResult.Success && !execResult.BuildPassed)
            {
                await LogAsync(jobId, $"❌ Build failed with {execResult.CompilerErrors.Count} error(s)");
                
                // Log first few errors
                foreach (var error in execResult.CompilerErrors.Take(5))
                {
                    await LogAsync(jobId, $"   🔴 {error.Code}: {error.Message}");
                }

                // Check for encoding errors (CS1056) - these need immediate fallback, not LLM fixes
                var hasEncodingErrors = execResult.CompilerErrors.Any(e => 
                    e.Code == "CS1056" || 
                    e.Message.Contains("Unexpected character") ||
                    e.Message.Contains("Invalid expression term ''"));
                
                if (hasEncodingErrors)
                {
                    await LogAsync(jobId, "⚠️ Encoding corruption detected - applying immediate fallback");
                    fixAttemptLog.Add("Encoding corruption detected");
                    files = ApplyFallbackRecovery(jobId, files, validationResult.DetectedType, fixAttemptLog);
                    _jobStore.Update(jobId, j => j.Files = files);
                    execResult = await _executor.ExecuteAsync(jobId);
                    sharedState.LastExecution = execResult;
                    
                    // If fallback still fails, we'll continue with fix loop for remaining issues
                    if (execResult.BuildPassed)
                    {
                        await LogAsync(jobId, "✅ Fallback recovery successful!");
                    }
                }

                // Fix loop
                for (int attempt = 1; attempt <= MaxFixAttempts && !execResult.BuildPassed; attempt++)
                {
                    sharedState.FixAttemptNumber = attempt;
                    await LogAsync(jobId, $"🔧 Fix attempt {attempt}/{MaxFixAttempts}...");
                    await _ws.SendToJobAsync(jobId, new { type = "fix_attempt", attempt, max_attempts = MaxFixAttempts });
                    fixAttemptLog.Add($"Attempt {attempt}: {execResult.CompilerErrors.Count} errors");

                    // Check convergence
                    sharedState.IsConverging = _diagnosticsStore.IsConverging(jobId);
                    if (attempt > 2 && !sharedState.IsConverging)
                    {
                        await LogAsync(jobId, "⚠️ Not converging - errors not decreasing");
                        
                        // Consider fallback a bit later to allow more fix attempts
                        if (attempt >= 5)
                        {
                            await LogAsync(jobId, "🔄 Applying fallback template recovery (not converging)...");
                            sharedState.FallbackReason = "Not converging after multiple attempts";
                            files = ApplyFallbackRecovery(jobId, files, validationResult.DetectedType, fixAttemptLog);
                            _jobStore.Update(jobId, j => j.Files = files);
                            execResult = await _executor.ExecuteAsync(jobId);
                            sharedState.LastExecution = execResult;
                            break;
                        }
                    }

                    // Store previous file versions for diff tracking
                    foreach (var (fp, content) in files)
                    {
                        sharedState.PreviousFileVersions[fp] = content;
                    }

                    var plan = await _planner.AnalyzeErrorAsync(jobId, files, execResult, attempts);
                    sharedState.CurrentFixPlan = plan;

                    // Now that we have a plan, update UI with strategy
                    await _ws.SendToJobAsync(jobId, new { type = "fix_attempt", attempt, max_attempts = MaxFixAttempts, strategy = plan.Strategy });

                    await LogAsync(jobId, $"   Strategy: {plan.Strategy} ({plan.PrimaryErrorCategory})");
                    fixAttemptLog.Add($"Strategy: {plan.Strategy}");
                    sharedState.AppliedFixes.Add($"Strategy: {plan.Strategy} for {plan.PrimaryErrorCategory}");

                    foreach (var fp in plan.FilesToModify.Where(files.ContainsKey))
                    {
                        var fixedContent = await _developer.FixFileAsync(jobId, fp, files[fp], plan, execResult, attempts);
                        
                        // Track changes
                        var linesChanged = CountLineChanges(files[fp], fixedContent);
                        fixAttemptLog.Add($"Fixed {fp}: {linesChanged} lines changed");
                        sharedState.AppliedFixes.Add($"Fixed {fp}: {linesChanged} lines");
                        
                        files[fp] = fixedContent;
                        _artifactStore.StoreFile(jobId, fp, fixedContent);
                        await _ws.SendToJobAsync(jobId, new { type = "file_updated", file_path = fp });
                    }

                    _jobStore.Update(jobId, j => j.Files = files);
                    execResult = await _executor.ExecuteAsync(jobId);
                    sharedState.LastExecution = execResult;
                    attempts = _diagnosticsStore.GetAll(jobId);
                    sharedState.BuildHistory = attempts;
                    
                    if (execResult.BuildPassed) 
                    { 
                        await LogAsync(jobId, $"✅ Build succeeded on attempt {attempt}!"); 
                        break; 
                    }
                }
            }

            // Step 4: Run build test report
            var (testPassed, testReport) = await _tester.RunBuildTestAsync(jobId, execResult);

            // Step 5: Store export diagnostics
            var exportDiagnostics = new ExportDiagnostics
            {
                BuildPassed = execResult.BuildPassed,
                BuildAttempts = _diagnosticsStore.GetAll(jobId),
                LastErrors = execResult.CompilerErrors,
                LastCompilerOutput = execResult.RawStdout + "\n" + execResult.RawStderr,
                FixAttemptLog = fixAttemptLog
            };
            _artifactStore.SetExportDiagnostics(jobId, exportDiagnostics);

            // Step 6: Determine final status
            if (execResult.BuildPassed)
            {
                _jobStore.Update(jobId, j => 
                { 
                    j.Status = JobStatus.Completed; 
                    j.CompletedAt = DateTime.UtcNow; 
                    j.CurrentAgent = null;
                    j.BuildPassed = true;
                });
                
                var successMsg = execResult.ExecutionType == "desktop" 
                    ? "✅ Windows application built successfully!" 
                    : (execResult.ExecutionType == "library" ? "✅ Class library built successfully!" : "✅ Code compiles and runs!");
                await LogAsync(jobId, successMsg);
                
                // Reset all agent statuses
                await _ws.SendToJobAsync(jobId, new { type = "agent_status", agent = "planner", status = "idle", message = "" });
                await _ws.SendToJobAsync(jobId, new { type = "agent_status", agent = "developer", status = "idle", message = "" });
                await _ws.SendToJobAsync(jobId, new { type = "agent_status", agent = "tester", status = "idle", message = "" });
                
                await _ws.SendToJobAsync(jobId, new { type = "job_completed", status = "completed", fileCount = files.Count, buildPassed = true });
            }
            else
            {
                _jobStore.Update(jobId, j => 
                { 
                    j.Status = JobStatus.CompletedWithWarnings; 
                    j.CompletedAt = DateTime.UtcNow; 
                    j.CurrentAgent = null;
                    j.BuildPassed = false;
                    j.Error = $"Build failed after {MaxFixAttempts} attempts. {execResult.CompilerErrors.Count} errors remaining.";
                });
                
                await LogAsync(jobId, $"⚠️ Build incomplete - {execResult.CompilerErrors.Count} errors remain");
                await LogAsync(jobId, "📦 Project downloadable with diagnostic report included");
                
                // Reset all agent statuses
                await _ws.SendToJobAsync(jobId, new { type = "agent_status", agent = "planner", status = "idle", message = "" });
                await _ws.SendToJobAsync(jobId, new { type = "agent_status", agent = "developer", status = "idle", message = "" });
                await _ws.SendToJobAsync(jobId, new { type = "agent_status", agent = "tester", status = "idle", message = "" });
                
                await _ws.SendToJobAsync(jobId, new { type = "job_completed", status = "completed_with_warnings", fileCount = files.Count, buildPassed = false, errorCount = execResult.CompilerErrors.Count });
            }
        }
        catch (Exception ex)
        {
            _jobStore.Update(jobId, j => { j.Status = JobStatus.Failed; j.Error = ex.Message; j.BuildPassed = false; });
            await LogAsync(jobId, $"❌ Job failed: {ex.Message}");
            
            // Reset all agent statuses on failure too
            await _ws.SendToJobAsync(jobId, new { type = "agent_status", agent = "planner", status = "idle", message = "" });
            await _ws.SendToJobAsync(jobId, new { type = "agent_status", agent = "developer", status = "idle", message = "" });
            await _ws.SendToJobAsync(jobId, new { type = "agent_status", agent = "tester", status = "idle", message = "" });
            
            await _ws.SendToJobAsync(jobId, new { type = "job_completed", status = "failed", error = ex.Message });
        }
        finally 
        { 
            _taskQueue.Cleanup(jobId);
            _sharedStateStore.Clear(jobId);
        }
    }

    private async Task<Dictionary<string, string>> FixStructuralIssuesAsync(string jobId, Dictionary<string, string> files, ValidationResult validation, List<string> fixLog)
    {
        foreach (var issue in validation.Issues.Where(i => i.IsCritical))
        {
            switch (issue.Code)
            {
                case "VAL002": // Missing OutputType
                    var csprojFile = files.Keys.FirstOrDefault(f => f.EndsWith(".csproj"));
                    if (csprojFile != null && !files[csprojFile].Contains("<OutputType>"))
                    {
                        files[csprojFile] = files[csprojFile].Replace("<PropertyGroup>", "<PropertyGroup>\n    <OutputType>Exe</OutputType>");
                        _artifactStore.StoreFile(jobId, csprojFile, files[csprojFile]);
                        await LogAsync(jobId, $"   ✅ Fixed: Added OutputType to {csprojFile}");
                        fixLog.Add($"Fixed VAL002: Added OutputType to {csprojFile}");
                    }
                    break;

                case "VAL004": // No entry point
                    var programFile = files.Keys.FirstOrDefault(f => f.Contains("Program") && f.EndsWith(".cs"));
                    if (programFile != null)
                    {
                        var content = files[programFile];
                        if (!content.Contains("static void Main") && !content.Contains("static async Task Main"))
                        {
                            // Try to fix the file
                            if (content.Contains("class "))
                            {
                                var match = Regex.Match(content, @"(class\s+\w+\s*\{)");
                                if (match.Success)
                                {
                                    var mainMethod = "\n        static void Main(string[] args)\n        {\n            Console.WriteLine(\"Application started\");\n        }\n";
                                    content = content.Insert(match.Index + match.Length, mainMethod);
                                }
                            }
                            else
                            {
                                // Wrap content
                                content = $"using System;\n\nnamespace MyApp\n{{\n    class Program\n    {{\n        static void Main(string[] args)\n        {{\n            Console.WriteLine(\"Hello, World!\");\n        }}\n    }}\n}}";
                            }
                            files[programFile] = content;
                            _artifactStore.StoreFile(jobId, programFile, content);
                            await LogAsync(jobId, $"   ✅ Fixed: Added Main method to {programFile}");
                            fixLog.Add($"Fixed VAL004: Added Main method to {programFile}");
                        }
                    }
                    break;
            }
        }

        return files;
    }

    private Dictionary<string, string> ApplyFallbackRecovery(string jobId, Dictionary<string, string> existingFiles, ProjectType detectedType, List<string> fixLog)
    {
        // Get project name from existing files
        var csprojFile = existingFiles.Keys.FirstOrDefault(f => f.EndsWith(".csproj"));
        var projectName = csprojFile != null 
            ? Path.GetFileNameWithoutExtension(csprojFile) 
            : "MyApp";
        var projectDir = csprojFile != null 
            ? Path.GetDirectoryName(csprojFile)?.Replace("\\", "/") ?? projectName 
            : projectName;

        // Get fallback template
        var template = _fallbackService.GetMinimalTemplate(detectedType, projectDir);
        
        fixLog.Add($"FALLBACK: Applied {detectedType} template after convergence failure");

        // Merge: keep any files that aren't in the template, replace those that are
        var result = new Dictionary<string, string>(existingFiles);
        foreach (var (path, content) in template)
        {
            result[path] = content;
            _artifactStore.StoreFile(jobId, path, content);
        }

        return result;
    }

    private int CountLineChanges(string original, string modified)
    {
        var origLines = original.Split('\n').Length;
        var modLines = modified.Split('\n').Length;
        return Math.Abs(origLines - modLines) + 
               original.Split('\n').Zip(modified.Split('\n'), (a, b) => a != b ? 1 : 0).Sum();
    }

    public async Task ExtendJobAsync(string jobId, Dictionary<string, string> existingFiles, string originalPrompt)
    {
        try
        {
            _jobStore.Update(jobId, j => { j.Status = JobStatus.Planning; j.CurrentAgent = "planner"; });
            var job = _jobStore.Get(jobId);
            if (job == null) return;

            var prompt = $"EXISTING PROJECT: {originalPrompt}\nExisting files: {string.Join(", ", existingFiles.Keys)}\n\nADD/MODIFY: {job.Prompt}";
            var taskCreates = await _planner.PlanAsync(prompt, jobId);

            _taskQueue.CreateQueue(jobId);
            foreach (var tc in taskCreates)
                _taskQueue.AddTask(new FileTask { JobId = jobId, FilePath = tc.FilePath, Description = tc.Description, Dependencies = tc.Dependencies ?? new() });

            _jobStore.Update(jobId, j => { j.Status = JobStatus.Running; j.CurrentAgent = "developer"; });

            var files = new Dictionary<string, string>(existingFiles);
            foreach (var (fp, content) in existingFiles) _artifactStore.StoreFile(jobId, fp, content);

            while (!_taskQueue.IsEmpty(jobId))
            {
                var task = _taskQueue.GetNextTask(jobId);
                if (task == null) break;
                
                await LogAsync(jobId, $"✍️ Writing: {task.FilePath}");
                var content = await _developer.WriteFileAsync(task, jobId, files);
                _artifactStore.StoreFile(jobId, task.FilePath, content);
                files[task.FilePath] = content;
                await _ws.SendToJobAsync(jobId, new { type = "file_created", file_path = task.FilePath });
            }

            // Validate and build
            _jobStore.Update(jobId, j => { j.Status = JobStatus.Validating; j.CurrentAgent = "tester"; });
            var execResult = await _executor.ExecuteAsync(jobId);

            _jobStore.Update(jobId, j => 
            { 
                j.Files = files; 
                j.Status = execResult.BuildPassed ? JobStatus.Completed : JobStatus.CompletedWithWarnings; 
                j.CompletedAt = DateTime.UtcNow;
                j.BuildPassed = execResult.BuildPassed;
            });
            
            await _ws.SendToJobAsync(jobId, new { type = "job_completed", status = "completed", fileCount = files.Count, buildPassed = execResult.BuildPassed });
        }
        catch (Exception ex)
        {
            _jobStore.Update(jobId, j => { j.Status = JobStatus.Failed; j.Error = ex.Message; });
        }
        finally { _taskQueue.Cleanup(jobId); }
    }

    private async Task LogAsync(string jobId, string message)
    {
        var log = $"[{DateTime.Now:HH:mm:ss}] {message}";
        _jobStore.Update(jobId, j => j.Logs.Add(log));
        await _ws.SendToJobAsync(jobId, new { type = "log", message = log });
        Console.WriteLine($"[{jobId[..8]}] {message}");
    }
}
