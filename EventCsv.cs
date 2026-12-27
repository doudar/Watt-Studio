using Microsoft.VisualBasic.FileIO;
using System.Text;

namespace WattStudio;

// Each row represents an interval with a single pair of readings at its start.
sealed record EventCsv(string Reference, string Unit, Alignment Mode)
{
    public const string Header = "Sensor,Reference,Field,Unit,Event,Alignment,Start,Last,Bins,Reference at start,Sensor at start";
    public sealed record Entry(string Sensor, string Field, string Kind, Alignment Mode, long Start, long Last, int Bins,
        double Baseline, double? Value)
    {
        public string StartText => PositionText(Start);
        public string LastText => PositionText(Last);
        string PositionText(long tick) => Mode == Alignment.Clock
            ? DateTimeOffset.FromUnixTimeSeconds(tick).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            : tick.ToString(CultureInfo.InvariantCulture);
    }
    public List<Entry> Rows { get; } = [];

    public static EventCsv? TryRead(string path)
    {
        using var input = new TextFieldParser(path, Encoding.UTF8) { HasFieldsEnclosedInQuotes = true };
        input.SetDelimiters(",");
        if (input.ReadFields() is not { } header || !header.SequenceEqual(Header.Split(','))) return null;
        ActivityImport.CheckSize(path);

        EventCsv? report = null;
        while (!input.EndOfData)
        {
            long line = input.LineNumber;
            var row = input.ReadFields();
            if (row == null || row.Length != header.Length || string.IsNullOrWhiteSpace(row[0]) ||
                string.IsNullOrWhiteSpace(row[1]) || string.IsNullOrWhiteSpace(row[2]) || string.IsNullOrWhiteSpace(row[4]) ||
                !Enum.TryParse<Alignment>(row[5], out var mode) || !Enum.IsDefined(mode) ||
                !Position(row[6], mode, out long start) || !Position(row[7], mode, out long last) ||
                !int.TryParse(row[8], NumberStyles.None, CultureInfo.InvariantCulture, out int bins) ||
                bins < 1 || last - start != bins - 1 || !Reading(row[9], out double baseline))
                throw new InvalidDataException($"Invalid event on line {line}.");

            report ??= new(row[1], row[3], mode);
            if (report.Reference != row[1] || report.Unit != row[3] || report.Mode != mode)
                throw new InvalidDataException($"The reference, unit or alignment changed on line {line}.");
            double? value = null;
            if (row[10] != "")
            {
                if (!Reading(row[10], out double n)) throw new InvalidDataException($"Invalid sensor value on line {line}.");
                value = n;
            }
            report.Rows.Add(new(row[0], row[2], row[4], mode, start, last, bins, baseline, value));
        }
        return report ?? throw new InvalidDataException("The Events CSV contains no events.");
    }

    static bool Reading(string text, out double n) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out n) && double.IsFinite(n);

    static bool Position(string text, Alignment mode, out long tick)
    {
        if (mode != Alignment.Clock)
        {
            bool valid = int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index);
            tick = index;
            return valid;
        }
        bool parsed = DateTimeOffset.TryParseExact(text, "yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var timestamp);
        tick = timestamp.ToUnixTimeSeconds();
        return parsed;
    }
}
