const CONTEXT = 3;

type Kind = ' ' | '-' | '+';
interface Op {
  kind: Kind;
  text: string;
}

function splitLines(text: string): string[] {
  if (text.length === 0) return [];
  const lines: string[] = [];
  let start = 0;
  for (let i = 0; i < text.length; i++) {
    if (text[i] !== '\n') continue;
    const end = i > start && text[i - 1] === '\r' ? i - 1 : i;
    lines.push(text.slice(start, end));
    start = i + 1;
  }
  if (start < text.length) lines.push(text.slice(start));
  return lines;
}

function diffOps(a: string[], b: string[]): Op[] {
  // Compare integer ids in the LCS loop. Long model instructions can recur on many lines.
  const ids = new Map<string, number>();
  function lineId(line: string) {
    const id = ids.get(line) ?? ids.size;
    ids.set(line, id);
    return id;
  }
  const left = a.map(lineId);
  const right = b.map(lineId);
  const length = new Int32Array(b.length + 1);
  const crossing = new Int32Array(b.length + 1);
  const ops: Op[] = [];
  walk(0, a.length, 0, b.length);
  return ops;

  function walk(i: number, endA: number, j: number, endB: number): void {
    while (i < endA && j < endB && left[i] === right[j]) {
      ops.push({ kind: ' ', text: a[i++]! });
      j++;
    }
    if (endA - i > 1 && j < endB) {
      // A single insertion, deletion or replacement. Delete first on a tie, then match greedily.
      const oldCount = endA - i;
      const newCount = endB - j;
      const tail = Math.max(oldCount, newCount) - 1;
      if (tail <= Math.min(oldCount, newCount) && sameTail(endA, endB, tail)) {
        if (oldCount >= newCount) ops.push({ kind: '-', text: a[i++]! });
        else ops.push({ kind: '+', text: b[j++]! });
        walk(i, endA, j, endB);
        return;
      }
      const mid = i + Math.floor((endA - i) / 2);
      const cut = split(i, mid, endA, j, endB);
      walk(i, mid, j, cut);
      walk(mid, endA, cut, endB);
      return;
    }
    if (i < endA && j < endB) {
      // One old line left. Match its first occurrence, or delete it before adding anything.
      let match = j;
      while (match < endB && left[i] !== right[match]) match++;
      if (match < endB) {
        while (j < match) ops.push({ kind: '+', text: b[j++]! });
        ops.push({ kind: ' ', text: a[i++]! });
        j++;
      }
    }
    while (i < endA) ops.push({ kind: '-', text: a[i++]! });
    while (j < endB) ops.push({ kind: '+', text: b[j++]! });
  }

  function sameTail(endA: number, endB: number, count: number) {
    for (let n = 1; n <= count; n++) if (left[endA - n] !== right[endB - n]) return false;
    return true;
  }

  // Carry the column where the chosen path first reaches the middle row. Preserve the C# preview's
  // exact alignment of repeated lines by matching equal lines first and deleting on ties.
  function split(startA: number, mid: number, endA: number, startB: number, endB: number) {
    length.fill(0, startB, endB + 1);
    for (let i = endA - 1; i >= startA; i--) {
      if (i === mid - 1) {
        for (let j = startB; j <= endB; j++) crossing[j] = j;
      }
      let diagonal = 0;
      let diagonalCut = endB;
      for (let j = endB - 1; j >= startB; j--) {
        const below = length[j]!;
        const belowCut = crossing[j]!;
        if (left[i] === right[j]) {
          length[j] = diagonal + 1;
          crossing[j] = diagonalCut;
        } else if (below < length[j + 1]!) {
          length[j] = length[j + 1]!;
          crossing[j] = crossing[j + 1]!;
        }
        diagonal = below;
        diagonalCut = belowCut;
      }
    }
    return crossing[startB]!;
  }
}

/** Minimal unified diff generator used for change previews (LF line endings in the output). */
export const DiffTool = {
  /** A unified diff (with @@ hunks) between two versions of a file. */
  unified(filePath: string, before: string, after: string): string {
    let out = `--- a/${filePath}\n+++ b/${filePath}\n`;

    if (before === after) return out;
    const ops = diffOps(splitLines(before), splitLines(after));
    const changeIdx: number[] = [];
    ops.forEach((op, i) => {
      if (op.kind !== ' ') changeIdx.push(i);
    });
    if (changeIdx.length === 0) return out;

    // Group change indices into runs separated by more than 2*CONTEXT equal lines.
    const groups: Array<[number, number]> = [];
    let gStart = changeIdx[0]!;
    let gPrev = changeIdx[0]!;
    for (const ci of changeIdx.slice(1)) {
      if (ci - gPrev - 1 > 2 * CONTEXT) {
        groups.push([gStart, gPrev + 1]);
        gStart = ci;
      }
      gPrev = ci;
    }
    groups.push([gStart, gPrev + 1]);

    let lineA = 0;
    let lineB = 0;
    let previousEnd = 0;
    for (const [cs, ce] of groups) {
      const start = Math.max(cs - CONTEXT, 0);
      const end = Math.min(ce + CONTEXT, ops.length);
      // Between hunks all lines are unchanged.
      lineA += start - previousEnd;
      lineB += start - previousEnd;
      let aLen = 0;
      let bLen = 0;
      for (let i = start; i < end; i++) {
        if (ops[i]!.kind !== '+') aLen++;
        if (ops[i]!.kind !== '-') bLen++;
      }
      out += `@@ -${lineA + 1},${aLen} +${lineB + 1},${bLen} @@\n`;
      for (let i = start; i < end; i++) out += ops[i]!.kind + ops[i]!.text + '\n';
      lineA += aLen;
      lineB += bLen;
      previousEnd = end;
    }
    return out;
  },
};
