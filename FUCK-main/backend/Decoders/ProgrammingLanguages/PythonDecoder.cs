using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace CodeGenApi.Decoders;

public class PythonDecoder : IDecoder
{
    public string Name => "Python";
    public string[] FileExtensions => new[] { "py", "pyw", "pyx" };
    public string Category => "ProgrammingLanguage";
    public bool CanExecute => true;
    public bool CanCompile => false; // Python is interpreted

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["imports"] = ExtractImports(content),
            ["functions"] = ExtractFunctions(content),
            ["classes"] = ExtractClasses(content),
            ["variables"] = ExtractGlobalVariables(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public async Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null)
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"pyrun_{Guid.NewGuid():N}.py");
        
        try
        {
            await File.WriteAllTextAsync(tempFile, content);
            
            var args = tempFile;
            if (options?.Arguments != null)
                args += " " + string.Join(" ", options.Arguments);
            
            var result = await RunProcessAsync("python", args, options?.TimeoutSeconds ?? 30, options?.Input);
            return new ExecuteResult(result.ExitCode == 0, result.Output, result.Error, result.ExitCode, result.Duration);
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    public Task<CompileResult> CompileAsync(string content, CompileOptions? options = null)
    {
        // Python doesn't compile in the traditional sense, but we can syntax check
        var validation = Validate(content);
        return Task.FromResult(new CompileResult(
            validation.IsValid,
            "Python syntax check " + (validation.IsValid ? "passed" : "failed"),
            validation.IsValid ? null : string.Join("\n", validation.Issues.Select(i => i.Message)),
            null,
            validation.Issues.Select(i => new CompilerMessage(i.Code, i.Message, null, i.Line, i.Severity)).ToList()
        ));
    }

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        
        // Check indentation consistency
        var lines = content.Split('\n');
        var usesSpaces = false;
        var usesTabs = false;
        
        foreach (var line in lines)
        {
            if (line.StartsWith("    ")) usesSpaces = true;
            if (line.StartsWith("\t")) usesTabs = true;
        }
        
        if (usesSpaces && usesTabs)
            issues.Add(new ValidationIssue("PY001", "Mixed tabs and spaces in indentation", Severity: "warning"));
        
        // Check for common syntax issues
        var colonCount = Regex.Matches(content, @"(if|for|while|def|class|try|except|with)\s+.*:").Count;
        if (colonCount == 0 && content.Contains("def "))
            issues.Add(new ValidationIssue("PY002", "Function definition missing colon"));
        
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public string GetTemplate(string name) => name.ToLower() switch
    {
        "main" or "console" => "#!/usr/bin/env python3\n\"\"\"Main module\"\"\"\n\ndef main():\n    print(\"Hello, World!\")\n\nif __name__ == \"__main__\":\n    main()",
        "class" => "class MyClass:\n    \"\"\"A sample class\"\"\"\n    \n    def __init__(self):\n        self.value = 0\n    \n    def get_value(self):\n        return self.value",
        "flask" => "from flask import Flask\n\napp = Flask(__name__)\n\n@app.route('/')\ndef hello():\n    return 'Hello, World!'\n\nif __name__ == '__main__':\n    app.run(debug=True)",
        "fastapi" => "from fastapi import FastAPI\n\napp = FastAPI()\n\n@app.get('/')\nasync def root():\n    return {'message': 'Hello World'}",
        _ => GetTemplate("main")
    };

    private List<string> ExtractImports(string content) =>
        Regex.Matches(content, @"^(?:import|from)\s+([\w.]+)", RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractFunctions(string content) =>
        Regex.Matches(content, @"def\s+(\w+)\s*\(")
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractClasses(string content) =>
        Regex.Matches(content, @"class\s+(\w+)")
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractGlobalVariables(string content) =>
        Regex.Matches(content, @"^([A-Z_][A-Z0-9_]*)\s*=", RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value).ToList();

    private async Task<(int ExitCode, string Output, string Error, TimeSpan Duration)> RunProcessAsync(
        string fileName, string arguments, int timeoutSeconds, string? input = null)
    {
        var sw = Stopwatch.StartNew();
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = input != null,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = new Process { StartInfo = psi };
        var output = new StringBuilder();
        var error = new StringBuilder();

        process.OutputDataReceived += (s, e) => { if (e.Data != null) output.AppendLine(e.Data); };
        process.ErrorDataReceived += (s, e) => { if (e.Data != null) error.AppendLine(e.Data); };

        process.Start();
        
        if (input != null)
        {
            await process.StandardInput.WriteAsync(input);
            process.StandardInput.Close();
        }
        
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
