using System.Text.RegularExpressions;

namespace CodeGenApi.Decoders;

public class GoDecoder : IDecoder
{
    public string Name => "Go";
    public string[] FileExtensions => new[] { "go" };
    public string Category => "ProgrammingLanguage";
    public bool CanExecute => true;
    public bool CanCompile => true;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["package"] = ExtractPackage(content),
            ["imports"] = ExtractImports(content),
            ["functions"] = ExtractFunctions(content),
            ["structs"] = ExtractStructs(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public async Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null)
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"gorun_{Guid.NewGuid():N}.go");
        
        try
        {
            await File.WriteAllTextAsync(tempFile, content);
            var result = await RunProcessAsync("go", $"run \"{tempFile}\"", options?.TimeoutSeconds ?? 30);
            return new ExecuteResult(result.ExitCode == 0, result.Output, result.Error, result.ExitCode, result.Duration);
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    public async Task<CompileResult> CompileAsync(string content, CompileOptions? options = null)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"gobuild_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        
        try
        {
            await File.WriteAllTextAsync(Path.Combine(tempDir, "main.go"), content);
            var outputPath = options?.OutputPath ?? Path.Combine(tempDir, "main");
            
            var result = await RunProcessAsync("go", $"build -o \"{outputPath}\" \"{Path.Combine(tempDir, "main.go")}\"", 60);
            return new CompileResult(result.ExitCode == 0, result.Output, result.Error);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        
        if (!content.Contains("package "))
            issues.Add(new ValidationIssue("GO001", "No package declaration found"));
        
        if (content.Contains("package main") && !content.Contains("func main()"))
            issues.Add(new ValidationIssue("GO002", "Package main but no main function", Severity: "warning"));
        
        var braceCount = content.Count(c => c == '{') - content.Count(c => c == '}');
        if (braceCount != 0)
            issues.Add(new ValidationIssue("GO003", "Unbalanced braces"));
        
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public string GetTemplate(string name) => name.ToLower() switch
    {
        "main" or "console" => "package main\n\nimport \"fmt\"\n\nfunc main() {\n    fmt.Println(\"Hello, World!\")\n}",
        "web" => "package main\n\nimport (\n    \"fmt\"\n    \"net/http\"\n)\n\nfunc handler(w http.ResponseWriter, r *http.Request) {\n    fmt.Fprintf(w, \"Hello, World!\")\n}\n\nfunc main() {\n    http.HandleFunc(\"/\", handler)\n    http.ListenAndServe(\":8080\", nil)\n}",
        "struct" => "package main\n\nimport \"fmt\"\n\ntype Person struct {\n    Name string\n    Age  int\n}\n\nfunc (p Person) Greet() string {\n    return fmt.Sprintf(\"Hello, I'm %s\", p.Name)\n}\n\nfunc main() {\n    p := Person{Name: \"Alice\", Age: 30}\n    fmt.Println(p.Greet())\n}",
        _ => GetTemplate("main")
    };

    private string? ExtractPackage(string content)
    {
        var match = Regex.Match(content, @"package\s+(\w+)");
        return match.Success ? match.Groups[1].Value : null;
    }

    private List<string> ExtractImports(string content) =>
        Regex.Matches(content, @"""([^""]+)""").Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractFunctions(string content) =>
        Regex.Matches(content, @"func\s+(?:\([^)]+\)\s+)?(\w+)").Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractStructs(string content) =>
        Regex.Matches(content, @"type\s+(\w+)\s+struct").Select(m => m.Groups[1].Value).ToList();

    private async Task<(int ExitCode, string Output, string Error, TimeSpan Duration)> RunProcessAsync(
        string fileName, string arguments, int timeoutSeconds)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new System.Diagnostics.Process { StartInfo = psi };
        var output = new System.Text.StringBuilder();
        var error = new System.Text.StringBuilder();

        process.OutputDataReceived += (s, e) => { if (e.Data != null) output.AppendLine(e.Data); };
        process.ErrorDataReceived += (s, e) => { if (e.Data != null) error.AppendLine(e.Data); };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        if (!await Task.Run(() => process.WaitForExit(timeoutSeconds * 1000)))
        {
            process.Kill();
            return (-1, output.ToString(), "Process timed out", sw.Elapsed);
        }

        return (process.ExitCode, output.ToString(), error.ToString(), sw.Elapsed);
    }
}
