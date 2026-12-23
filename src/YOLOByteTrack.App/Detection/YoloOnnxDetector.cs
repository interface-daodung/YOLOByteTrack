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
        Yolox,
        PicoDet,
        DFine,
        RfDetr
    }

    private static readonly int[] YoloxStrides = [8, 16, 32];

    private readonly InferenceSession _session;
    private readonly string _inputName;
    private readonly string? _scaleFactorInputName;
    private readonly string? _origTargetSizesInputName;
    private readonly ModelFormat _format;
    private readonly int _inputSize;
    private volatile float _confThreshold;
    private volatile float _iouThreshold;
    private readonly string[] _classNames;
    private readonly float _minAspectRatio;
    private readonly float _maxAreaRatio;
    private readonly float _containmentRatio;
    private readonly float _containmentMinGrowth;

    // Bộ đệm tái sử dụng để tránh cấp phát ~2 MB/frame (GC pressure lớn trên CPU công nghiệp khi chạy 2 cam).
    private readonly DenseTensor<float> _inputTensor;
    private readonly NamedOnnxValue[] _singleInputValues;
    private readonly Mat _resizedMat = new();
    private readonly Mat _paddedMat;
    private readonly Mat _rgbMat = new();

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
            // Provider OpenVINO lỗi lúc tạo session (vd thiếu driver iGPU hoặc CPU dòng -F không có iGPU): chạy tiếp bằng CPU.
            Console.Error.WriteLine($"[WARN] Tạo session với OpenVINO ({settings.OpenVinoDevice}) thất bại - chuyển sang CPU. Gợi ý: đặt OpenVinoDevice='CPU' để chạy nhanh hơn.");
            using var cpuOptions = new SessionOptions();
            _session = new InferenceSession(modelPath, cpuOptions);
        }
        _inputName = _session.InputMetadata.Keys.FirstOrDefault(k =>
                !k.Equals("scale_factor", StringComparison.OrdinalIgnoreCase)
                && !k.Equals("orig_target_sizes", StringComparison.OrdinalIgnoreCase))
            ?? _session.InputMetadata.Keys.First();
        _scaleFactorInputName = _session.InputMetadata.Keys.FirstOrDefault(k => k.Equals("scale_factor", StringComparison.OrdinalIgnoreCase));
        _origTargetSizesInputName = _session.InputMetadata.Keys.FirstOrDefault(k => k.Equals("orig_target_sizes", StringComparison.OrdinalIgnoreCase));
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
        bool isRfDetrOut = _session.OutputMetadata.ContainsKey("dets") && _session.OutputMetadata.ContainsKey("labels");
        _format = ResolveFormat(settings.Format, _session.OutputMetadata.Values.First().Dimensions, _classNames.Length, _scaleFactorInputName is not null, _origTargetSizesInputName is not null, isRfDetrOut);
        _minAspectRatio = settings.MinAspectRatio;
        _maxAreaRatio = settings.MaxAreaRatio;
        _containmentRatio = settings.ContainmentSuppressionRatio;
        _containmentMinGrowth = settings.ContainmentMinGrowth;
        _inputTensor = new DenseTensor<float>([1, 3, _inputSize, _inputSize]);
        _singleInputValues = [NamedOnnxValue.CreateFromTensor(_inputName, _inputTensor)];
        _paddedMat = new Mat(_inputSize, _inputSize, MatType.CV_8UC3, new Scalar(114, 114, 114));
    }

    /// <summary>Kích thước cạnh vuông mà model ONNX mong đợi (px).</summary>
    public int InputSize => _inputSize;

    /// <summary>Định dạng model đã được nhận diện (dùng cho log / kiểm thử).</summary>
    public string FormatName => _format switch
    {
        ModelFormat.Yolox => "yolox",
        ModelFormat.PicoDet => "picodet",
        ModelFormat.DFine => "dfine",
        ModelFormat.RfDetr => "rfdetr",
        _ => "yolov8",
    };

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

    private static ModelFormat ResolveFormat(
        string? configured,
        int[] outputDims,
        int classCount,
        bool hasScaleFactor = false,
        bool hasOrigTargetSizes = false,
        bool isRfDetrOut = false)
    {
        switch ((configured ?? "auto").Trim().ToLowerInvariant())
        {
            case "dfine" or "d-fine":
                return ModelFormat.DFine;
            case "rfdetr" or "rf-detr":
                return ModelFormat.RfDetr;
            case "picodet" or "paddle" or "paddledetection":
                return ModelFormat.PicoDet;
            case "yolox":
                return ModelFormat.Yolox;
            case "yolov8" or "yolo11" or "ultralytics":
                return ModelFormat.YoloV8;
        }

        // auto: D-FINE export kèm postprocessor có input orig_target_sizes + output (labels, boxes, scores).
        if (hasOrigTargetSizes)
        {
            return ModelFormat.DFine;
        }

        // auto: RF-DETR export có 2 output: dets ([1,300,4]) + labels ([1,300,C+1] logits).
        if (isRfDetrOut)
        {
            return ModelFormat.RfDetr;
        }

        // auto: PaddleDetection PicoDet (export kèm MultiClassNMS) có 2 input: image + scale_factor,
        // output[0] dạng [N, 6] = [class_id, score, x1, y1, x2, y2].
        if (hasScaleFactor || (outputDims.Length == 2 && outputDims[1] == 6))
        {
            return ModelFormat.PicoDet;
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

        return _format switch
        {
            ModelFormat.PicoDet => DetectPicoDet(frame),
            ModelFormat.DFine => DetectDFine(frame),
            ModelFormat.RfDetr => DetectRfDetr(frame),
            _ => DetectYolo(frame),
        };
    }

    private List<DetectionResult> DetectYolo(Mat frame)
    {
        var (scale, padX, padY) = PreprocessLetterbox(frame);
        using var results = _session.Run(_singleInputValues);
        var output = results[0].AsTensor<float>();
        return _format == ModelFormat.Yolox
            ? PostprocessYolox(output, frame.Width, frame.Height, scale, padX, padY)
            : Postprocess(output, frame.Width, frame.Height, scale, padX, padY);
    }

    /// <summary>
    /// Suy luận D-FINE ONNX (export kèm postprocessor):
    /// - Input "images": RGB float32 [0..1], resize thẳng (keep_ratio=false) về NxN, NCHW.
    /// - Input "orig_target_sizes": int64 [1, 2] = [origWidth, origHeight].
    /// - Outputs: labels [1, N] int64, boxes [1, N, 4] xyxy pixel, scores [1, N] float32.
    /// </summary>
    private List<DetectionResult> DetectDFine(Mat frame)
    {
        using var resized = new Mat();
        Cv2.Resize(frame, resized, new Size(_inputSize, _inputSize), 0, 0, InterpolationFlags.Linear);
        using var rgb = new Mat();
        Cv2.CvtColor(resized, rgb, ColorConversionCodes.BGR2RGB);

        var imageTensor = new DenseTensor<float>([1, 3, _inputSize, _inputSize]);
        int channelLength = _inputSize * _inputSize;
        unsafe
        {
            byte* ptr = (byte*)rgb.DataPointer;
            for (int y = 0; y < _inputSize; y++)
            {
                int rowOffset = y * _inputSize;
                for (int x = 0; x < _inputSize; x++)
                {
                    int pixelIdx = (rowOffset + x) * 3;
                    int tensorIdx = rowOffset + x;
                    imageTensor.Buffer.Span[tensorIdx] = ptr[pixelIdx] / 255f;
                    imageTensor.Buffer.Span[channelLength + tensorIdx] = ptr[pixelIdx + 1] / 255f;
                    imageTensor.Buffer.Span[2 * channelLength + tensorIdx] = ptr[pixelIdx + 2] / 255f;
                }
            }
        }

        var sizeTensor = new DenseTensor<long>([1, 2]);
        sizeTensor[0, 0] = frame.Width;
        sizeTensor[0, 1] = frame.Height;

        var inputs = new List<NamedOnnxValue>
        {
            NamedOnnxValue.CreateFromTensor(_inputName, imageTensor),
            NamedOnnxValue.CreateFromTensor(_origTargetSizesInputName!, sizeTensor),
        };

        using var results = _session.Run(inputs);
        var labelsRes = results.First(r => r.Name.Equals("labels", StringComparison.OrdinalIgnoreCase)).AsTensor<long>();
        var boxesRes = results.First(r => r.Name.Equals("boxes", StringComparison.OrdinalIgnoreCase)).AsTensor<float>();
        var scoresRes = results.First(r => r.Name.Equals("scores", StringComparison.OrdinalIgnoreCase)).AsTensor<float>();

        int numDets = scoresRes.Dimensions.Length >= 2 ? scoresRes.Dimensions[1] : 0;
        var boxes = new List<Rect2d>();
        var scores = new List<float>();
        var classIds = new List<int>();
        for (int i = 0; i < numDets; i++)
        {
            float score = scoresRes[0, i];
            if (score < _confThreshold) continue;
            int clsId = (int)labelsRes[0, i];
            if (clsId < 0) continue;

            float x1 = Math.Clamp(boxesRes[0, i, 0], 0, frame.Width);
            float y1 = Math.Clamp(boxesRes[0, i, 1], 0, frame.Height);
            float x2 = Math.Clamp(boxesRes[0, i, 2], 0, frame.Width);
            float y2 = Math.Clamp(boxesRes[0, i, 3], 0, frame.Height);
            float bw = x2 - x1;
            float bh = y2 - y1;
            if (bw < 1f || bh < 1f) continue;

            boxes.Add(new Rect2d(x1, y1, bw, bh));
            scores.Add(score);
            classIds.Add(clsId);
        }

        return FinalizeDetections(boxes, scores, classIds, frame.Width, frame.Height);
    }

    /// <summary>
    /// Suy luận RF-DETR ONNX:
    /// - Input "input": RGB float32 chuẩn hóa ImageNet (mean=[0.485,0.456,0.406], std=[0.229,0.224,0.225]), resize thẳng NxN.
    /// - Outputs: dets [1, 300, 4] (cx, cy, w, h chuẩn hóa 0..1), labels [1, 300, numClasses+1] (logits -> sigmoid).
    /// </summary>
    private List<DetectionResult> DetectRfDetr(Mat frame)
    {
        using var resized = new Mat();
        Cv2.Resize(frame, resized, new Size(_inputSize, _inputSize), 0, 0, InterpolationFlags.Linear);
        using var rgb = new Mat();
        Cv2.CvtColor(resized, rgb, ColorConversionCodes.BGR2RGB);

        var imageTensor = new DenseTensor<float>([1, 3, _inputSize, _inputSize]);
        int channelLength = _inputSize * _inputSize;
        unsafe
        {
            byte* ptr = (byte*)rgb.DataPointer;
            for (int y = 0; y < _inputSize; y++)
            {
                int rowOffset = y * _inputSize;
                for (int x = 0; x < _inputSize; x++)
                {
                    int pixelIdx = (rowOffset + x) * 3;
                    int tensorIdx = rowOffset + x;
                    imageTensor.Buffer.Span[tensorIdx] = (ptr[pixelIdx] / 255f - 0.485f) / 0.229f;
                    imageTensor.Buffer.Span[channelLength + tensorIdx] = (ptr[pixelIdx + 1] / 255f - 0.456f) / 0.224f;
                    imageTensor.Buffer.Span[2 * channelLength + tensorIdx] = (ptr[pixelIdx + 2] / 255f - 0.406f) / 0.225f;
                }
            }
        }

        var inputs = new List<NamedOnnxValue>
        {
            NamedOnnxValue.CreateFromTensor(_inputName, imageTensor),
        };

        using var results = _session.Run(inputs);
        var detsRes = results.First(r => r.Name.Equals("dets", StringComparison.OrdinalIgnoreCase)).AsTensor<float>();
        var logitsRes = results.First(r => r.Name.Equals("labels", StringComparison.OrdinalIgnoreCase)).AsTensor<float>();

        int numQueries = logitsRes.Dimensions[1];
        int numLogits = logitsRes.Dimensions[2];
        int validClasses = _classNames.Length > 0 ? Math.Min(_classNames.Length, numLogits) : numLogits;

        var boxes = new List<Rect2d>();
        var scores = new List<float>();
        var classIds = new List<int>();
        for (int q = 0; q < numQueries; q++)
        {
            float bestProb = 0f;
            int bestCls = 0;
            for (int c = 0; c < validClasses; c++)
            {
                float logit = logitsRes[0, q, c];
                float prob = 1f / (1f + MathF.Exp(-logit));
                if (prob > bestProb)
                {
                    bestProb = prob;
                    bestCls = c;
                }
            }

            if (bestProb < _confThreshold) continue;

            float cx = detsRes[0, q, 0] * frame.Width;
            float cy = detsRes[0, q, 1] * frame.Height;
            float bw = detsRes[0, q, 2] * frame.Width;
            float bh = detsRes[0, q, 3] * frame.Height;
            float x1 = Math.Clamp(cx - bw / 2f, 0, frame.Width);
            float y1 = Math.Clamp(cy - bh / 2f, 0, frame.Height);
            float x2 = Math.Clamp(cx + bw / 2f, 0, frame.Width);
            float y2 = Math.Clamp(cy + bh / 2f, 0, frame.Height);
            if (x2 - x1 < 1f || y2 - y1 < 1f) continue;

            boxes.Add(new Rect2d(x1, y1, x2 - x1, y2 - y1));
            scores.Add(bestProb);
            classIds.Add(bestCls);
        }

        return FinalizeDetections(boxes, scores, classIds, frame.Width, frame.Height);
    }

    /// <summary>
    /// Suy luận PaddleDetection PP-PicoDet (export với TestReader.fuse_normalize=true + MultiClassNMS):
    /// - Input "image": RGB float32 [0..255] (KHÔNG chia 255), resize thẳng (keep_ratio=false) về NxN, NCHW.
    /// - Input "scale_factor": [1, 2] = [N / origH, N / origW].
    /// - Output [0]: [numDet, 6] với mỗi dòng [class_id, score, x1, y1, x2, y2] đã quy về pixel gốc.
    /// </summary>
    private List<DetectionResult> DetectPicoDet(Mat frame)
    {
        using var resized = new Mat();
        Cv2.Resize(frame, resized, new Size(_inputSize, _inputSize), 0, 0, InterpolationFlags.Cubic);
        using var rgb = new Mat();
        Cv2.CvtColor(resized, rgb, ColorConversionCodes.BGR2RGB);

        var imageTensor = new DenseTensor<float>([1, 3, _inputSize, _inputSize]);
        int channelLength = _inputSize * _inputSize;
        unsafe
        {
            byte* ptr = (byte*)rgb.DataPointer;
            for (int y = 0; y < _inputSize; y++)
            {
                int rowOffset = y * _inputSize;
                for (int x = 0; x < _inputSize; x++)
                {
                    int pixelIdx = (rowOffset + x) * 3;
                    int tensorIdx = rowOffset + x;
                    imageTensor.Buffer.Span[tensorIdx] = ptr[pixelIdx];
                    imageTensor.Buffer.Span[channelLength + tensorIdx] = ptr[pixelIdx + 1];
                    imageTensor.Buffer.Span[2 * channelLength + tensorIdx] = ptr[pixelIdx + 2];
                }
            }
        }

        var inputs = new List<NamedOnnxValue>
        {
            NamedOnnxValue.CreateFromTensor(_inputName, imageTensor),
        };
        if (_scaleFactorInputName is not null)
        {
            var scaleTensor = new DenseTensor<float>([1, 2]);
            scaleTensor[0, 0] = (float)_inputSize / Math.Max(1, frame.Height);
            scaleTensor[0, 1] = (float)_inputSize / Math.Max(1, frame.Width);
            inputs.Add(NamedOnnxValue.CreateFromTensor(_scaleFactorInputName, scaleTensor));
        }

        using var results = _session.Run(inputs);
        var output = results[0].AsTensor<float>();
        var dims = output.Dimensions;
        if (dims.Length < 2 || dims[0] == 0 || dims[1] < 6)
        {
            return [];
        }

        var boxes = new List<Rect2d>();
        var scores = new List<float>();
        var classIds = new List<int>();
        for (int i = 0; i < dims[0]; i++)
        {
            int clsId = (int)MathF.Round(output[i, 0]);
            float score = output[i, 1];
            if (clsId < 0 || score < _confThreshold)
            {
                continue;
            }

            float x1 = Math.Clamp(output[i, 2], 0, frame.Width);
            float y1 = Math.Clamp(output[i, 3], 0, frame.Height);
            float x2 = Math.Clamp(output[i, 4], 0, frame.Width);
            float y2 = Math.Clamp(output[i, 5], 0, frame.Height);
            float bw = x2 - x1;
            float bh = y2 - y1;
            if (bw < 1f || bh < 1f)
            {
                continue;
            }

            boxes.Add(new Rect2d(x1, y1, bw, bh));
            scores.Add(score);
            classIds.Add(clsId);
        }

        return FinalizeDetections(boxes, scores, classIds, frame.Width, frame.Height);
    }

    private (float Scale, int PadX, int PadY) PreprocessLetterbox(Mat frame)
    {
        float scale = Math.Min((float)_inputSize / frame.Width, (float)_inputSize / frame.Height);
        int newW = (int)Math.Round(frame.Width * scale);
        int newH = (int)Math.Round(frame.Height * scale);
        // YOLOX đệm ảnh về góc trên-trái; YOLOv8/YOLO11 đệm giữa khung.
        bool isYolox = _format == ModelFormat.Yolox;
        int padX = isYolox ? 0 : (_inputSize - newW) / 2;
        int padY = isYolox ? 0 : (_inputSize - newH) / 2;

        Cv2.Resize(frame, _resizedMat, new Size(newW, newH), 0, 0, InterpolationFlags.Linear);
        _paddedMat.SetTo(new Scalar(114, 114, 114));
        using (var roi = new Mat(_paddedMat, new Rect(padX, padY, newW, newH)))
        {
            _resizedMat.CopyTo(roi);
        }

        // YOLOX dùng ảnh BGR thô (0..255); YOLOv8/YOLO11 dùng RGB chuẩn hoá (0..1).
        Mat source = _paddedMat;
        if (!isYolox)
        {
            Cv2.CvtColor(_paddedMat, _rgbMat, ColorConversionCodes.BGR2RGB);
            source = _rgbMat;
        }

        int channelLength = _inputSize * _inputSize;
        var span = _inputTensor.Buffer.Span;
        int step = (int)source.Step();
        unsafe
        {
            byte* basePtr = (byte*)source.DataPointer;
            if (isYolox)
            {
                for (int y = 0; y < _inputSize; y++)
                {
                    byte* row = basePtr + y * step;
                    int rowOffset = y * _inputSize;
                    for (int x = 0; x < _inputSize; x++)
                    {
                        int pi = x * 3;
                        int ti = rowOffset + x;
                        span[ti] = row[pi];
                        span[channelLength + ti] = row[pi + 1];
                        span[2 * channelLength + ti] = row[pi + 2];
                    }
                }
            }
            else
            {
                const float inv255 = 1f / 255f;
                for (int y = 0; y < _inputSize; y++)
                {
                    byte* row = basePtr + y * step;
                    int rowOffset = y * _inputSize;
                    for (int x = 0; x < _inputSize; x++)
                    {
                        int pi = x * 3;
                        int ti = rowOffset + x;
                        span[ti] = row[pi] * inv255;
                        span[channelLength + ti] = row[pi + 1] * inv255;
                        span[2 * channelLength + ti] = row[pi + 2] * inv255;
                    }
                }
            }
        }

        return (scale, padX, padY);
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
        float conf = _confThreshold;
        float invScale = 1f / scale;

        ReadOnlySpan<float> flat = output is DenseTensor<float> dense ? dense.Buffer.Span : default;
        bool useFlat = !flat.IsEmpty && !channelsFirst;

        int anchorIndex = 0;
        foreach (int stride in YoloxStrides)
        {
            int grid = _inputSize / stride;
            for (int gy = 0; gy < grid && anchorIndex < numAnchors; gy++)
            {
                for (int gx = 0; gx < grid && anchorIndex < numAnchors; gx++, anchorIndex++)
                {
                    float obj;
                    if (useFlat)
                    {
                        int rowBase = anchorIndex * numFeatures;
                        obj = flat[rowBase + 4];
                        // Loại sớm: vì cls score <= 1.0 nên nếu obj < conf thì tích obj*cls chắc chắn < conf (~95% anchor bị bỏ ngay).
                        if (obj < conf) continue;

                        float bestClassScore = 0f;
                        int bestClassId = 0;
                        for (int c = 0; c < numClasses; c++)
                        {
                            float cls = flat[rowBase + 5 + c];
                            if (cls > bestClassScore)
                            {
                                bestClassScore = cls;
                                bestClassId = c;
                            }
                        }

                        float score = obj * bestClassScore;
                        if (score < conf) continue;

                        float cx = (flat[rowBase] + gx) * stride;
                        float cy = (flat[rowBase + 1] + gy) * stride;
                        float w = MathF.Exp(flat[rowBase + 2]) * stride;
                        float h = MathF.Exp(flat[rowBase + 3]) * stride;

                        float x1 = Math.Clamp((cx - w * 0.5f - padX) * invScale, 0, origWidth);
                        float y1 = Math.Clamp((cy - h * 0.5f - padY) * invScale, 0, origHeight);
                        float x2 = Math.Clamp((cx + w * 0.5f - padX) * invScale, 0, origWidth);
                        float y2 = Math.Clamp((cy + h * 0.5f - padY) * invScale, 0, origHeight);
                        float bw = x2 - x1;
                        float bh = y2 - y1;
                        if (bw < 1f || bh < 1f) continue;

                        boxes.Add(new Rect2d(x1, y1, bw, bh));
                        scores.Add(score);
                        classIds.Add(bestClassId);
                    }
                    else
                    {
                        obj = channelsFirst ? output[0, 4, anchorIndex] : output[0, anchorIndex, 4];
                        if (obj < conf) continue;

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
                        if (score < conf) continue;

                        float rawCx = channelsFirst ? output[0, 0, anchorIndex] : output[0, anchorIndex, 0];
                        float rawCy = channelsFirst ? output[0, 1, anchorIndex] : output[0, anchorIndex, 1];
                        float rawW = channelsFirst ? output[0, 2, anchorIndex] : output[0, anchorIndex, 2];
                        float rawH = channelsFirst ? output[0, 3, anchorIndex] : output[0, anchorIndex, 3];

                        float cx = (rawCx + gx) * stride;
                        float cy = (rawCy + gy) * stride;
                        float w = MathF.Exp(rawW) * stride;
                        float h = MathF.Exp(rawH) * stride;

                        float x1 = Math.Clamp((cx - w * 0.5f - padX) * invScale, 0, origWidth);
                        float y1 = Math.Clamp((cy - h * 0.5f - padY) * invScale, 0, origHeight);
                        float x2 = Math.Clamp((cx + w * 0.5f - padX) * invScale, 0, origWidth);
                        float y2 = Math.Clamp((cy + h * 0.5f - padY) * invScale, 0, origHeight);
                        float bw = x2 - x1;
                        float bh = y2 - y1;
                        if (bw < 1f || bh < 1f) continue;

                        boxes.Add(new Rect2d(x1, y1, bw, bh));
                        scores.Add(score);
                        classIds.Add(bestClassId);
                    }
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

    public void Dispose()
    {
        _resizedMat.Dispose();
        _paddedMat.Dispose();
        _rgbMat.Dispose();
        _session.Dispose();
    }
}
