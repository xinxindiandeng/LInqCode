using LinqCode.Abstractions.Ai;

namespace LinqCode.AI.InlineEdit;

/// <summary>行级 LCS diff；超大文件退化为单个整体 hunk，避免 O(n²) 内存失控。</summary>
public static class DiffService
{
    private const int MaxLcsLines = 2500;

    public static IReadOnlyList<AiDiffHunk> Compute(string original, string proposed)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(proposed);
        if (string.Equals(original, proposed, StringComparison.Ordinal))
        {
            return [];
        }

        var oldLines = SplitLines(original);
        var newLines = SplitLines(proposed);
        if (oldLines.Length > MaxLcsLines || newLines.Length > MaxLcsLines)
        {
            return
            [
                new AiDiffHunk(
                    0,
                    oldLines.Length,
                    0,
                    newLines.Length,
                    original,
                    proposed),
            ];
        }

        var operations = BuildOperations(oldLines, newLines);
        var hunks = new List<AiDiffHunk>();
        var index = 0;
        while (index < operations.Count)
        {
            if (operations[index].Kind == DiffKind.Equal)
            {
                index++;
                continue;
            }

            var oldStart = operations[index].OldIndex;
            var newStart = operations[index].NewIndex;
            var oldText = new List<string>();
            var newText = new List<string>();
            while (index < operations.Count && operations[index].Kind != DiffKind.Equal)
            {
                var operation = operations[index];
                if (operation.Kind == DiffKind.Delete)
                {
                    oldText.Add(operation.Text);
                }
                else
                {
                    newText.Add(operation.Text);
                }

                index++;
            }

            hunks.Add(new AiDiffHunk(
                oldStart,
                oldText.Count,
                newStart,
                newText.Count,
                string.Join('\n', oldText),
                string.Join('\n', newText)));
        }

        return hunks;
    }

    private static List<DiffOperation> BuildOperations(string[] oldLines, string[] newLines)
    {
        var lengths = new int[oldLines.Length + 1, newLines.Length + 1];
        for (var oldIndex = oldLines.Length - 1; oldIndex >= 0; oldIndex--)
        {
            for (var newIndex = newLines.Length - 1; newIndex >= 0; newIndex--)
            {
                lengths[oldIndex, newIndex] = string.Equals(
                    oldLines[oldIndex],
                    newLines[newIndex],
                    StringComparison.Ordinal)
                    ? lengths[oldIndex + 1, newIndex + 1] + 1
                    : Math.Max(lengths[oldIndex + 1, newIndex], lengths[oldIndex, newIndex + 1]);
            }
        }

        var operations = new List<DiffOperation>(Math.Max(oldLines.Length, newLines.Length));
        var oldCursor = 0;
        var newCursor = 0;
        while (oldCursor < oldLines.Length && newCursor < newLines.Length)
        {
            if (string.Equals(oldLines[oldCursor], newLines[newCursor], StringComparison.Ordinal))
            {
                operations.Add(new DiffOperation(
                    DiffKind.Equal,
                    oldCursor,
                    newCursor,
                    oldLines[oldCursor]));
                oldCursor++;
                newCursor++;
            }
            else if (lengths[oldCursor + 1, newCursor] >= lengths[oldCursor, newCursor + 1])
            {
                operations.Add(new DiffOperation(
                    DiffKind.Delete,
                    oldCursor,
                    newCursor,
                    oldLines[oldCursor]));
                oldCursor++;
            }
            else
            {
                operations.Add(new DiffOperation(
                    DiffKind.Insert,
                    oldCursor,
                    newCursor,
                    newLines[newCursor]));
                newCursor++;
            }
        }

        while (oldCursor < oldLines.Length)
        {
            operations.Add(new DiffOperation(
                DiffKind.Delete,
                oldCursor,
                newCursor,
                oldLines[oldCursor]));
            oldCursor++;
        }

        while (newCursor < newLines.Length)
        {
            operations.Add(new DiffOperation(
                DiffKind.Insert,
                oldCursor,
                newCursor,
                newLines[newCursor]));
            newCursor++;
        }

        return operations;
    }

    private static string[] SplitLines(string text) =>
        text.Length == 0 ? [] : text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

    private enum DiffKind
    {
        Equal,
        Delete,
        Insert,
    }

    private sealed record DiffOperation(DiffKind Kind, int OldIndex, int NewIndex, string Text);
}