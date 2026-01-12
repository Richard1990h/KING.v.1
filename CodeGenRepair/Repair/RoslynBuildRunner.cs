using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CodeGenAI.Repair;

public static class RoslynBuildRunner
{
    public static BuildResult Compile(IEnumerable<SourceFile> files)
    {
        var syntaxTrees = files
            .Where(f => f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .Select(f => CSharpSyntaxTree.ParseText(f.Content ?? string.Empty, path: f.Path))
            .ToList();

        // Minimal references; add more if your generated code needs them.
        var refs = new List<MetadataReference>
        {
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Console).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(System.Runtime.GCSettings).Assembly.Location),
        };

        var compilation = CSharpCompilation.Create(
            assemblyName: "GeneratedAssembly",
            syntaxTrees: syntaxTrees,
            references: refs,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
        );

        var diags = compilation.GetDiagnostics();
        var mapped = diags
            .Where(d => d.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning)
            .Select(Map)
            .ToList();

        var success = !mapped.Any(d => string.Equals(d.Severity, "Error", StringComparison.OrdinalIgnoreCase));
        return new BuildResult(success, mapped);
    }

    private static BuildDiagnostic Map(Diagnostic d)
    {
        var span = d.Location.GetLineSpan();
        var line = span.StartLinePosition.Line + 1;
        var col = span.StartLinePosition.Character + 1;
        var file = span.Path ?? string.Empty;

        var severity = d.Severity switch
        {
            DiagnosticSeverity.Error => "Error",
            DiagnosticSeverity.Warning => "Warning",
            _ => d.Severity.ToString()
        };

        return new BuildDiagnostic(
            Id: d.Id,
            Severity: severity,
            Message: d.GetMessage(),
            FilePath: file,
            Line: line,
            Column: col
        );
    }
}
