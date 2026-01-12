using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace CodeGenApi.Decoders;

public class JavaScriptDecoder : IDecoder
{
    public string Name => "JavaScript";
    public string[] FileExtensions => new[] { "js", "mjs", "cjs", "jsx" };
    public string Category => "ProgrammingLanguage";
    public bool CanExecute => true;
    public bool CanCompile => false;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["imports"] = ExtractImports(content),
            ["exports"] = ExtractExports(content),
            ["functions"] = ExtractFunctions(content),
            ["classes"] = ExtractClasses(content),
            ["variables"] = ExtractVariables(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public async Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null)
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"jsrun_{Guid.NewGuid():N}.js");
        
        try
        {
            await File.WriteAllTextAsync(tempFile, content);
            var result = await RunProcessAsync("node", tempFile, options?.TimeoutSeconds ?? 30);
            return new ExecuteResult(result.ExitCode == 0, result.Output, result.Error, result.ExitCode, result.Duration);
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    public Task<CompileResult> CompileAsync(string content, CompileOptions? options = null)
    {
        var validation = Validate(content);
        return Task.FromResult(new CompileResult(
            validation.IsValid,
            "JavaScript syntax check " + (validation.IsValid ? "passed" : "failed"),
            validation.IsValid ? null : string.Join("\n", validation.Issues.Select(i => i.Message)),
            null,
            validation.Issues.Select(i => new CompilerMessage(i.Code, i.Message, null, i.Line, i.Severity)).ToList()
        ));
    }

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        
        var braceCount = content.Count(c => c == '{') - content.Count(c => c == '}');
        if (braceCount != 0)
            issues.Add(new ValidationIssue("JS001", "Unbalanced braces"));
        
        var bracketCount = content.Count(c => c == '[') - content.Count(c => c == ']');
        if (bracketCount != 0)
            issues.Add(new ValidationIssue("JS002", "Unbalanced brackets"));
        
        var parenCount = content.Count(c => c == '(') - content.Count(c => c == ')');
        if (parenCount != 0)
            issues.Add(new ValidationIssue("JS003", "Unbalanced parentheses"));
        
        // Check for common issues
        if (content.Contains("var "))
            issues.Add(new ValidationIssue("JS004", "Consider using 'let' or 'const' instead of 'var'", Severity: "warning"));
        
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public string GetTemplate(string name) => name.ToLower() switch
    {
        "main" or "console" => "// Main entry point\nconsole.log('Hello, World!');",
        "module" => "// ES Module\nexport function hello() {\n    return 'Hello, World!';\n}\n\nexport default { hello };",
        "express" => "const express = require('express');\nconst app = express();\nconst port = 3000;\n\napp.get('/', (req, res) => {\n    res.send('Hello World!');\n});\n\napp.listen(port, () => {\n    console.log(`Server running at http://localhost:${port}`);\n});",
        "class" => "class MyClass {\n    constructor(value) {\n        this.value = value;\n    }\n    \n    getValue() {\n        return this.value;\n    }\n}\n\nmodule.exports = MyClass;",
        _ => GetTemplate("main")
    };

    private List<string> ExtractImports(string content) =>
        Regex.Matches(content, "(?:import\\s+.*?from\\s+['\"]([^'\"]+)['\"]|require\\s*\\(['\"]([^'\"]+)['\"]\\))")
            .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).ToList();

    private List<string> ExtractExports(string content) =>
        Regex.Matches(content, @"export\s+(?:default\s+)?(?:function|class|const|let|var)?\s*(\w+)")
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractFunctions(string content) =>
        Regex.Matches(content, @"(?:function\s+(\w+)|(?:const|let|var)\s+(\w+)\s*=\s*(?:async\s*)?(?:\([^)]*\)|\w+)\s*=>)")
            .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).ToList();

    private List<string> ExtractClasses(string content) =>
        Regex.Matches(content, @"class\s+(\w+)")
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractVariables(string content) =>
        Regex.Matches(content, @"(?:const|let|var)\s+(\w+)\s*=")
            .Select(m => m.Groups[1].Value).ToList();

    private async Task<(int ExitCode, string Output, string Error, TimeSpan Duration)> RunProcessAsync(
        string fileName, string arguments, int timeoutSeconds)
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
