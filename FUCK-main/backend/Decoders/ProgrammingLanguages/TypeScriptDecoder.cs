using System.Text.RegularExpressions;

namespace CodeGenApi.Decoders;

public class TypeScriptDecoder : IDecoder
{
    public string Name => "TypeScript";
    public string[] FileExtensions => new[] { "ts", "tsx", "mts", "cts" };
    public string Category => "ProgrammingLanguage";
    public bool CanExecute => true;
    public bool CanCompile => true;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["imports"] = ExtractImports(content),
            ["interfaces"] = ExtractInterfaces(content),
            ["types"] = ExtractTypes(content),
            ["classes"] = ExtractClasses(content),
            ["functions"] = ExtractFunctions(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public async Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null)
    {
        // Use ts-node or compile then run
        var tempFile = Path.Combine(Path.GetTempPath(), $"tsrun_{Guid.NewGuid():N}.ts");
        
        try
        {
            await File.WriteAllTextAsync(tempFile, content);
            // Try ts-node first, fall back to npx ts-node
            var result = await RunProcessAsync("npx", $"ts-node \"{tempFile}\"", options?.TimeoutSeconds ?? 30);
            return new ExecuteResult(result.ExitCode == 0, result.Output, result.Error, result.ExitCode, result.Duration);
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    public async Task<CompileResult> CompileAsync(string content, CompileOptions? options = null)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"tsbuild_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        
        try
        {
            await File.WriteAllTextAsync(Path.Combine(tempDir, "index.ts"), content);
            await File.WriteAllTextAsync(Path.Combine(tempDir, "tsconfig.json"), GetTemplate("tsconfig"));
            
            var result = await RunProcessAsync("npx", $"tsc --project \"{tempDir}\"", 60);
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
        
        // Basic syntax checks
        var braceCount = content.Count(c => c == '{') - content.Count(c => c == '}');
        if (braceCount != 0)
            issues.Add(new ValidationIssue("TS001", "Unbalanced braces"));
        
        // Check for any type usage
        if (Regex.IsMatch(content, @":\s*any\b"))
            issues.Add(new ValidationIssue("TS002", "Avoid using 'any' type", Severity: "warning"));
        
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public string GetTemplate(string name) => name.ToLower() switch
    {
        "main" or "console" => "// TypeScript main entry\nconst greeting: string = 'Hello, World!';\nconsole.log(greeting);",
        "class" => "export class MyClass {\n    private value: number;\n    \n    constructor(initialValue: number = 0) {\n        this.value = initialValue;\n    }\n    \n    getValue(): number {\n        return this.value;\n    }\n}",
        "interface" => "export interface IUser {\n    id: number;\n    name: string;\n    email: string;\n    createdAt: Date;\n}",
        "tsconfig" => "{\n  \"compilerOptions\": {\n    \"target\": \"ES2020\",\n    \"module\": \"commonjs\",\n    \"strict\": true,\n    \"esModuleInterop\": true,\n    \"skipLibCheck\": true,\n    \"outDir\": \"./dist\"\n  }\n}",
        _ => GetTemplate("main")
    };

    private List<string> ExtractImports(string content) =>
        Regex.Matches(content, "import\\s+.*?from\\s+['\"]([^'\"]+)['\"]")
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractInterfaces(string content) =>
        Regex.Matches(content, @"interface\s+(\w+)")
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractTypes(string content) =>
        Regex.Matches(content, @"type\s+(\w+)\s*=")
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractClasses(string content) =>
        Regex.Matches(content, @"class\s+(\w+)")
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractFunctions(string content) =>
        Regex.Matches(content, @"(?:function\s+(\w+)|(?:const|let)\s+(\w+)\s*=\s*(?:async\s*)?\([^)]*\)\s*(?::\s*\w+)?\s*=>)")
            .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).ToList();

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
