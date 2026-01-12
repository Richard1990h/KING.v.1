using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace CodeGenAI.Repair;

public sealed record SourceFile(string Path, string Content);

public sealed record BuildDiagnostic(
    string Id,
    string Severity,
    string Message,
    string FilePath,
    int Line,
    int Column
);

public sealed record BuildResult(
    bool Success,
    IReadOnlyList<BuildDiagnostic> Diagnostics
);

public sealed record TestResult(
    bool Success,
    string Output
);

public sealed record RepairAttempt(
    int AttemptNumber,
    BuildResult Build,
    TestResult? Tests
);

public sealed record RepairOutcome(
    bool Success,
    IReadOnlyList<SourceFile> FinalFiles,
    IReadOnlyList<RepairAttempt> Attempts,
    string? LastModelNotes
);

public sealed record FixResponse(
    // The model returns ONLY changed files (recommended).
    [property: JsonPropertyName("files")] List<FixFile> Files,
    [property: JsonPropertyName("notes")] string? Notes
);

public sealed record FixFile(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("content")] string Content
);
