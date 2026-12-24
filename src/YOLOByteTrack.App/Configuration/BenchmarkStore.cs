using System.Globalization;
using System.Text;
using System.Text.Json;

namespace YOLOByteTrack.App.Configuration;

public sealed record BenchmarkRecord(
    string ModelId,
    string ModelName,
    double Fps,
    int Counted,
    int GroundTruth,
    double AccuracyPct,
    string Notes,
    DateTimeOffset Timestamp,
    int Cam1Count = 0,
    int Cam2Count = 0,
    int TotalTrackIds = 0,
    double PerClassAccuracyPct = 0,
    string Mode = "video",
    double DurationSec = 0,
    long ProcessedFrames = 0,
    long SkippedFrames = 0,
    double SkipPct = 0,
    double AvgInferMs = 0,
    long TotalDetections = 0,
    bool RealTimePacing = false,
    string Status = "ok",
    string RunId = "",
    Dictionary<string, int>? Cam1ByClass = null,
    Dictionary<string, int>? Cam2ByClass = null,
    Dictionary<string, int>? FusionByClass = null,
    Dictionary<string, int>? GroundTruthByClass = null,
    string Device = "",
    string Provider = "");

/// <summary>
/// Lưu và đọc lịch sử điểm benchmark (FPS, độ trễ, tỷ lệ skip frame, số đếm từng lớp,
/// độ chính xác so với ground-truth) ra file JSON và hỗ trợ xuất CSV.
/// </summary>
public sealed class BenchmarkStore
{
    private const int MaxRecords = 200;
    private readonly string _filePath;
    private readonly object _lock = new();
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public BenchmarkStore(string? filePath = null)
    {
        _filePath = string.IsNullOrWhiteSpace(filePath)
            ? Path.Combine(Directory.GetCurrentDirectory(), "benchmarks.json")
            : filePath;
    }

    public string FilePath => Path.GetFullPath(_filePath);

    public IReadOnlyList<BenchmarkRecord> LoadAll()
    {
        lock (_lock)
        {
            if (!File.Exists(_filePath))
            {
                return [];
            }

            try
            {
                var json = File.ReadAllText(_filePath);
                return JsonSerializer.Deserialize<List<BenchmarkRecord>>(json, JsonOpts) ?? [];
            }
            catch
            {
                return [];
            }
        }
    }

    public BenchmarkRecord Add(BenchmarkRecord record)
    {
        lock (_lock)
        {
            var list = LoadAll().ToList();
            list.Insert(0, record);
            if (list.Count > MaxRecords)
            {
                list.RemoveRange(MaxRecords, list.Count - MaxRecords);
            }

            SaveUnsafe(list);
            return record;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            SaveUnsafe([]);
        }
    }

    public string ExportCsv()
    {
        var records = LoadAll();
        var sb = new StringBuilder();
        sb.AppendLine("Timestamp,RunId,Status,Mode,RealTimePacing,Device,Provider,ModelId,ModelName,DurationSec,Fps,AvgInferMs,ProcessedFrames,SkippedFrames,SkipPct,Cam1Count,Cam2Count,FusionCount,GroundTruth,AccuracyPct,PerClassAccuracyPct,TotalTrackIds,TotalDetections,Notes,FusionByClassJson,GroundTruthByClassJson");

        foreach (var r in records)
        {
            sb.Append(Csv(r.Timestamp.ToString("O", CultureInfo.InvariantCulture))).Append(',');
            sb.Append(Csv(r.RunId)).Append(',');
            sb.Append(Csv(r.Status)).Append(',');
            sb.Append(Csv(r.Mode)).Append(',');
            sb.Append(r.RealTimePacing ? "true" : "false").Append(',');
            sb.Append(Csv(r.Device)).Append(',');
            sb.Append(Csv(r.Provider)).Append(',');
            sb.Append(Csv(r.ModelId)).Append(',');
            sb.Append(Csv(r.ModelName)).Append(',');
            sb.Append(r.DurationSec.ToString("F2", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(r.Fps.ToString("F2", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(r.AvgInferMs.ToString("F2", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(r.ProcessedFrames).Append(',');
            sb.Append(r.SkippedFrames).Append(',');
            sb.Append(r.SkipPct.ToString("F2", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(r.Cam1Count).Append(',');
            sb.Append(r.Cam2Count).Append(',');
            sb.Append(r.Counted).Append(',');
            sb.Append(r.GroundTruth).Append(',');
            sb.Append(r.AccuracyPct.ToString("F2", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(r.PerClassAccuracyPct.ToString("F2", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(r.TotalTrackIds).Append(',');
            sb.Append(r.TotalDetections).Append(',');
            sb.Append(Csv(r.Notes)).Append(',');
            sb.Append(Csv(r.FusionByClass is null ? "" : JsonSerializer.Serialize(r.FusionByClass))).Append(',');
            sb.AppendLine(Csv(r.GroundTruthByClass is null ? "" : JsonSerializer.Serialize(r.GroundTruthByClass)));
        }

        return sb.ToString();
    }

    private void SaveUnsafe(List<BenchmarkRecord> list)
    {
        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(_filePath, JsonSerializer.Serialize(list, JsonOpts));
    }

    private static string Csv(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "";
        }

        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
        {
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        return value;
    }
}
