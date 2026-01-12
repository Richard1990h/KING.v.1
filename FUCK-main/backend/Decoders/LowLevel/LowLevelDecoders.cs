using System.Text;
using System.Text.RegularExpressions;

namespace CodeGenApi.Decoders;

/// <summary>
/// Assembly Language Decoder
/// </summary>
public class AssemblyDecoder : IDecoder
{
    public string Name => "Assembly";
    public string[] FileExtensions => new[] { "asm", "s" };
    public string Category => "LowLevel";
    public bool CanExecute => false;
    public bool CanCompile => true;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var result = new Dictionary<string, object>
        {
            ["labels"] = ExtractLabels(content),
            ["instructions"] = ExtractInstructions(content),
            ["sections"] = ExtractSections(content),
            ["comments"] = CountComments(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null) =>
        Task.FromResult(new ExecuteResult(false, "", "Assembly requires compilation and linking"));

    public async Task<CompileResult> CompileAsync(string content, CompileOptions? options = null)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"asm_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        
        try
        {
            var asmFile = Path.Combine(tempDir, "program.asm");
            await File.WriteAllTextAsync(asmFile, content);
            
            // Try NASM
            var result = await RunProcessAsync("nasm", $"-f elf64 \"{asmFile}\" -o \"{Path.Combine(tempDir, "program.o")}\"", 30);
            return new CompileResult(result.ExitCode == 0, result.Output, result.Error);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    public ValidationResult Validate(string content) =>
        new ValidationResult(true, new List<ValidationIssue>());

    public string GetTemplate(string name) => "section .data\n    msg db 'Hello, World!', 0xa\n    len equ $ - msg\n\nsection .text\n    global _start\n\n_start:\n    mov rax, 1          ; write syscall\n    mov rdi, 1          ; stdout\n    mov rsi, msg        ; message\n    mov rdx, len        ; length\n    syscall\n    \n    mov rax, 60         ; exit syscall\n    xor rdi, rdi        ; status 0\n    syscall";

    private List<string> ExtractLabels(string content) =>
        Regex.Matches(content, @"^(\w+):", RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractInstructions(string content) =>
        Regex.Matches(content, @"^\s+(\w+)\s", RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value).Distinct().ToList();

    private List<string> ExtractSections(string content) =>
        Regex.Matches(content, @"section\s+(\.[\w]+)")
            .Select(m => m.Groups[1].Value).ToList();

    private int CountComments(string content) =>
        Regex.Matches(content, @";.*$", RegexOptions.Multiline).Count;

    private async Task<(int ExitCode, string Output, string Error)> RunProcessAsync(string fileName, string arguments, int timeoutSeconds)
    {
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
        var output = new StringBuilder();
        var error = new StringBuilder();

        process.OutputDataReceived += (s, e) => { if (e.Data != null) output.AppendLine(e.Data); };
        process.ErrorDataReceived += (s, e) => { if (e.Data != null) error.AppendLine(e.Data); };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        await Task.Run(() => process.WaitForExit(timeoutSeconds * 1000));

        return (process.ExitCode, output.ToString(), error.ToString());
    }
}

/// <summary>
/// WebAssembly Decoder
/// </summary>
public class WasmDecoder : IDecoder
{
    public string Name => "Wasm";
    public string[] FileExtensions => new[] { "wasm", "wat" };
    public string Category => "LowLevel";
    public bool CanExecute => true; // Via Node.js or wasmtime
    public bool CanCompile => true;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        // WAT (WebAssembly Text) format parsing
        var result = new Dictionary<string, object>
        {
            ["modules"] = ExtractModules(content),
            ["functions"] = ExtractFunctions(content),
            ["exports"] = ExtractExports(content),
            ["imports"] = ExtractImports(content)
        };
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public async Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null)
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"wasm_{Guid.NewGuid():N}.wat");
        
        try
        {
            await File.WriteAllTextAsync(tempFile, content);
            var result = await RunProcessAsync("wasmtime", tempFile, options?.TimeoutSeconds ?? 30);
            return new ExecuteResult(result.ExitCode == 0, result.Output, result.Error, result.ExitCode);
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    public async Task<CompileResult> CompileAsync(string content, CompileOptions? options = null)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"wasm_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        
        try
        {
            var watFile = Path.Combine(tempDir, "module.wat");
            var wasmFile = Path.Combine(tempDir, "module.wasm");
            await File.WriteAllTextAsync(watFile, content);
            
            var result = await RunProcessAsync("wat2wasm", $"\"{watFile}\" -o \"{wasmFile}\"", 30);
            byte[]? binary = result.ExitCode == 0 && File.Exists(wasmFile) ? await File.ReadAllBytesAsync(wasmFile) : null;
            
            return new CompileResult(result.ExitCode == 0, result.Output, result.Error, binary);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        
        if (!content.TrimStart().StartsWith("(module"))
            issues.Add(new ValidationIssue("WASM001", "WAT should start with (module"));
        
        var parenCount = content.Count(c => c == '(') - content.Count(c => c == ')');
        if (parenCount != 0)
            issues.Add(new ValidationIssue("WASM002", "Unbalanced parentheses"));
        
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public string GetTemplate(string name) => "(module\n  (func $add (param $a i32) (param $b i32) (result i32)\n    local.get $a\n    local.get $b\n    i32.add\n  )\n  (export \"add\" (func $add))\n)";

    private List<string> ExtractModules(string content) =>
        Regex.Matches(content, @"\(module\s*(\$\w+)?").Select(m => m.Groups[1].Value).Where(s => !string.IsNullOrEmpty(s)).ToList();

    private List<string> ExtractFunctions(string content) =>
        Regex.Matches(content, @"\(func\s+(\$\w+)").Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractExports(string content) =>
        Regex.Matches(content, @"\(export\s+""([^""]+)""").Select(m => m.Groups[1].Value).ToList();

    private List<string> ExtractImports(string content) =>
        Regex.Matches(content, @"\(import\s+""([^""]+)""\s+""([^""]+)""").Select(m => $"{m.Groups[1].Value}.{m.Groups[2].Value}").ToList();

    private async Task<(int ExitCode, string Output, string Error)> RunProcessAsync(string fileName, string arguments, int timeoutSeconds)
    {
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
        var output = new StringBuilder();
        var error = new StringBuilder();

        process.OutputDataReceived += (s, e) => { if (e.Data != null) output.AppendLine(e.Data); };
        process.ErrorDataReceived += (s, e) => { if (e.Data != null) error.AppendLine(e.Data); };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        await Task.Run(() => process.WaitForExit(timeoutSeconds * 1000));

        return (process.ExitCode, output.ToString(), error.ToString());
    }
}

/// <summary>
/// Hex/Binary Decoder
/// </summary>
public class HexDecoder : IDecoder
{
    public string Name => "Hex";
    public string[] FileExtensions => new[] { "hex", "bin" };
    public string Category => "LowLevel";
    public bool CanExecute => false;
    public bool CanCompile => false;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        // Clean up hex string
        var hex = Regex.Replace(content, @"[^0-9A-Fa-f]", "");
        
        var result = new Dictionary<string, object>
        {
            ["byteCount"] = hex.Length / 2,
            ["isValid"] = hex.Length % 2 == 0
        };
        
        if (options?.TargetFormat == "bytes" && hex.Length % 2 == 0)
        {
            var bytes = Enumerable.Range(0, hex.Length / 2)
                .Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16))
                .ToArray();
            result["bytes"] = bytes;
        }
        
        if (options?.TargetFormat == "text")
        {
            try
            {
                var bytes = Enumerable.Range(0, hex.Length / 2)
                    .Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16))
                    .ToArray();
                var text = Encoding.UTF8.GetString(bytes);
                return Task.FromResult(new DecodeResult(true, text, null, result));
            }
            catch { }
        }
        
        return Task.FromResult(new DecodeResult(true, hex, null, result));
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null) =>
        Task.FromResult(new ExecuteResult(false, "", "Hex data cannot be executed"));

    public Task<CompileResult> CompileAsync(string content, CompileOptions? options = null) =>
        Task.FromResult(new CompileResult(true, "Hex does not require compilation"));

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        var hex = Regex.Replace(content, @"[^0-9A-Fa-f\s]", "");
        var clean = Regex.Replace(hex, @"\s", "");
        
        if (clean.Length % 2 != 0)
            issues.Add(new ValidationIssue("HEX001", "Odd number of hex characters"));
        
        return new ValidationResult(issues.All(i => i.Severity != "error"), issues);
    }

    public string GetTemplate(string name) => "48 65 6C 6C 6F 2C 20 57 6F 72 6C 64 21"; // "Hello, World!"
}
