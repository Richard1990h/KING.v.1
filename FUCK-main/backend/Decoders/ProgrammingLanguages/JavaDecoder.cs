using System.Text.RegularExpressions;

namespace CodeGenApi.Decoders;

public class JavaDecoder : IDecoder
{
    public string Name => "Java";
    public string[] FileExtensions => new[] { "java", "jar" };
    public string Category => "ProgrammingLanguage";
    public bool CanExecute => true;
    public bool CanCompile => true;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["package"] = ExtractPackage(content),
            ["imports"] = ExtractImports(content),
            ["classes"] = ExtractClasses(content),
            ["methods"] = ExtractMethods(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public async Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"javarun_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        
        try
        {
            var className = ExtractMainClass(content) ?? "Main";
            await File.WriteAllTextAsync(Path.Combine(tempDir, $"{className}.java"), content);
            
            // Compile
            var compileResult = await RunProcessAsync("javac", $"\"{Path.Combine(tempDir, $"{className}.java")}\"", 60);
            if (compileResult.ExitCode != 0)
                return new ExecuteResult(false, compileResult.Output, compileResult.Error, compileResult.ExitCode, compileResult.Duration);
            
            // Run
            var runResult = await RunProcessAsync("java", $"-cp \"{tempDir}\" {className}", options?.TimeoutSeconds ?? 30);
            return new ExecuteResult(runResult.ExitCode == 0, runResult.Output, runResult.Error, runResult.ExitCode, runResult.Duration);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    public async Task<CompileResult> CompileAsync(string content, CompileOptions? options = null)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"javabuild_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        
        try
        {
            var className = ExtractMainClass(content) ?? "Main";
            var javaFile = Path.Combine(tempDir, $"{className}.java");
            await File.WriteAllTextAsync(javaFile, content);
            
            var result = await RunProcessAsync("javac", $"\"{javaFile}\"", 60);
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
        
        if (!content.Contains("class "))
            issues.Add(new ValidationIssue("JAVA001", "No class declaration found"));
        
        if (content.Contains("public static void main") && !content.Contains("public class"))
            issues.Add(new ValidationIssue("JAVA002", "Main method found but class is not public", Severity: "warning"));
        
        var braceCount = content.Count(c => c == '{') - content.Count(c => c == '}');
        if (braceCount != 0)
            issues.Add(new ValidationIssue("JAVA003", "Unbalanced braces"));
        
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public string GetTemplate(string name) => name.ToLower() switch
    {
        "main" or "console" => "public class Main {\n    public static void main(String[] args) {\n        System.out.println(\"Hello, World!\");\n    }\n}",
        "class" => "public class MyClass {\n    private int value;\n    \n    public MyClass(int value) {\n        this.value = value;\n    }\n    \n    public int getValue() {\n        return value;\n    }\n}",
        "springboot" => "import org.springframework.boot.SpringApplication;\nimport org.springframework.boot.autoconfigure.SpringBootApplication;\n\n@SpringBootApplication\npublic class Application {\n    public static void main(String[] args) {\n        SpringApplication.run(Application.class, args);\n    }\n}",
        _ => GetTemplate("main")
    };

    private string? ExtractPackage(string content)
    {
        var match = Regex.Match(content, @"package\s+([\w.]+);");
        return match.Success ? match.Groups[1].Value : null;
    }

    private string? ExtractMainClass(string content)
    {
        var match = Regex.Match(content, @"public\s+class\s+(\w+)");
        return match.Success ? match.Groups[1].Value : null;
    }

    private List<string> ExtractImports(string content) =>
        Regex.Matches(content, @"import\s+([\w.]+);")
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractClasses(string content) =>
        Regex.Matches(content, @"class\s+(\w+)")
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractMethods(string content) =>
        Regex.Matches(content, @"(?:public|private|protected)?\s*(?:static)?\s*\w+\s+(\w+)\s*\(")
            .Select(m => m.Groups[1].Value).ToList();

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
