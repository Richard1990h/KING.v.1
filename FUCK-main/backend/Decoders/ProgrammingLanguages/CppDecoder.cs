using System.Text.RegularExpressions;

namespace CodeGenApi.Decoders;

public class CppDecoder : IDecoder
{
    public string Name => "Cpp";
    public string[] FileExtensions => new[] { "cpp", "cc", "cxx", "c", "h", "hpp", "hxx" };
    public string Category => "ProgrammingLanguage";
    public bool CanExecute => true;
    public bool CanCompile => true;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["includes"] = ExtractIncludes(content),
            ["namespaces"] = ExtractNamespaces(content),
            ["classes"] = ExtractClasses(content),
            ["functions"] = ExtractFunctions(content),
            ["macros"] = ExtractMacros(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public async Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cpprun_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        
        try
        {
            var sourceFile = Path.Combine(tempDir, "main.cpp");
            var outputFile = Path.Combine(tempDir, "main");
            await File.WriteAllTextAsync(sourceFile, content);
            
            // Compile with g++
            var compileResult = await RunProcessAsync("g++", $"-o \"{outputFile}\" \"{sourceFile}\" -std=c++17", 60);
            if (compileResult.ExitCode != 0)
                return new ExecuteResult(false, compileResult.Output, compileResult.Error, compileResult.ExitCode, compileResult.Duration);
            
            // Run
            var runResult = await RunProcessAsync(outputFile, "", options?.TimeoutSeconds ?? 30);
            return new ExecuteResult(runResult.ExitCode == 0, runResult.Output, runResult.Error, runResult.ExitCode, runResult.Duration);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    public async Task<CompileResult> CompileAsync(string content, CompileOptions? options = null)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cppbuild_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        
        try
        {
            var sourceFile = Path.Combine(tempDir, "main.cpp");
            var outputFile = Path.Combine(tempDir, "main");
            await File.WriteAllTextAsync(sourceFile, content);
            
            var result = await RunProcessAsync("g++", $"-o \"{outputFile}\" \"{sourceFile}\" -std=c++17", 60);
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
        
        if (!content.Contains("int main") && !content.Contains("void main"))
            issues.Add(new ValidationIssue("CPP001", "No main function found", Severity: "warning"));
        
        var braceCount = content.Count(c => c == '{') - content.Count(c => c == '}');
        if (braceCount != 0)
            issues.Add(new ValidationIssue("CPP002", "Unbalanced braces"));
        
        // Check for memory leaks (basic)
        if (content.Contains("new ") && !content.Contains("delete") && !content.Contains("unique_ptr") && !content.Contains("shared_ptr"))
            issues.Add(new ValidationIssue("CPP003", "Potential memory leak - 'new' without 'delete' or smart pointers", Severity: "warning"));
        
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public string GetTemplate(string name) => name.ToLower() switch
    {
        "main" or "console" => "#include <iostream>\n\nint main() {\n    std::cout << \"Hello, World!\" << std::endl;\n    return 0;\n}",
        "class" => "#include <iostream>\n#include <string>\n\nclass MyClass {\nprivate:\n    int value;\npublic:\n    MyClass(int v = 0) : value(v) {}\n    int getValue() const { return value; }\n    void setValue(int v) { value = v; }\n};\n\nint main() {\n    MyClass obj(42);\n    std::cout << obj.getValue() << std::endl;\n    return 0;\n}",
        "header" => "#ifndef MYCLASS_H\n#define MYCLASS_H\n\nclass MyClass {\npublic:\n    MyClass();\n    ~MyClass();\n    void doSomething();\nprivate:\n    int value;\n};\n\n#endif // MYCLASS_H",
        _ => GetTemplate("main")
    };

    private List<string> ExtractIncludes(string content) =>
        Regex.Matches(content, "#include\\s*[<\"]([^>\"]+)[>\"]").Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractNamespaces(string content) =>
        Regex.Matches(content, @"namespace\s+(\w+)").Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractClasses(string content) =>
        Regex.Matches(content, @"class\s+(\w+)").Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractFunctions(string content) =>
        Regex.Matches(content, @"(?:void|int|float|double|bool|char|auto)\s+(\w+)\s*\(").Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractMacros(string content) =>
        Regex.Matches(content, @"#define\s+(\w+)").Select(m => m.Groups[1].Value).ToList();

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
