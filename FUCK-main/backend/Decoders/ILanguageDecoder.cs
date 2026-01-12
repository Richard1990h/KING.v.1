namespace CodeGenApi.Decoders;

/// <summary>
/// Base interface for all language/format decoders
/// </summary>
public interface IDecoder
{
    string Name { get; }
    string[] FileExtensions { get; }
    string Category { get; }
    bool CanExecute { get; }
    bool CanCompile { get; }
    
    Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null);
    Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null);
    Task<CompileResult> CompileAsync(string content, CompileOptions? options = null);
    ValidationResult Validate(string content);
    string GetTemplate(string name);
}

public record DecodeResult(bool Success, string Output, string? Error = null, Dictionary<string, object>? Metadata = null);
public record ExecuteResult(bool Success, string Output, string? Error = null, int ExitCode = 0, TimeSpan Duration = default);
public record CompileResult(bool Success, string Output, string? Error = null, byte[]? Binary = null, List<CompilerMessage>? Messages = null);
public record ValidationResult(bool IsValid, List<ValidationIssue> Issues);
public record ValidationIssue(string Code, string Message, int? Line = null, int? Column = null, string Severity = "error");
public record CompilerMessage(string Code, string Message, string? File = null, int? Line = null, string Severity = "error");

public class DecodeOptions
{
    public string? TargetFormat { get; set; }
    public bool Pretty { get; set; } = true;
    public Dictionary<string, string> Parameters { get; set; } = new();
}

public class ExecuteOptions
{
    public string? WorkingDirectory { get; set; }
    public Dictionary<string, string> Environment { get; set; } = new();
    public string? Input { get; set; }
    public int TimeoutSeconds { get; set; } = 30;
    public string[]? Arguments { get; set; }
}

public class CompileOptions
{
    public string? OutputPath { get; set; }
    public string Configuration { get; set; } = "Release";
    public bool Optimize { get; set; } = true;
    public string? TargetFramework { get; set; }
    public Dictionary<string, string> Defines { get; set; } = new();
}
