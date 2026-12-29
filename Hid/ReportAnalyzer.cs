using System.Text;

namespace MysticLite.Hid;

/// <summary>
/// Pure decoding/diffing of Feature Report 0x52 for the capture tool (no I/O, unit-testable).
/// Layout is the verified packed record table: see AGENTS.md.
/// </summary>
public static class ReportAnalyzer
{
    public readonly record struct RecordInfo(string Name, int Offset, bool HasLedCountPrefix)
    {
        public int Length => HasLedCountPrefix ? 11 : 10;
        public int End => Offset + Length; // exclusive
    }

    public readonly record struct ByteChange(int Offset, byte Old, byte New);

    public static readonly RecordInfo[] Records = BuildRecords();

    private static readonly string[] FieldNames = ["mode", "R", "G", "B", "level", "R2", "G2", "B2", "flags0", "flags1"];

    private static RecordInfo[] BuildRecords()
    {
        var list = new List<RecordInfo>
        {
            new("JRGB1", 0x01, false),
            new("Record 0x0B", 0x0B, false),
            new("Onboard A", 0x15, false),
            new("Onboard B", 0x1F, false),
            new("JARGB_V2_1", 0x29, true),
            new("JARGB_V2_2", 0x34, true),
            new("JARGB_V2_3", 0x3F, true),
            new("Onboard Dragon", 0x4A, false)
        };
        for (int off = 0x54; off <= 0xAE; off += 10) list.Add(new($"Record 0x{off:X2}", off, false));
        return list.ToArray();
    }

    public static string ModeName(byte mode) => mode switch
    {
        0x00 => "Off",
        0x01 => "Steady",
        0x02 => "Breathing",
        0x1A => "Rainbow",
        _ => "UNKNOWN"
    };

    public static bool IsKnownMode(byte mode) => ModeName(mode) != "UNKNOWN";

    public static RecordInfo? FindRecord(int offset)
    {
        foreach (RecordInfo r in Records)
            if (offset >= r.Offset && offset < r.End) return r;
        return null;
    }

    public static string FieldName(RecordInfo rec, int offset)
    {
        int rel = offset - rec.Offset;
        if (rec.HasLedCountPrefix)
        {
            if (rel == 0) return "ledcount";
            rel--;
        }
        return rel >= 0 && rel < FieldNames.Length ? FieldNames[rel] : $"+{rel}";
    }

    public static byte ModeOf(byte[] report, RecordInfo rec) => report[rec.Offset + (rec.HasLedCountPrefix ? 1 : 0)];

    public static List<ByteChange> Diff(byte[] before, byte[] after)
    {
        var changes = new List<ByteChange>();
        int n = Math.Min(before.Length, after.Length);
        for (int i = 0; i < n; i++)
            if (before[i] != after[i]) changes.Add(new ByteChange(i, before[i], after[i]));
        return changes;
    }

    public static string Describe(byte[] report, RecordInfo rec)
    {
        int p = rec.Offset;
        var sb = new StringBuilder();
        if (rec.HasLedCountPrefix) sb.Append($"leds=0x{report[p++]:X2} ");
        byte mode = report[p];
        byte level = report[p + 4];
        sb.Append($"mode=0x{mode:X2}({ModeName(mode)}) ");
        sb.Append($"rgb=#{report[p + 1]:X2}{report[p + 2]:X2}{report[p + 3]:X2} ");
        sb.Append($"level=0x{level:X2}(step={(level & 0x7F) >> 2},speed={level & 0x03}{((level & 0x80) != 0 ? ",hi" : "")}) ");
        sb.Append($"rgb2=#{report[p + 5]:X2}{report[p + 6]:X2}{report[p + 7]:X2} ");
        sb.Append($"flags={report[p + 8]:X2} {report[p + 9]:X2}");
        return sb.ToString();
    }

    public static string Hex(byte[] data, int start, int length)
    {
        var sb = new StringBuilder();
        int end = Math.Min(data.Length, start + length);
        for (int i = start; i < end; i++) sb.Append(data[i].ToString("X2")).Append(i + 1 < end ? " " : "");
        return sb.ToString();
    }

    /// <summary>Human-readable change list: grouped per record, with decoded before/after, plus stray bytes.</summary>
    public static List<string> FormatChanges(byte[] before, byte[] after)
    {
        var lines = new List<string>();
        List<ByteChange> changes = Diff(before, after);
        var seen = new HashSet<int>();

        foreach (RecordInfo rec in Records)
        {
            var mine = changes.Where(c => c.Offset >= rec.Offset && c.Offset < rec.End).ToList();
            if (mine.Count == 0) continue;
            seen.Add(rec.Offset);
            lines.Add($"{rec.Name} @0x{rec.Offset:X2}  fields: " +
                      string.Join(", ", mine.Select(c => $"{FieldName(rec, c.Offset)} {c.Old:X2}->{c.New:X2}")));
            lines.Add($"    before: {Describe(before, rec)}");
            lines.Add($"    after : {Describe(after, rec)}");
            lines.Add($"    raw   : {Hex(before, rec.Offset, rec.Length)}  =>  {Hex(after, rec.Offset, rec.Length)}");
        }

        var stray = changes.Where(c => FindRecord(c.Offset) is null).ToList();
        if (stray.Count > 0)
            lines.Add("outside the record table: " + string.Join(", ", stray.Select(c => $"[{c.Offset}/0x{c.Offset:X3}] {c.Old:X2}->{c.New:X2}")));

        return lines;
    }

    /// <summary>Mode bytes in use across all records (record name, mode value).</summary>
    public static List<(string Record, byte Mode)> ModesInUse(byte[] report) =>
        Records.Where(r => r.End <= report.Length).Select(r => (r.Name, ModeOf(report, r))).ToList();
}
