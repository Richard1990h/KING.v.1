namespace CodeGenAI.Repair;

public sealed class RepairLoopOptions
{
    public int MaxAttempts { get; init; } = 5;
    public bool RequireCleanBuild { get; init; } = true;

    // Optional: if you have tests, set true and plug in a test runner.
    public bool RunTests { get; init; } = false;

    // Prevent huge files from blowing up prompt sizes.
    public int MaxFileCharsInPrompt { get; init; } = 40_000;
}
