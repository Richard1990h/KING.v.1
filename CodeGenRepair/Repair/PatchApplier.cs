using System;
using System.Collections.Generic;
using System.Linq;

namespace CodeGenAI.Repair;

public static class PatchApplier
{
    public static IReadOnlyList<SourceFile> Apply(
        IReadOnlyList<SourceFile> current,
        IReadOnlyList<FixFile> changedFiles)
    {
        var map = current.ToDictionary(f => Normalize(f.Path), f => f.Content, StringComparer.OrdinalIgnoreCase);

        foreach (var fix in changedFiles)
        {
            var key = Normalize(fix.Path);
            map[key] = fix.Content ?? string.Empty;
        }

        return map.Select(kvp => new SourceFile(kvp.Key, kvp.Value)).ToList();
    }

    private static string Normalize(string path) => path.Replace("\\", "/").Trim();
}
