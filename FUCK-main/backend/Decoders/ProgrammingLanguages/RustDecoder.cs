using System.Text.RegularExpressions;

namespace CodeGenApi.Decoders;

public class RustDecoder : IDecoder
{
    public string Name => "Rust";
    public string[] FileExtensions => new[] { "rs" };
    public string Category => "ProgrammingLanguage";
    public bool CanExecute => true;
    public bool CanCompile => true;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["modules"] = ExtractModules(content),
            ["uses"] = ExtractUses(content),
            ["structs"] = ExtractStructs(content),
            ["functions"] = ExtractFunctions(content),
            ["impls"] = ExtractImpls(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public async Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"rustrun_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        
        try
        {
            var sourceFile = Path.Combine(tempDir, "main.rs");
            var outputFile = Path.Combine(tempDir, "main");
            await File.WriteAllTextAsync(sourceFile, content);
            
            // Compile
            var compileResult = await RunProcessAsync("rustc", $"-o \"{outputFile}\" \"{sourceFile}\"", 60);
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
        var tempDir = Path.Combine(Path.GetTempPath(), $"rustbuild_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        
        try
        {
            var sourceFile = Path.Combine(tempDir, "main.rs");
            var outputFile = options?.OutputPath ?? Path.Combine(tempDir, "main");
            await File.WriteAllTextAsync(sourceFile, content);
            
            var result = await RunProcessAsync("rustc", $"-o \"{outputFile}\" \"{sourceFile}\"", 60);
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
        
        if (!content.Contains("fn main"))
            issues.Add(new ValidationIssue("RS001", "No main function found", Severity: "warning"));
        
        var braceCount = content.Count(c => c == '{') - content.Count(c => c == '}');
        if (braceCount != 0)
            issues.Add(new ValidationIssue("RS002", "Unbalanced braces"));
        
        // Check for unsafe blocks
        if (content.Contains("unsafe "))
            issues.Add(new ValidationIssue("RS003", "Unsafe code detected", Severity: "warning"));
        
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public string GetTemplate(string name) => name.ToLower() switch
    {
        "main" or "console" => "fn main() {\n    println!(\"Hello, World!\");\n}",
        "struct" => "struct Person {\n    name: String,\n    age: u32,\n}\n\nimpl Person {\n    fn new(name: &str, age: u32) -> Self {\n        Person {\n            name: name.to_string(),\n            age,\n        }\n    }\n    \n    fn greet(&self) -> String {\n        format!(\"Hello, I'm {}\", self.name)\n    }\n}\n\nfn main() {\n    let p = Person::new(\"Alice\", 30);\n    println!(\"{}\", p.greet());\n}",
        "lib" => "pub fn add(a: i32, b: i32) -> i32 {\n    a + b\n}\n\n#[cfg(test)]\nmod tests {\n    use super::*;\n    \n    #[test]\n    fn test_add() {\n        assert_eq!(add(2, 3), 5);\n    }\n}",
        _ => GetTemplate("main")
    };

    private List<string> ExtractModules(string content) =>
        Regex.Matches(content, @"mod\s+(\w+)").Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractUses(string content) =>
        Regex.Matches(content, @"use\s+([\w:]+)").Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractStructs(string content) =>
        Regex.Matches(content, @"struct\s+(\w+)").Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractFunctions(string content) =>
        Regex.Matches(content, @"fn\s+(\w+)").Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractImpls(string content) =>
        Regex.Matches(content, @"impl(?:<[^>]+>)?\s+(\w+)").Select(m => m.Groups[1].Value).ToList();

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
