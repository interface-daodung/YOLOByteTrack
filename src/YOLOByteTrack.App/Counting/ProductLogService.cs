namespace YOLOByteTrack.App.Counting;

/// <summary>
/// Ghi log lịch sử đếm sản phẩm ra file CSV.
/// </summary>
public sealed class ProductLogService
{
    private readonly string _csvPath;

    public ProductLogService(string csvPath)
    {
        _csvPath = Path.GetFullPath(csvPath);
        var dir = Path.GetDirectoryName(_csvPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        if (!File.Exists(_csvPath))
        {
            File.WriteAllText(_csvPath, "Timestamp,TrackId,ClassName,TotalCount\n");
        }
    }

    public void LogEvents(IEnumerable<CountEvent> events)
    {
        var lines = events.Select(e =>
            $"{e.Timestamp:yyyy-MM-dd HH:mm:ss.fff},{e.TrackId},{e.ClassName},{e.TotalCount}");

        File.AppendAllLines(_csvPath, lines);
    }
}
