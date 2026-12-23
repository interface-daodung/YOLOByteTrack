using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;
using OpenCvSharp.Dnn;
using YOLOByteTrack.App.Configuration;

namespace YOLOByteTrack.App.Detection;

/// <summary>
/// Suy luận YOLOv8 / YOLO11 / YOLOX định dạng ONNX bằng Microsoft.ML.OnnxRuntime.
/// </summary>
public sealed class YoloOnnxDetector : IDisposable
{
    private enum ModelFormat
    {
        YoloV8,
        Yolox
    }

    private readonly InferenceSession _session;
    private readonly string _inputName;
    private readonly ModelFormat _format;
    private readonly int _inputSize;
    private volatile float _confThreshold;
    private volatile float _iouThreshold;
    private readonly string[] _classNames;
    private readonly float _minAspectRatio;
    private readonly float _maxAreaRatio;
    private readonly float _containmentRatio;
    private readonly float _containmentMinGrowth;

    public YoloOnnxDetector(ModelSettings settings)
    {
        var modelPath = Path.GetFullPath(settings.OnnxPath);
        if (!File.Exists(modelPath))
        {
            throw new FileNotFoundException(
                $"Không tìm thấy file model ONNX tại '{modelPath}'. Hãy chạy scripts/export_onnx.py trước.",
                modelPath);
        }

        var sessionOptions = new SessionOptions();
        bool openVino = !string.IsNullOrWhiteSpace(settings.OpenVinoDevice);
        if (openVino)
        {
            // OpenVINO EP chạy trên CPU hoặc Intel iGPU; op nào OpenVINO không hỗ trợ
            // sẽ tự động rơi về CPU EP (mặc định vẫn được bật).
            try
            {
                sessionOptions.AppendExecutionProvider_OpenVINO(settings.OpenVinoDevice.Trim());
                Console.WriteLine($"[INFO] ONNX Runtime: OpenVINO EP ({settings.OpenVinoDevice.Trim()})");
            }
            catch (Exception ex)
            {
                openVino = false;
                Console.Error.WriteLine($"[WARN] Không bật được OpenVINO EP ({settings.OpenVinoDevice}): {ex.Message} - dùng CPU.");
            }
        }
        else if (settings.UseGpu)
        {
            sessionOptions.AppendExecutionProvider_CUDA(0);
        }

        try
        {
            _session = new InferenceSession(modelPath, sessionOptions);
        }
        catch (Exception) when (openVino)
        {
            // Provider OpenVINO lỗi lúc tạo session (vd thiếu driver iGPU): chạy tiếp bằng CPU.
            Console.Error.WriteLine("[WARN] Tạo session với OpenVINO thất bại - chuyển sang CPU.");
            using var cpuOptions = new SessionOptions();
            _session = new InferenceSession(modelPath, cpuOptions);
        }
        _inputName = _session.InputMetadata.Keys.First();
        // Ưu tiên kích thước ghi trong model (NCHW: [1, 3, H, W]) để không phải sửa
        // cấu hình mỗi lần export model với imgsz khác. Nếu model dùng kích thước
        // động thì mới dùng Model:InputSize.
        var inputDims = _session.InputMetadata[_inputName].Dimensions;
        _inputSize = inputDims.Length == 4 && inputDims[2] > 0 && inputDims[3] > 0
            ? inputDims[3]
            : settings.InputSize;
        _confThreshold = settings.ConfidenceThreshold;
        _iouThreshold = settings.IouThreshold;
        _classNames = settings.ClassNames;
        _format = ResolveFormat(settings.Format, _session.OutputMetadata.Values.First().Dimensions, _classNames.Length);
        _minAspectRatio = settings.MinAspectRatio;
        _maxAreaRatio = settings.MaxAreaRatio;
        _containmentRatio = settings.ContainmentSuppressionRatio;
        _containmentMinGrowth = settings.ContainmentMinGrowth;
    }

    /// <summary>Kích thước cạnh vuông mà model ONNX mong đợi (px).</summary>
    public int InputSize => _inputSize;

    /// <summary>Định dạng model đã được nhận diện (dùng cho log / kiểm thử).</summary>
    public string FormatName => _format == ModelFormat.Yolox ? "yolox" : "yolov8";

    /// <summary>Ngưỡng tin cậy tối thiểu; chỉnh được lúc đang chạy từ dashboard.</summary>
    public float ConfidenceThreshold
    {
        get => _confThreshold;
        set => _confThreshold = Math.Clamp(value, 0.01f, 0.99f);
    }

    /// <summary>Ngưỡng IoU cho NMS; chỉnh được lúc đang chạy từ dashboard.</summary>
    public float IouThreshold
    {
        get => _iouThreshold;
        set => _iouThreshold = Math.Clamp(value, 0.01f, 0.99f);
    }

    /// <summary>
    /// Các box nhỏ nằm lọt trong box lớn vừa bị lọc ở lần <see cref="Detect"/> gần nhất.
    /// Được giữ lại để dashboard có thể bật hiển thị (màu cam) khi cần chẩn đoán.
    /// Không đưa vào tracker/đếm.
    /// </summary>
    public IReadOnlyList<DetectionResult> LastSuppressedDetections { get; private set; } = [];

    private static ModelFormat ResolveFormat(string? configured, int[] outputDims, int classCount)
    {
        switch ((configured ?? "auto").Trim().ToLowerInvariant())
        {
            case "yolox":
                return ModelFormat.Yolox;
            case "yolov8" or "yolo11" or "ultralytics":
                return ModelFormat.YoloV8;
        }

        // auto: YOLOX xuất [1, numAnchors, 5 + numClasses] (có objectness),
        // YOLOv8/YOLO11 xuất [1, 4 + numClasses, numAnchors].
        // Với YOLOX, chiều anchor luôn lớn hơn chiều feature (>= 6).
        if (outputDims.Length == 3 && outputDims[1] > outputDims[2] && outputDims[2] >= 6)
        {
            int features = outputDims[2];
            if (features == 85 || features >= 6)
            {
                return ModelFormat.Yolox;
            }
        }

        return ModelFormat.YoloV8;
    }

    public List<DetectionResult> Detect(Mat frame)
    {
        LastSuppressedDetections = [];
        if (frame.Empty())
        {
            return [];
        }

        var (inputTensor, scale, padX, padY) = PreprocessLetterbox(frame);
        var inputs = new List<NamedOnnxValue>
        {
            NamedOnnxValue.CreateFromTensor(_inputName, inputTensor)
        };

        using var results = _session.Run(inputs);
        var output = results[0].AsTensor<float>();
        return _format == ModelFormat.Yolox
            ? PostprocessYolox(output, frame.Width, frame.Height, scale, padX, padY)
            : Postprocess(output, frame.Width, frame.Height, scale, padX, padY);
    }

    private (DenseTensor<float> Tensor, float Scale, int PadX, int PadY) PreprocessLetterbox(Mat frame)
    {
        float scale = Math.Min((float)_inputSize / frame.Width, (float)_inputSize / frame.Height);
        int newW = (int)Math.Round(frame.Width * scale);
        int newH = (int)Math.Round(frame.Height * scale);
        // YOLOX đệm ảnh về góc trên-trái; YOLOv8/YOLO11 đệm giữa khung.
        int padX = _format == ModelFormat.Yolox ? 0 : (_inputSize - newW) / 2;
        int padY = _format == ModelFormat.Yolox ? 0 : (_inputSize - newH) / 2;

        using var resized = new Mat();
        Cv2.Resize(frame, resized, new Size(newW, newH));

        using var padded = new Mat(_inputSize, _inputSize, MatType.CV_8UC3, new Scalar(114, 114, 114));
        using var roi = new Mat(padded, new Rect(padX, padY, newW, newH));
        resized.CopyTo(roi);

        // YOLOX dùng ảnh BGR thô (0..255); YOLOv8/YOLO11 dùng RGB chuẩn hoá (0..1).
        Mat? rgb = null;
        if (_format == ModelFormat.YoloV8)
        {
            rgb = new Mat();
            Cv2.CvtColor(padded, rgb, ColorConversionCodes.BGR2RGB);
        }

        try
        {
            Mat source = rgb ?? padded;
            float divisor = _format == ModelFormat.Yolox ? 1f : 255f;
            var tensor = new DenseTensor<float>([1, 3, _inputSize, _inputSize]);
            int channelLength = _inputSize * _inputSize;

            unsafe
            {
                byte* ptr = (byte*)source.DataPointer;
                for (int y = 0; y < _inputSize; y++)
                {
                    int rowOffset = y * _inputSize;
                    for (int x = 0; x < _inputSize; x++)
                    {
                        int pixelIdx = (rowOffset + x) * 3;
                        int tensorIdx = rowOffset + x;
                        tensor.Buffer.Span[tensorIdx] = ptr[pixelIdx] / divisor;
                        tensor.Buffer.Span[channelLength + tensorIdx] = ptr[pixelIdx + 1] / divisor;
                        tensor.Buffer.Span[2 * channelLength + tensorIdx] = ptr[pixelIdx + 2] / divisor;
                    }
                }
            }

            return (tensor, scale, padX, padY);
        }
        finally
        {
            rgb?.Dispose();
        }
    }

    private List<DetectionResult> Postprocess(
        Tensor<float> output,
        int origWidth,
        int origHeight,
        float scale,
        int padX,
        int padY)
    {
        var dims = output.Dimensions;
        // YOLOv8/YOLO11 default ONNX output: [1, 4 + numClasses, numAnchors]
        bool channelsFirst = dims[1] < dims[2];
        int numFeatures = channelsFirst ? dims[1] : dims[2];
        int numAnchors = channelsFirst ? dims[2] : dims[1];
        int numClasses = numFeatures - 4;

        if (numClasses <= 0)
        {
            return [];
        }

        var boxes = new List<Rect2d>();
        var scores = new List<float>();
        var classIds = new List<int>();

        for (int i = 0; i < numAnchors; i++)
        {
            float maxScore = 0f;
            int bestClassId = 0;

            for (int c = 0; c < numClasses; c++)
            {
                float score = channelsFirst ? output[0, 4 + c, i] : output[0, i, 4 + c];
                if (score > maxScore)
                {
                    maxScore = score;
                    bestClassId = c;
                }
            }

            if (maxScore < _confThreshold)
            {
                continue;
            }

            float cx = channelsFirst ? output[0, 0, i] : output[0, i, 0];
            float cy = channelsFirst ? output[0, 1, i] : output[0, i, 1];
            float w = channelsFirst ? output[0, 2, i] : output[0, i, 2];
            float h = channelsFirst ? output[0, 3, i] : output[0, i, 3];

            float x1 = (cx - w / 2f - padX) / scale;
            float y1 = (cy - h / 2f - padY) / scale;
            float x2 = (cx + w / 2f - padX) / scale;
            float y2 = (cy + h / 2f - padY) / scale;

            x1 = Math.Clamp(x1, 0, origWidth);
            y1 = Math.Clamp(y1, 0, origHeight);
            x2 = Math.Clamp(x2, 0, origWidth);
            y2 = Math.Clamp(y2, 0, origHeight);

            float bw = x2 - x1;
            float bh = y2 - y1;
            if (bw < 1f || bh < 1f)
            {
                continue;
            }

            boxes.Add(new Rect2d(x1, y1, bw, bh));
            scores.Add(maxScore);
            classIds.Add(bestClassId);
        }

        return FinalizeDetections(boxes, scores, classIds, origWidth, origHeight);
    }

    /// <summary>
    /// YOLOX (Megvii) ONNX output: [1, numAnchors, 5 + numClasses] với
    /// cx, cy, w, h ở dạng thô theo grid, objectness và class score đã qua sigmoid.
    /// Cần giải mã grid/stride và nhân objectness với class score.
    /// </summary>
    private List<DetectionResult> PostprocessYolox(
        Tensor<float> output,
        int origWidth,
        int origHeight,
        float scale,
        int padX,
        int padY)
    {
        var dims = output.Dimensions;
        bool channelsFirst = dims[1] < dims[2];
        int numFeatures = channelsFirst ? dims[1] : dims[2];
        int numAnchors = channelsFirst ? dims[2] : dims[1];
        int numClasses = numFeatures - 5;

        if (numClasses <= 0)
        {
            return [];
        }

        var boxes = new List<Rect2d>();
        var scores = new List<float>();
        var classIds = new List<int>();

        int anchorIndex = 0;
        foreach (int stride in new[] { 8, 16, 32 })
        {
            int grid = _inputSize / stride;
            for (int gy = 0; gy < grid && anchorIndex < numAnchors; gy++)
            {
                for (int gx = 0; gx < grid && anchorIndex < numAnchors; gx++, anchorIndex++)
                {
                    float obj = channelsFirst ? output[0, 4, anchorIndex] : output[0, anchorIndex, 4];

                    float bestClassScore = 0f;
                    int bestClassId = 0;
                    for (int c = 0; c < numClasses; c++)
                    {
                        float cls = channelsFirst ? output[0, 5 + c, anchorIndex] : output[0, anchorIndex, 5 + c];
                        if (cls > bestClassScore)
                        {
                            bestClassScore = cls;
                            bestClassId = c;
                        }
                    }

                    float score = obj * bestClassScore;
                    if (score < _confThreshold)
                    {
                        continue;
                    }

                    float rawCx = channelsFirst ? output[0, 0, anchorIndex] : output[0, anchorIndex, 0];
                    float rawCy = channelsFirst ? output[0, 1, anchorIndex] : output[0, anchorIndex, 1];
                    float rawW = channelsFirst ? output[0, 2, anchorIndex] : output[0, anchorIndex, 2];
                    float rawH = channelsFirst ? output[0, 3, anchorIndex] : output[0, anchorIndex, 3];

                    float cx = (rawCx + gx) * stride;
                    float cy = (rawCy + gy) * stride;
                    float w = MathF.Exp(rawW) * stride;
                    float h = MathF.Exp(rawH) * stride;

                    float x1 = (cx - w / 2f - padX) / scale;
                    float y1 = (cy - h / 2f - padY) / scale;
                    float x2 = (cx + w / 2f - padX) / scale;
                    float y2 = (cy + h / 2f - padY) / scale;

                    x1 = Math.Clamp(x1, 0, origWidth);
                    y1 = Math.Clamp(y1, 0, origHeight);
                    x2 = Math.Clamp(x2, 0, origWidth);
                    y2 = Math.Clamp(y2, 0, origHeight);

                    float bw = x2 - x1;
                    float bh = y2 - y1;
                    if (bw < 1f || bh < 1f)
                    {
                        continue;
                    }

                    boxes.Add(new Rect2d(x1, y1, bw, bh));
                    scores.Add(score);
                    classIds.Add(bestClassId);
                }
            }
        }

        return FinalizeDetections(boxes, scores, classIds, origWidth, origHeight);
    }

    /// <summary>NMS + lọc hình học + lọc box lồng nhau, dùng chung cho mọi định dạng model.</summary>
    private List<DetectionResult> FinalizeDetections(
        List<Rect2d> boxes,
        List<float> scores,
        List<int> classIds,
        int origWidth,
        int origHeight)
    {
        if (boxes.Count == 0)
        {
            LastSuppressedDetections = [];
            return [];
        }

        CvDnn.NMSBoxes(boxes, scores, _confThreshold, _iouThreshold, out int[] indices);

        var candidates = new List<(Rect2d Box, float Score, int ClassId)>(indices.Length);
        float frameArea = Math.Max(1f, origWidth * (float)origHeight);
        foreach (int idx in indices)
        {
            var b = boxes[idx];

            // Lọc hình học: bỏ vùng bẹt ngang (băng tải bị nhận nhầm thành sản phẩm)
            // và vùng chiếm quá nhiều khung hình.
            if (_minAspectRatio > 0f && b.Height / Math.Max(1.0, b.Width) < _minAspectRatio)
            {
                continue;
            }
            if (_maxAreaRatio > 0f && b.Width * b.Height / frameArea > _maxAreaRatio)
            {
                continue;
            }

            candidates.Add((b, scores[idx], classIds[idx]));
        }

        // Lọc box lồng nhau. NMS chỉ bỏ box trùng khi IoU > ngưỡng, nên box nhỏ nằm
        // gọn bên trong lon (hoặc box bao trùm cả cụm lon) vẫn sống sót và tạo ra
        // track "ma": chúng không cắt vạch đếm nên không bị đếm, nhưng lại được vẽ
        // lên khung hình và làm tracker phải so khớp thêm mỗi frame.
        var suppressed = new List<(Rect2d Box, float Score, int ClassId)>();
        if (_containmentRatio > 0f && candidates.Count > 1)
        {
            candidates = SuppressContained(candidates, _containmentRatio, _containmentMinGrowth, suppressed);
        }

        LastSuppressedDetections = suppressed
            .Select(item => new DetectionResult(
                new Rect2f((float)item.Box.X, (float)item.Box.Y, (float)item.Box.Width, (float)item.Box.Height),
                item.Score,
                item.ClassId,
                item.ClassId < _classNames.Length ? _classNames[item.ClassId] : $"class_{item.ClassId}"))
            .ToList();

        var results = new List<DetectionResult>(candidates.Count);
        foreach (var (b, score, clsId) in candidates)
        {
            string clsName = clsId < _classNames.Length ? _classNames[clsId] : $"class_{clsId}";
            results.Add(new DetectionResult(
                new Rect2f((float)b.X, (float)b.Y, (float)b.Width, (float)b.Height),
                score,
                clsId,
                clsName));
        }

        return results;
    }

    /// <summary>
    /// Bỏ các detection nằm lọt trong một detection khác có cùng đối tượng:
    /// box nhỏ bị bao phủ ≥ <paramref name="containmentRatio"/> bởi box lớn hơn
    /// ít nhất <paramref name="minGrowth"/> lần diện tích. Giữ lại box tự thân lớn hơn
    /// (box "cha") để không mất lon thật khi hai lon chồng lên nhau một phần.
    /// </summary>
    private static List<(Rect2d Box, float Score, int ClassId)> SuppressContained(
        List<(Rect2d Box, float Score, int ClassId)> candidates,
        float containmentRatio,
        float minGrowth,
        List<(Rect2d Box, float Score, int ClassId)> suppressed)
    {
        var ordered = candidates.OrderByDescending(c => c.Score * (float)Math.Sqrt(c.Box.Width * c.Box.Height)).ToList();
        var kept = new List<(Rect2d Box, float Score, int ClassId)>(ordered.Count);

        foreach (var current in ordered)
        {
            double areaCur = Math.Max(1.0, current.Box.Width * current.Box.Height);
            bool swallowed = false;

            foreach (var other in kept)
            {
                // Chỉ lọc box lồng nhau khi cùng lớp; trên dây chuyền nhiều linh kiện,
                // part nhỏ thuộc lớp khác nằm phía trước part lớn vẫn phải giữ lại.
                if (current.ClassId != other.ClassId)
                {
                    continue;
                }

                double areaOther = Math.Max(1.0, other.Box.Width * other.Box.Height);
                double smaller = Math.Min(areaCur, areaOther);
                double larger = Math.Max(areaCur, areaOther);

                // Chỉ xét cặp box có kích thước chênh nhau rõ rệt; hai lon cùng cỡ
                // chồng nhau một phần vẫn phải giữ cả hai.
                if (larger < smaller * minGrowth)
                {
                    continue;
                }

                double interW = Math.Max(0.0, Math.Min(current.Box.X + current.Box.Width, other.Box.X + other.Box.Width)
                                             - Math.Max(current.Box.X, other.Box.X));
                double interH = Math.Max(0.0, Math.Min(current.Box.Y + current.Box.Height, other.Box.Y + other.Box.Height)
                                             - Math.Max(current.Box.Y, other.Box.Y));

                if (interW * interH / smaller >= containmentRatio)
                {
                    swallowed = true;
                    break;
                }
            }

            if (!swallowed)
            {
                kept.Add(current);
            }
            else
            {
                suppressed.Add(current);
            }
        }

        return kept;
    }

    public void Dispose() => _session.Dispose();
}
