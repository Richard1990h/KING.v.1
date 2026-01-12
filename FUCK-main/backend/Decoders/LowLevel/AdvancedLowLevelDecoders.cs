using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace CodeGenApi.Decoders;

/// <summary>
/// Bytecode Decoder - Generic bytecode/IL decoder
/// </summary>
public class BytecodeDecoder : IDecoder
{
    public string Name => "Bytecode";
    public string[] FileExtensions => new[] { "class", "pyc", "dll", "exe" };
    public string Category => "LowLevel";
    public bool CanExecute => false;
    public bool CanCompile => false;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var filePath = content.Trim();
        var result = new Dictionary<string, object>
        {
            ["format"] = "Bytecode",
            ["description"] = "Intermediate compiled code"
        };

        if (File.Exists(filePath))
        {
            var ext = Path.GetExtension(filePath).ToLower();
            result["type"] = ext switch
            {
                ".class" => "Java Bytecode",
                ".pyc" => "Python Bytecode",
                ".dll" => ".NET IL (Library)",
                ".exe" => ".NET IL (Executable)",
                _ => "Unknown Bytecode"
            };

            var bytes = File.ReadAllBytes(filePath);
            result["fileSize"] = bytes.Length;
            result["magicNumber"] = BitConverter.ToString(bytes.Take(4).ToArray());
            
            // Java class file magic: CA-FE-BA-BE
            if (bytes.Length >= 4 && bytes[0] == 0xCA && bytes[1] == 0xFE && bytes[2] == 0xBA && bytes[3] == 0xBE)
            {
                result["type"] = "Java Bytecode";
                if (bytes.Length >= 8)
                {
                    result["minorVersion"] = (bytes[4] << 8) | bytes[5];
                    result["majorVersion"] = (bytes[6] << 8) | bytes[7];
                }
            }
            
            // Python bytecode magic (varies by version)
            if (ext == ".pyc")
            {
                result["type"] = "Python Bytecode";
            }

            // .NET PE header
            if ((ext == ".dll" || ext == ".exe") && bytes.Length > 64 && bytes[0] == 0x4D && bytes[1] == 0x5A)
            {
                result["format"] = "PE (Portable Executable)";
                result["isDotNet"] = CheckDotNetAssembly(bytes);
            }
        }
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null) =>
        Task.FromResult(new ExecuteResult(false, "", "Use appropriate runtime to execute bytecode"));

    public Task<CompileResult> CompileAsync(string content, CompileOptions? options = null) =>
        Task.FromResult(new CompileResult(false, "", "Bytecode is already compiled"));

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        var filePath = content.Trim();
        
        if (!File.Exists(filePath))
        {
            issues.Add(new ValidationIssue("BC001", "File not found"));
        }
        
        return new ValidationResult(issues.Count == 0, issues);
    }

    public string GetTemplate(string name) => "Bytecode decoder analyzes:\n- Java .class files (JVM bytecode)\n- Python .pyc files (Python bytecode)\n- .NET .dll/.exe files (IL bytecode)\n\nProvide file path for analysis.";

    private bool CheckDotNetAssembly(byte[] bytes)
    {
        // Check for .NET CLI header
        if (bytes.Length < 376) return false;
        
        // PE header offset at 0x3C
        var peOffset = BitConverter.ToInt32(bytes, 0x3C);
        if (peOffset + 24 >= bytes.Length) return false;
        
        // Check for PE signature
        if (bytes[peOffset] != 'P' || bytes[peOffset + 1] != 'E') return false;
        
        return true; // Simplified check
    }
}

/// <summary>
/// ELF Decoder - Linux executable format
/// </summary>
public class ElfDecoder : IDecoder
{
    public string Name => "Elf";
    public string[] FileExtensions => new[] { "elf", "so", "o" };
    public string Category => "LowLevel";
    public bool CanExecute => false;
    public bool CanCompile => false;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var filePath = content.Trim();
        var result = new Dictionary<string, object>
        {
            ["format"] = "ELF (Executable and Linkable Format)",
            ["platform"] = "Linux/Unix"
        };

        if (File.Exists(filePath))
        {
            var bytes = File.ReadAllBytes(filePath);
            result["fileSize"] = bytes.Length;
            
            // Check ELF magic: 0x7F 'E' 'L' 'F'
            if (bytes.Length >= 52 && bytes[0] == 0x7F && bytes[1] == 'E' && bytes[2] == 'L' && bytes[3] == 'F')
            {
                result["valid"] = true;
                result["class"] = bytes[4] switch
                {
                    1 => "ELF32",
                    2 => "ELF64",
                    _ => "Unknown"
                };
                result["endianness"] = bytes[5] switch
                {
                    1 => "Little Endian",
                    2 => "Big Endian",
                    _ => "Unknown"
                };
                result["osAbi"] = bytes[7] switch
                {
                    0 => "System V",
                    1 => "HP-UX",
                    2 => "NetBSD",
                    3 => "Linux",
                    6 => "Solaris",
                    9 => "FreeBSD",
                    _ => $"Other ({bytes[7]})"
                };
                result["type"] = BitConverter.ToUInt16(bytes, 16) switch
                {
                    0 => "None",
                    1 => "Relocatable",
                    2 => "Executable",
                    3 => "Shared Object",
                    4 => "Core",
                    _ => "Unknown"
                };
                result["machine"] = BitConverter.ToUInt16(bytes, 18) switch
                {
                    0x03 => "x86",
                    0x3E => "x86-64",
                    0x28 => "ARM",
                    0xB7 => "AArch64",
                    0xF3 => "RISC-V",
                    _ => $"Other ({BitConverter.ToUInt16(bytes, 18)})"
                };
            }
            else
            {
                result["valid"] = false;
                result["error"] = "Not a valid ELF file";
            }
        }
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public async Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null)
    {
        var filePath = content.Trim();
        if (!File.Exists(filePath))
            return new ExecuteResult(false, "", "File not found");

        // Use readelf or objdump for detailed analysis
        var result = await RunProcessAsync("readelf", $"-a \"{filePath}\"", 30);
        if (result.ExitCode == 0)
            return new ExecuteResult(true, result.Output);
        
        // Fallback to file command
        result = await RunProcessAsync("file", $"\"{filePath}\"", 10);
        return new ExecuteResult(result.ExitCode == 0, result.Output, result.Error);
    }

    public Task<CompileResult> CompileAsync(string content, CompileOptions? options = null) =>
        Task.FromResult(new CompileResult(false, "", "ELF is a binary format"));

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        var filePath = content.Trim();
        
        if (!File.Exists(filePath))
        {
            issues.Add(new ValidationIssue("ELF001", "File not found"));
            return new ValidationResult(false, issues);
        }

        var bytes = File.ReadAllBytes(filePath);
        if (bytes.Length < 4 || bytes[0] != 0x7F || bytes[1] != 'E' || bytes[2] != 'L' || bytes[3] != 'F')
        {
            issues.Add(new ValidationIssue("ELF002", "Invalid ELF magic number"));
        }
        
        return new ValidationResult(issues.Count == 0, issues);
    }

    public string GetTemplate(string name) => "ELF (Executable and Linkable Format):\n- Standard binary format for Linux/Unix\n- Used for executables, shared libraries, object files\n- Supports multiple architectures\n\nProvide file path for analysis.";

    private async Task<(int ExitCode, string Output, string Error)> RunProcessAsync(string fileName, string arguments, int timeoutSeconds)
    {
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

        try
        {
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            await Task.Run(() => process.WaitForExit(timeoutSeconds * 1000));
            return (process.ExitCode, output.ToString(), error.ToString());
        }
        catch (Exception ex)
        {
            return (-1, "", ex.Message);
        }
    }
}

/// <summary>
/// PE Decoder - Windows executable format
/// </summary>
public class PeDecoder : IDecoder
{
    public string Name => "Pe";
    public string[] FileExtensions => new[] { "exe", "dll", "sys", "ocx" };
    public string Category => "LowLevel";
    public bool CanExecute => false;
    public bool CanCompile => false;

    public Task<DecodeResult> DecodeAsync(string content, DecodeOptions? options = null)
    {
        var filePath = content.Trim();
        var result = new Dictionary<string, object>
        {
            ["format"] = "PE (Portable Executable)",
            ["platform"] = "Windows"
        };

        if (File.Exists(filePath))
        {
            var bytes = File.ReadAllBytes(filePath);
            result["fileSize"] = bytes.Length;
            
            // Check MZ header
            if (bytes.Length >= 64 && bytes[0] == 0x4D && bytes[1] == 0x5A) // 'MZ'
            {
                result["valid"] = true;
                result["dosHeader"] = "Present";
                
                // PE header offset at 0x3C
                var peOffset = BitConverter.ToInt32(bytes, 0x3C);
                
                if (peOffset + 24 < bytes.Length && bytes[peOffset] == 'P' && bytes[peOffset + 1] == 'E')
                {
                    result["peSignature"] = "Valid";
                    
                    // Machine type at PE+4
                    var machine = BitConverter.ToUInt16(bytes, peOffset + 4);
                    result["machine"] = machine switch
                    {
                        0x014c => "x86 (i386)",
                        0x8664 => "x64 (AMD64)",
                        0x01c0 => "ARM",
                        0xAA64 => "ARM64",
                        _ => $"Unknown (0x{machine:X4})"
                    };
                    
                    // Number of sections
                    result["sections"] = BitConverter.ToUInt16(bytes, peOffset + 6);
                    
                    // Timestamp
                    var timestamp = BitConverter.ToUInt32(bytes, peOffset + 8);
                    result["timestamp"] = DateTimeOffset.FromUnixTimeSeconds(timestamp).ToString("u");
                    
                    // Characteristics
                    var characteristics = BitConverter.ToUInt16(bytes, peOffset + 22);
                    var charList = new List<string>();
                    if ((characteristics & 0x0002) != 0) charList.Add("Executable");
                    if ((characteristics & 0x2000) != 0) charList.Add("DLL");
                    if ((characteristics & 0x0020) != 0) charList.Add("Large Address Aware");
                    result["characteristics"] = charList;
                    
                    // Check for .NET
                    result["isDotNet"] = IsDotNetAssembly(bytes, peOffset);
                }
            }
            else
            {
                result["valid"] = false;
                result["error"] = "Not a valid PE file (missing MZ header)";
            }
        }
        
        return Task.FromResult(new DecodeResult(true, content, null, result));
    }

    public Task<ExecuteResult> ExecuteAsync(string content, ExecuteOptions? options = null) =>
        Task.FromResult(new ExecuteResult(false, "", "PE executables should be run on Windows"));

    public Task<CompileResult> CompileAsync(string content, CompileOptions? options = null) =>
        Task.FromResult(new CompileResult(false, "", "PE is a binary format"));

    public ValidationResult Validate(string content)
    {
        var issues = new List<ValidationIssue>();
        var filePath = content.Trim();
        
        if (!File.Exists(filePath))
        {
            issues.Add(new ValidationIssue("PE001", "File not found"));
            return new ValidationResult(false, issues);
        }

        var bytes = File.ReadAllBytes(filePath);
        if (bytes.Length < 2 || bytes[0] != 0x4D || bytes[1] != 0x5A)
        {
            issues.Add(new ValidationIssue("PE002", "Invalid MZ header"));
        }
        
        return new ValidationResult(issues.Count == 0, issues);
    }

    public string GetTemplate(string name) => "PE (Portable Executable):\n- Standard binary format for Windows\n- Used for .exe, .dll, .sys, .ocx files\n- Contains DOS stub, PE header, sections\n\nProvide file path for analysis.";

    private bool IsDotNetAssembly(byte[] bytes, int peOffset)
    {
        // Check for CLI header in optional header
        // This is a simplified check
        var optionalHeaderOffset = peOffset + 24;
        if (optionalHeaderOffset + 96 >= bytes.Length) return false;
        
        // Magic number at optional header start
        var magic = BitConverter.ToUInt16(bytes, optionalHeaderOffset);
        var is64Bit = magic == 0x20b;
        
        // CLI header data directory offset depends on 32/64 bit
        var cliOffset = is64Bit ? optionalHeaderOffset + 208 : optionalHeaderOffset + 192;
        if (cliOffset + 8 >= bytes.Length) return false;
        
        // CLI header RVA and size
        var cliRva = BitConverter.ToUInt32(bytes, cliOffset);
        var cliSize = BitConverter.ToUInt32(bytes, cliOffset + 4);
        
        return cliRva != 0 && cliSize != 0;
    }
}
