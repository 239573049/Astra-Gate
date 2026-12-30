using System.Text;

namespace Astra.Clients.Editing;

/// <summary>Minimal unified diff generator used for change previews.</summary>
public static class DiffTool
{
    private const int Context = 3;

    /// <summary>
    /// A unified diff (with @@ hunks) between two versions of a file, using LF line endings in the output.
    /// </summary>
    public static string Unified(string filePath, string before, string after)
    {
        var sb = new StringBuilder();
        sb.Append("--- a/").Append(filePath).Append('\n');
        sb.Append("+++ b/").Append(filePath).Append('\n');

        if (before == after) return sb.ToString();

        // Keep line slices in the input strings. A model catalog can repeat the same multi-KB instruction on many lines.
        var ids = new Dictionary<ReadOnlyMemory<char>, int>(new LineComparer());
        var lines = new List<ReadOnlyMemory<char>>();
        var a = SplitLines(before, ids, lines);
        var b = SplitLines(after, ids, lines);
        var ops = DiffOps(a, b);
        var changeIdx = new List<int>();
        for (var i = 0; i < ops.Count; i++)
            if (ops[i].Kind != ' ') changeIdx.Add(i);
        if (changeIdx.Count == 0) return sb.ToString();

        // Group change indices into runs separated by more than 2*Context equal lines.
        var groups = new List<(int Start, int End)>();
        var gStart = changeIdx[0];
        var gPrev = changeIdx[0];
        foreach (var ci in changeIdx.Skip(1))
        {
            if (ci - gPrev - 1 > 2 * Context) { groups.Add((gStart, gPrev + 1)); gStart = ci; }
            gPrev = ci;
        }
        groups.Add((gStart, gPrev + 1));

        var lineA = 0;
        var lineB = 0;
        var previousEnd = 0;
        foreach (var (cs, ce) in groups)
        {
            var start = Math.Max(cs - Context, 0);
            var end = Math.Min(ce + Context, ops.Count);
            // Between hunks all lines are unchanged.
            lineA += start - previousEnd;
            lineB += start - previousEnd;
            var aLen = 0;
            var bLen = 0;
            for (var i = start; i < end; i++)
            {
                if (ops[i].Kind != '+') aLen++;
                if (ops[i].Kind != '-') bLen++;
            }
            sb.Append($"@@ -{lineA + 1},{aLen} +{lineB + 1},{bLen} @@\n");
            for (var i = start; i < end; i++)
            {
                sb.Append(ops[i].Kind).Append(lines[ops[i].Line].Span).Append('\n');
            }
            lineA += aLen;
            lineB += bLen;
            previousEnd = end;
        }
        return sb.ToString();
    }

    private sealed class LineComparer : IEqualityComparer<ReadOnlyMemory<char>>
    {
        public bool Equals(ReadOnlyMemory<char> x, ReadOnlyMemory<char> y) => x.Span.SequenceEqual(y.Span);
        public int GetHashCode(ReadOnlyMemory<char> line) => string.GetHashCode(line.Span, StringComparison.Ordinal);
    }

    private static int[] SplitLines(string text, Dictionary<ReadOnlyMemory<char>, int> ids, List<ReadOnlyMemory<char>> lines)
    {
        if (text.Length == 0) return [];
        var result = new int[text.AsSpan().Count('\n') + (text[^1] == '\n' ? 0 : 1)];
        var start = 0;
        for (var i = 0; i < result.Length; i++)
        {
            var newline = text.IndexOf('\n', start);
            var end = newline < 0 ? text.Length : newline > start && text[newline - 1] == '\r' ? newline - 1 : newline;
            var line = text.AsMemory(start, end - start);
            if (!ids.TryGetValue(line, out var id))
            {
                id = lines.Count;
                ids.Add(line, id);
                lines.Add(line);
            }
            result[i] = id;
            start = newline + 1;
        }
        return result;
    }

    private static List<(char Kind, int Line)> DiffOps(int[] a, int[] b)
    {
        var ops = new List<(char, int)>(Math.Max(a.Length, b.Length));
        var length = new int[b.Length + 1];
        var crossing = new int[b.Length + 1];
        Walk(0, a.Length, 0, b.Length);
        return ops;

        void Walk(int i, int endA, int j, int endB)
        {
            while (i < endA && j < endB && a[i] == b[j])
            {
                ops.Add((' ', a[i++]));
                j++;
            }
            if (endA - i > 1 && j < endB)
            {
                // A single insertion, deletion or replacement is common even in huge files. When
                // both edits are needed, delete first and let Walk match any repeated line greedily.
                var oldCount = endA - i;
                var newCount = endB - j;
                var tail = Math.Max(oldCount, newCount) - 1;
                if (tail <= Math.Min(oldCount, newCount) &&
                    a.AsSpan(endA - tail, tail).SequenceEqual(b.AsSpan(endB - tail, tail)))
                {
                    if (oldCount >= newCount) ops.Add(('-', a[i++]));
                    else ops.Add(('+', b[j++]));
                    Walk(i, endA, j, endB);
                    return;
                }
                var mid = i + (endA - i) / 2;
                var cut = Split(i, mid, endA, j, endB);
                Walk(i, mid, j, cut);
                Walk(mid, endA, cut, endB);
                return;
            }
            if (i < endA && j < endB)
            {
                // One old line left. Match its first occurrence, or delete it before adding anything.
                var match = Array.IndexOf(b, a[i], j, endB - j);
                if (match >= 0)
                {
                    while (j < match) ops.Add(('+', b[j++]));
                    ops.Add((' ', a[i++]));
                    j++;
                }
            }
            while (i < endA) ops.Add(('-', a[i++]));
            while (j < endB) ops.Add(('+', b[j++]));
        }

        // Linear-space LCS. Carry the column where the chosen path first reaches the middle row.
        // Propagating the same steps (equal, then deletion on ties) preserves the exact alignment of
        // repeated lines. Both recursive halves reuse these two rows after saving the split point.
        int Split(int startA, int mid, int endA, int startB, int endB)
        {
            Array.Clear(length, startB, endB - startB + 1);
            for (var i = endA - 1; i >= startA; i--)
            {
                if (i == mid - 1)
                    for (var j = startB; j <= endB; j++) crossing[j] = j;
                var diagonal = 0;
                var diagonalCut = endB;
                for (var j = endB - 1; j >= startB; j--)
                {
                    var below = length[j];
                    var belowCut = crossing[j];
                    if (a[i] == b[j])
                    {
                        length[j] = diagonal + 1;
                        crossing[j] = diagonalCut;
                    }
                    else if (below < length[j + 1])
                    {
                        length[j] = length[j + 1];
                        crossing[j] = crossing[j + 1];
                    }
                    diagonal = below;
                    diagonalCut = belowCut;
                }
            }
            return crossing[startB];
        }
    }
}
