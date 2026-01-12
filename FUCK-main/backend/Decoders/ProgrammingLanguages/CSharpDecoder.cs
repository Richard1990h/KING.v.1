using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace CodeGenApi.Decoders;

public class CSharpDecoder : IDecoder
{
    public string Name => "CSharp";
    public string[] FileExtensions => new[] { "cs", "csproj", "sln" };
    public string Category => "ProgrammingLanguage";
    public bool CanExecute => true;
    public bool CanCompile => true;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        // Parse C# code structure
        var result = new Dictionary<string, object>
        {
            ["namespaces"] = ExtractNamespaces(content),
            ["classes"] = ExtractClasses(content),
            ["methods"] = ExtractMethods(content),
            ["usings"] = ExtractUsings(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public async Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"csrun_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        
        try
        {
            // Create project files
            var projectName = "TempProject";
            var csproj = GetTemplate("console");
            await File.WriteAllTextAsync(Path.Combine(tempDir, $"{projectName}.csproj"), csproj);
            await File.WriteAllTextAsync(Path.Combine(tempDir, "Program.cs"), content);
            
            // Build and run
            var result = await RunProcessAsync("dotnet", $"run --project \"{tempDir}\"", options?.TimeoutSeconds ?? 30);
            return new ExecuteResult(result.ExitCode == 0, result.Output, result.Error, result.ExitCode, result.Duration);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    public async Task<CompileResult> CompileAsync(string content, CompileOptions? options = null)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"csbuild_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        
        try
        {
            var csproj = GetTemplate("console");
            await File.WriteAllTextAsync(Path.Combine(tempDir, "Project.csproj"), csproj);
            await File.WriteAllTextAsync(Path.Combine(tempDir, "Program.cs"), content);
            
            var result = await RunProcessAsync("dotnet", $"build \"{tempDir}\" -c {options?.Configuration ?? "Release"}", 120);
            
            var messages = ParseBuildOutput(result.Output + result.Error);
            return new CompileResult(result.ExitCode == 0, result.Output, result.Error, null, messages);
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
            issues.Add(new ValidationIssue("CS0001", $"Unbalanced braces: {Math.Abs(braceCount)} {(braceCount > 0 ? "missing '}'" : "extra '}'")}"));
        
        var parenCount = content.Count(c => c == '(') - content.Count(c => c == ')');
        if (parenCount != 0)
            issues.Add(new ValidationIssue("CS0002", $"Unbalanced parentheses"));
        
        // Check for common issues
        if (!content.Contains("using ") && !content.Contains("global using"))
            issues.Add(new ValidationIssue("CS0003", "No using statements found", Severity: "warning"));
        
        if (!content.Contains("class ") && !content.Contains("record ") && !content.Contains("struct "))
            issues.Add(new ValidationIssue("CS0004", "No type definitions found", Severity: "warning"));
        
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public string GetTemplate(string name) => name.ToLower() switch
    {
        "console" => "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <OutputType>Exe</OutputType>\n    <TargetFramework>net8.0</TargetFramework>\n    <ImplicitUsings>enable</ImplicitUsings>\n    <Nullable>enable</Nullable>\n  </PropertyGroup>\n</Project>",
        "library" => "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net8.0</TargetFramework>\n    <ImplicitUsings>enable</ImplicitUsings>\n    <Nullable>enable</Nullable>\n  </PropertyGroup>\n</Project>",
        "webapi" => "<Project Sdk=\"Microsoft.NET.Sdk.Web\">\n  <PropertyGroup>\n    <TargetFramework>net8.0</TargetFramework>\n    <ImplicitUsings>enable</ImplicitUsings>\n    <Nullable>enable</Nullable>\n  </PropertyGroup>\n</Project>",
        "winforms" => "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <OutputType>WinExe</OutputType>\n    <TargetFramework>net8.0-windows</TargetFramework>\n    <UseWindowsForms>true</UseWindowsForms>\n    <ImplicitUsings>enable</ImplicitUsings>\n    <Nullable>enable</Nullable>\n  </PropertyGroup>\n</Project>",
        _ => GetTemplate("console")
    };

    private List<string> ExtractNamespaces(string content) =>
        Regex.Matches(content, @"namespace\s+([\w.]+)").Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractClasses(string content) =>
        Regex.Matches(content, @"class\s+(\w+)").Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractMethods(string content) =>
        Regex.Matches(content, @"(?:public|private|protected|internal)?\s*(?:static)?\s*(?:async)?\s*\w+\s+(\w+)\s*\(").Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractUsings(string content) =>
        Regex.Matches(content, @"using\s+([\w.]+);").Select(m => m.Groups[1].Value).ToList();

    private List<CompilerMessage> ParseBuildOutput(string output)
    {
        var messages = new List<CompilerMessage>();
        var regex = new Regex(@"([^(]+)\((\d+),(\d+)\):\s*(error|warning)\s+(\w+):\s*(.+)");
        
        foreach (Match match in regex.Matches(output))
        {
            messages.Add(new CompilerMessage(
                match.Groups[5].Value,
                match.Groups[6].Value,
                match.Groups[1].Value,
                int.Parse(match.Groups[2].Value),
                match.Groups[4].Value
            ));
        }
        
        return messages;
    }

    private async Task<(int ExitCode, string Output, string Error, TimeSpan Duration)> RunProcessAsync(string fileName, string arguments, int timeoutSeconds)
    {
        var sw = Stopwatch.StartNew();
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = psi };
        var output = new StringBuilder();
        var error = new StringBuilder();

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
