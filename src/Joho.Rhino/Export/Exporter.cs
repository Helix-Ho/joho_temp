using System.Drawing;
using System.Drawing.Imaging;
using Joho.Data;
using Joho.Drawing;
using Rhino;
using Rhino.Display;
using Rhino.DocObjects;
using Rhino.FileIO;
using Rhino.Geometry;

namespace Joho.Export;

public enum ExportFormat { Pdf, Png, Jpg, Svg, Dxf, Dwg }

/// <param name="Check">DXF·DWG를 다시 읽어 본 결과. 그림·PDF에는 없다.</param>
public sealed record ExportResult(string Section, string Format, string Path, long Bytes, List<string> Warnings, CadCheck? Check);

/// <summary>쓴 DXF·DWG를 Rhino로 다시 읽어 쓴 것과 견준 결과.</summary>
public sealed record CadCheck(bool Ok, int LayersWritten, int LayersRead, int ObjectsWritten, int ObjectsRead, List<string> Problems);

/// <summary>
/// 도면 한 장을 파일 하나로 내보낸다.
/// PDF·PNG·JPG·SVG는 A3 종이(레이아웃)를 인쇄 색·인쇄 폭으로 찍는다.
/// DXF·DWG는 1:1 도면과 축척배로 키운 도곽을 모델 공간에 담는다. 레이어는 'J-…'(평평한 이름), 색은 ACI 번호, 개체는 모두 레이어를 따른다.
/// </summary>
public static class Exporter
{
    public const int DefaultDpi = 300;

    public static string Extension(ExportFormat format) => format.ToString().ToLowerInvariant();

    public static bool TryParseFormat(string text, out ExportFormat format)
    {
        var key = text.Trim().TrimStart('.').ToLowerInvariant();
        if (key == "jpeg") key = "jpg";
        foreach (var value in Enum.GetValues<ExportFormat>())
            if (Extension(value) == key) { format = value; return true; }
        format = default;
        return false;
    }

    /// <summary>파일 이름(확장자 제외): "도면번호 도면명". 파일 이름에 못 쓰는 글자는 '_'로 바꾼다.</summary>
    public static string FileName(SectionFrame frame)
    {
        var name = string.IsNullOrWhiteSpace(frame.Data.Number) ? frame.Data.Name : $"{frame.Data.Number.Trim()} {frame.Data.Name}";
        var bad = System.IO.Path.GetInvalidFileNameChars().Concat(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }).ToHashSet();
        var clean = new string(name.Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        return clean.Length == 0 ? "도면" : clean;
    }

    /// <summary>내보낼 폴더의 기본값: 3dm 파일이 있는 폴더, 저장 전이면 바탕화면.</summary>
    public static string DefaultFolder(RhinoDoc doc)
    {
        var folder = string.IsNullOrEmpty(doc.Path) ? null : System.IO.Path.GetDirectoryName(doc.Path);
        return string.IsNullOrEmpty(folder) ? System.Environment.GetFolderPath(System.Environment.SpecialFolder.Desktop) : folder;
    }

    /// <summary>여러 도면 × 여러 형식. 같은 이름의 파일이 있으면 덮어쓴다.</summary>
    /// <param name="combinedPdf">주면 고른 도면을 모두 담은 PDF 하나를 이 이름으로 더 쓴다(쪽 순서는 도면 번호 순).</param>
    public static List<ExportResult> Export(RhinoDoc doc, IReadOnlyList<SectionFrame> frames, IReadOnlyList<ExportFormat> formats, string folder, int dpi = DefaultDpi, string? combinedPdf = null)
    {
        if (frames.Count == 0) throw new ArgumentException("내보낼 도면이 없습니다.");
        if (formats.Count == 0) throw new ArgumentException("형식을 하나 이상 고르세요.");
        if (string.IsNullOrWhiteSpace(folder) || !System.IO.Path.IsPathRooted(folder)) throw new ArgumentException("폴더는 전체 경로로 주어야 합니다.");
        if (dpi is < 50 or > 1200) throw new ArgumentException("해상도는 50~1200 dpi입니다.");
        Directory.CreateDirectory(folder);
        // 같은 이름의 도면이 둘이면 파일이 서로 덮어쓴다. 먼저 알려준다.
        var names = frames.Select(FileName).ToList();
        var clash = names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (clash is not null) throw new InvalidOperationException($"도면 이름이 같아 파일 이름이 겹칩니다: {clash.Key}. 도면명이나 도면 번호를 다르게 하세요.");
        combinedPdf = string.IsNullOrWhiteSpace(combinedPdf) ? null : combinedPdf.Trim();
        if (combinedPdf is not null)
        {
            if (combinedPdf.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) combinedPdf = combinedPdf[..^4];
            if (combinedPdf.Length == 0 || combinedPdf.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 || combinedPdf.Contains('/') || combinedPdf.Contains('\\'))
                throw new ArgumentException("합본 PDF의 이름은 폴더 없이 파일 이름만 줍니다.");
            if (names.Contains(combinedPdf, StringComparer.OrdinalIgnoreCase))
                throw new ArgumentException($"합본 PDF의 이름이 도면 파일 이름과 같습니다: {combinedPdf}");
        }

        var results = new List<ExportResult>();
        for (var i = 0; i < frames.Count; i++)
        {
            var frame = Current(doc, frames[i], out var warnings);
            foreach (var format in formats.Distinct())
            {
                var path = System.IO.Path.Combine(folder, names[i] + "." + Extension(format));
                var notes = new List<string>(warnings);
                CadCheck? check = null;
                switch (format)
                {
                    case ExportFormat.Dxf or ExportFormat.Dwg: check = WriteCad(doc, frame, path, notes); break;
                    default: WritePage(doc, frame, format, path, dpi, notes); break;
                }
                results.Add(new ExportResult(frame.Data.Name, Extension(format), path, new FileInfo(path).Length, notes, check));
            }
            ExportLog.Record(doc, frame);
        }
        if (combinedPdf is not null)
        {
            // 도면 번호 순. 번호가 없는 도면은 뒤에, 주어진 순서대로.
            var ordered = frames.Select((f, i) => (Frame: f, Index: i))
                .OrderBy(x => string.IsNullOrEmpty(x.Frame.Data.Number) ? 1 : 0)
                .ThenBy(x => x.Frame.Data.Number, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Index)
                .Select(x => SectionStore.Find(doc, x.Frame.Data.Id))
                .ToList();
            var path = System.IO.Path.Combine(folder, combinedPdf + ".pdf");
            if (File.Exists(path)) File.Delete(path);
            var pdf = FilePdf.Create();
            foreach (var frame in ordered) pdf.AddPage(PageSettings(doc, frame, dpi, raster: false));
            pdf.Write(path);
            if (!File.Exists(path)) throw new InvalidOperationException("파일을 쓰지 못했습니다: " + path);
            results.Add(new ExportResult($"합본 {ordered.Count}장", "pdf", path, new FileInfo(path).Length, new List<string>(), null));
        }
        return results;
    }

    /// <summary>도면 한 장을 PNG로(파일 없이). 에이전트가 결과를 눈으로 볼 때 쓴다.</summary>
    public static byte[] Image(RhinoDoc doc, SectionFrame frame, int dpi, out List<string> warnings)
    {
        frame = Current(doc, frame, out warnings);
        using var bitmap = Capture(doc, frame, dpi);
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }

    // 도면이 없거나 모델보다 낡았으면 먼저 다시 만든다.
    private static SectionFrame Current(RhinoDoc doc, SectionFrame frame, out List<string> warnings)
    {
        warnings = new List<string>();
        frame = SectionStore.Find(doc, frame.Data.Id);
        var input = DrawingEngine.Collect(doc, frame, materialize: false);
        if (!DrawingService.HasDrawing(frame) || !DrawingService.IsCurrent(doc, frame, input) || SheetLayout.Find(doc, frame) is null)
        {
            var result = DrawingService.Update(doc, frame);
            warnings.AddRange(result.Warnings);
            frame = SectionStore.Find(doc, frame.Data.Id);
        }
        else warnings.AddRange(DrawingService.Warnings(doc, frame));
        return frame;
    }

    // ---- 종이: PDF, SVG, PNG, JPG

    private static ViewCaptureSettings PageSettings(RhinoDoc doc, SectionFrame frame, int dpi, bool raster)
    {
        var page = SheetLayout.Find(doc, frame) ?? throw new InvalidOperationException($"'{frame.Data.Name}'의 레이아웃이 없습니다.");
        return new ViewCaptureSettings(page, dpi)
        {
            OutputColor = ViewCaptureSettings.ColorMode.PrintColor,
            RasterMode = raster,
            DrawBackground = false,
            DrawGrid = false,
            DrawAxis = false,
            DrawMargins = false,
            DrawClippingPlanes = false,
            DrawLights = false,
            DrawSelectedObjectsOnly = false,
            UsePrintWidths = true,
        };
    }

    // 종이를 인쇄 색·인쇄 폭으로 그린 그림. 화면 캡처(CaptureToBitmap)는 화면 색으로 나오므로 인쇄 미리보기를 쓴다.
    private static Bitmap Capture(RhinoDoc doc, SectionFrame frame, int dpi)
    {
        var page = SheetLayout.Find(doc, frame) ?? throw new InvalidOperationException($"'{frame.Data.Name}'의 레이아웃이 없습니다.");
        var mm = RhinoMath.UnitScale(doc.PageUnitSystem, UnitSystem.Millimeters);
        var size = new Size((int)Math.Round(page.PageWidth * mm / 25.4 * dpi), (int)Math.Round(page.PageHeight * mm / 25.4 * dpi));
        var image = page.GetPreviewImage(size, false) ?? throw new InvalidOperationException("그림을 만들지 못했습니다.");
        // 미리보기는 종이 가장자리에 테두리 선을 한 줄 그린다. 지운다.
        using (var g = Graphics.FromImage(image))
        using (var white = new System.Drawing.Pen(Color.White, 1))
        {
            g.DrawRectangle(white, 0, 0, image.Width - 1, image.Height - 1);
            g.DrawRectangle(white, 1, 1, image.Width - 3, image.Height - 3);
        }
        return image;
    }

    private static void WritePage(RhinoDoc doc, SectionFrame frame, ExportFormat format, string path, int dpi, List<string> warnings)
    {
        if (File.Exists(path)) File.Delete(path);
        switch (format)
        {
            case ExportFormat.Pdf:
            {
                var pdf = FilePdf.Create();
                pdf.AddPage(PageSettings(doc, frame, dpi, raster: false));
                pdf.Write(path);
                break;
            }
            case ExportFormat.Svg:
            {
                var svg = ViewCapture.CaptureToSvg(PageSettings(doc, frame, dpi, raster: false))
                    ?? throw new InvalidOperationException("SVG를 만들지 못했습니다.");
                svg.Save(path);
                break;
            }
            case ExportFormat.Png:
            {
                using var bitmap = Capture(doc, frame, dpi);
                bitmap.Save(path, ImageFormat.Png);
                break;
            }
            case ExportFormat.Jpg:
            {
                // JPG에는 투명이 없다. 흰 종이 위에 올린다.
                using var bitmap = Capture(doc, frame, dpi);
                using var flat = new Bitmap(bitmap.Width, bitmap.Height, PixelFormat.Format24bppRgb);
                using (var g = Graphics.FromImage(flat))
                {
                    g.Clear(Color.White);
                    g.DrawImage(bitmap, 0, 0, bitmap.Width, bitmap.Height);
                }
                flat.Save(path, ImageFormat.Jpeg);
                break;
            }
            default: throw new NotSupportedException(format.ToString());
        }
        if (!File.Exists(path)) throw new InvalidOperationException("파일을 쓰지 못했습니다: " + path);
    }

    // ---- CAD: DXF, DWG

    private static CadCheck WriteCad(RhinoDoc doc, SectionFrame frame, string path, List<string> warnings)
    {
        var std = JohoDoc.GetStandard(doc);
        var settings = JohoDoc.GetSettings(doc);
        var place = DrawingWriter.Place(doc, frame, allocate: false);
        var sourceLayers = DrawingLayers.Existing(doc);
        // 도곽 왼쪽 아래를 원점에 둔다.
        var move = Transform.Translation(-place.Origin.X, -place.Origin.Y, 0);

        using var temp = RhinoDoc.CreateHeadless(null);
        temp.ModelUnitSystem = doc.ModelUnitSystem;
        temp.ModelAbsoluteTolerance = doc.ModelAbsoluteTolerance;
        // CAD 파일의 글자 높이는 실제 크기 그대로 쓴다.
        temp.ModelSpaceAnnotationScalingEnabled = false;
        temp.LayoutSpaceAnnotationScalingEnabled = false;
        temp.ModelSpaceHatchScalingEnabled = false;
        // DWG의 글자 스타일에는 주석 스타일의 글꼴이 들어간다. 표준 글꼴로 맞춘다.
        var font = DrawingLayers.TitleFont(std, place.Paper);
        if (font is not null)
        {
            var style = temp.DimStyles.Current;
            style.Font = font;
            temp.DimStyles.Modify(style, style.Id, true);
        }

        var layers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int Layer(string name)
        {
            if (layers.TryGetValue(name, out var index)) return index;
            var layer = new Layer { Name = name };
            if (std.FindLayer(name) is { } def)
            {
                var (r, g, b) = Aci.ToBytes(DrawingRules.DisplayAci(std, def, settings.Unclassified));
                layer.Color = Color.FromArgb(r, g, b);
                if (!def.IsContinuous) layer.LinetypeIndex = DrawingLayers.EnsureLinetype(temp, std, def.Linetype);
                if (!def.Plot) layer.PlotWeight = -1;
            }
            return layers[name] = temp.Layers.Add(layer);
        }
        string LayerName(int sourceIndex) =>
            sourceLayers.TryGetValue(sourceIndex, out var name) ? name : doc.Layers[sourceIndex]?.Name ?? std.Rules.Unclassified;

        var patterns = new Dictionary<int, int>();
        int Pattern(int sourceIndex)
        {
            if (patterns.TryGetValue(sourceIndex, out var index)) return index;
            var source = doc.HatchPatterns[sourceIndex];
            var found = temp.HatchPatterns.FindName(source.Name);
            return patterns[sourceIndex] = found?.Index ?? temp.HatchPatterns.Add(source);
        }

        // 치수와 지시선은 치수 스타일에 묶여 있다. 그 스타일(개체별 재정의 포함)을 CAD 파일용 문서에 옮긴다.
        // 주석 축척은 풀어서 실제 크기로 적는다(글자와 같은 규칙).
        var styles = new Dictionary<string, Guid>();
        Guid Style(AnnotationBase annotation, bool generated)
        {
            var parent = doc.DimStyles.FindId(annotation.DimensionStyleId) ?? doc.DimStyles.Current;
            var effective = annotation.GetDimensionStyle(parent);
            var factor = generated || doc.ModelSpaceAnnotationScalingEnabled ? effective.DimensionScale : 1.0;
            var key = annotation.HasPropertyOverrides ? "" : $"{parent.Id}|{factor:r}";
            if (key.Length > 0 && styles.TryGetValue(key, out var known)) return known;
            var baked = new DimensionStyle();
            baked.CopyFrom(effective);
            if (Math.Abs(factor - 1) > 1e-9) baked.ScaleLengthValues(factor);
            baked.DimensionScale = 1.0;
            // 스타일 그대로면 그 이름, 개체가 고쳐 쓴 것(끝 모양이 다른 지시선 등)은 '이름-1, -2 …'.
            var name = key.Length > 0 ? parent.Name : parent.Name + "-1";
            for (var n = 2; temp.DimStyles.FindName(name) is not null; n++) name = $"{parent.Name}-{n}";
            baked.Name = name;
            var index = temp.DimStyles.Add(baked, false);
            if (index < 0) return temp.DimStyles.Current.Id;
            var id = temp.DimStyles[index].Id;
            if (key.Length > 0) styles[key] = id;
            return id;
        }

        // 모델 공간에서 보이는 글자 높이 = 글자 높이 × 모델 공간 축척(주석 축척이 켜져 있을 때).
        GeometryBase Convert(GeometryBase geometry, bool generated)
        {
            switch (geometry)
            {
                case TextEntity text:
                    // 다른 문서의 주석 스타일에 묶인 글자는 옮겨지지 않는다. 이 문서의 스타일로 다시 만든다.
                    var copy = TextEntity.Create(text.PlainText, text.Plane, temp.DimStyles.Current, false, 0, 0);
                    if (text.Font is not null) copy.Font = text.Font;
                    copy.TextHeight = text.TextHeight * (generated || doc.ModelSpaceAnnotationScalingEnabled ? text.DimensionScale : 1.0);
                    copy.Justification = text.Justification;
                    copy.DimensionScale = 1.0;
                    return copy;
                case AnnotationBase annotation:
                    var styleId = Style(annotation, generated);
                    var marked = (AnnotationBase)annotation.Duplicate();
                    if (marked.HasPropertyOverrides) marked.ClearPropertyOverrides();
                    marked.DimensionStyleId = styleId;
                    if (annotation is LinearDimension { UseDefaultTextPoint: false } source && marked is LinearDimension placed) CadTextPoint(source, placed, generated);
                    return marked;
                case Hatch hatch:
                    var duplicate = (Hatch)hatch.Duplicate();
                    duplicate.PatternIndex = Pattern(hatch.PatternIndex);
                    return duplicate;
                default:
                    return geometry.Duplicate();
            }
        }

        // 자리를 정한 치수 숫자(shift). Rhino의 DWG 쓰기는 그 자리를 숫자의 가운데가 아니라 글자가 시작하는 끝으로,
        // 치수선에서 글자 간격만큼 더 먼 곳으로 적는다(Rhino 8에서 잰 값. 기본 자리의 숫자는 가운데로 맞게 적는다).
        // CAD 파일용 사본에서 그만큼 미리 옮겨 두어 파일의 숫자가 도면과 같은 자리에 오게 한다.
        void CadTextPoint(LinearDimension source, LinearDimension placed, bool generated)
        {
            if (!source.GetTextRectangle(out var corners) || corners is not { Length: >= 2 }) return;
            var effective = source.GetDimensionStyle(doc.DimStyles.FindId(source.DimensionStyleId) ?? doc.DimStyles.Current);
            var factor = generated || doc.ModelSpaceAnnotationScalingEnabled ? effective.DimensionScale : 1.0;
            var half = corners[0].DistanceTo(corners[1]) / 2 * factor;
            var gap = effective.TextGap * factor;
            // 글자가 읽히는 방향(왼쪽에서 오른쪽, 세로면 아래에서 위)과 글자가 놓이는 쪽(그 방향에서 선의 위).
            var x = placed.Plane.XAxis;
            var reading = x.X < -1e-6 || (Math.Abs(x.X) <= 1e-6 && x.Y < 0) ? -1.0 : 1.0;
            var side = new Vector3d(-x.Y, x.X, 0) * reading * placed.Plane.YAxis >= 0 ? 1.0 : -1.0;
            var at = placed.TextPosition;
            placed.TextPosition = new Point2d(at.X + reading * half, at.Y - side * gap);
        }

        // 도곽은 표준 블록 하나로 넣는다(정의는 종이 크기, 삽입은 축척배).
        int TitleBlock()
        {
            var geometry = new List<GeometryBase>();
            var attributes = new List<ObjectAttributes>();
            var solid = temp.HatchPatterns.FindName("Solid")?.Index ?? 0;
            foreach (var member in DrawingLayers.TitleBlock(std, place.Paper))
            {
                GeometryBase g;
                switch (member.Geometry)
                {
                    case TextEntity text:
                        var label = TextEntity.Create(text.PlainText, text.Plane, temp.DimStyles.Current, false, 0, 0);
                        if (text.Font is not null) label.Font = text.Font;
                        label.TextHeight = text.TextHeight;
                        label.Justification = text.Justification;
                        label.DimensionScale = 1.0;
                        g = label;
                        break;
                    case Hatch hatch:
                        var fill = (Hatch)hatch.Duplicate();
                        fill.PatternIndex = solid;
                        g = fill;
                        break;
                    default:
                        g = member.Geometry.Duplicate();
                        break;
                }
                geometry.Add(g);
                attributes.Add(new ObjectAttributes { LayerIndex = Layer(member.Layer) });
            }
            var index = temp.InstanceDefinitions.Add(place.Paper.TitleBlock, "JOHO 도곽", Point3d.Origin, geometry, attributes);
            return index >= 0 ? index : throw new InvalidOperationException("도곽 블록을 만들지 못했습니다.");
        }

        // 만든 것 + 이 도곽 안에 덧그린 것(보이는 것만). 채움을 먼저 넣어 선 아래에 깔리게 한다.
        var objects = DrawingWriter.Generated(doc, frame.Data.Id).ToList();
        if (settings.ShowAdditions) objects.AddRange(DrawingWriter.AdditionsIn(doc, place.Bounds).Where(o => !o.IsHidden));
        var written = 0;
        var blockLayers = new List<int>();
        var hasTitle = false;
        // 무늬 채움은 Rhino 문서에서는 선이다. CAD 파일에는 절단면을 다시 구해 해치 하나로 쓴다.
        if (objects.Any(o => o.Attributes.GetUserString(JohoKeys.Part) == JohoKeys.PartPattern))
        {
            var cut = DrawingEngine.Compute(DrawingEngine.Collect(doc, frame, cutOnly: true));
            var toSheet = move * DrawingWriter.ToSheet(frame, place);
            foreach (var region in cut.Regions)
            {
                var fill = DrawingRules.FillFor(region.Class);
                if (fill is null || fill.IsSolid) continue;
                var loops = new List<Curve> { region.Outer.DuplicateCurve() };
                loops.AddRange(region.Holes.Select(h => h.DuplicateCurve()));
                foreach (var loop in loops) loop.Transform(toSheet);
                var hatches = Hatch.Create(loops, DrawingLayers.EnsureHatchPattern(temp, fill.Pattern), fill.Rotation * Math.PI / 180, fill.Scale, temp.ModelAbsoluteTolerance);
                foreach (var hatch in hatches ?? Array.Empty<Hatch>())
                {
                    hatch.BasePoint = Point3d.Origin;   // 시트의 왼쪽 아래(Rhino 문서의 무늬 선과 같은 기준)
                    if (temp.Objects.AddHatch(hatch, new ObjectAttributes { LayerIndex = Layer(fill.Layer) }) != Guid.Empty) written++;
                }
            }
        }
        foreach (var obj in objects.OrderBy(o => o.Geometry is Hatch ? 0 : 1))
        {
            var part = obj.Attributes.GetUserString(JohoKeys.Part);
            if (part == JohoKeys.PartPattern) continue;
            if (part == JohoKeys.PartTitle) { hasTitle = true; continue; }
            if (obj is InstanceObject) { warnings.Add("덧그린 블록은 CAD 파일로 옮기지 않았습니다."); continue; }
            var attributes = new ObjectAttributes
            {
                LayerIndex = Layer(LayerName(obj.Attributes.LayerIndex)),
                LinetypePatternScale = obj.Attributes.LinetypePatternScale,
            };
            // JOHO가 만든 것(도면, 주기 요소)은 문서의 주석 설정과 상관없이 종이 크기 × 축척으로 놓여 있다.
            var ours = !string.IsNullOrEmpty(obj.Attributes.GetUserString(JohoKeys.Generated)) || !string.IsNullOrEmpty(obj.Attributes.GetUserString(JohoKeys.Annotation));
            var geometry = Convert(obj.Geometry, ours);
            geometry.Transform(move);
            // 선과 호가 이어진 곡선(상세 표시의 둥근 모서리, 변경 구름)은 CAD 파일에서 조각마다 한 개체가 된다.
            // 여기서 조각으로 나눠 넣는다: 파일의 내용은 같고, 쓴 수와 되읽은 수가 같아진다.
            var pieces = geometry is PolyCurve joined && !joined.IsPolyline() ? joined.Explode().Cast<GeometryBase>().ToArray() : new[] { geometry };
            foreach (var piece in pieces)
            {
                if (temp.Objects.Add(piece, attributes) == Guid.Empty) warnings.Add($"옮기지 못한 개체가 있습니다({obj.ObjectType}).");
                else written++;
            }
        }
        if (hasTitle)
        {
            var block = TitleBlock();
            blockLayers.AddRange(temp.InstanceDefinitions[block].GetObjects().Select(o => o.Attributes.LayerIndex));
            var insert = new ObjectAttributes { LayerIndex = Layer("J-BORD-FORM") };
            if (temp.Objects.AddInstanceObject(block, Transform.Scale(Point3d.Origin, place.Scale), insert) != Guid.Empty) written++;
        }

        var options = new FileDwgWriteOptions
        {
            ColorMethod = FileDwgWriteOptions.ColorMethodType.ACI,
            FullLayerPath = false,
            Version = FileDwgWriteOptions.AutocadVersion.Acad2013,
            UseLWPolylines = true,
            // 직선과 호가 이어진 선은 LINE과 ARC로 나눠 쓴다(나누지 않으면 스플라인이 된다).
            SplitPolycurves = true,
        };
        if (File.Exists(path)) File.Delete(path);
        if (!FileDwg.Write(path, temp, options) || !File.Exists(path))
            throw new InvalidOperationException("파일을 쓰지 못했습니다: " + path);

        var usedLayers = temp.Objects.Select(o => o.Attributes.LayerIndex).Concat(blockLayers)
            .Distinct().Select(i => temp.Layers[i].Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var extent = BoundingBox.Empty;
        foreach (var obj in temp.Objects) extent.Union(obj.Geometry.GetBoundingBox(true));
        var check = ReadBack(path, usedLayers, written, extent);
        if (!check.Ok) warnings.AddRange(check.Problems);
        return check;
    }

    // 쓴 파일을 다시 읽어 레이어 이름, 개체 수, 범위가 쓴 것과 같은지 본다.
    // (호와 직선이 섞인 선은 CAD에서 여러 개체로 나뉠 수 있어, 개체 수는 줄지 않았는지만 본다.)
    private static CadCheck ReadBack(string path, HashSet<string> layers, int written, BoundingBox extent)
    {
        var problems = new List<string>();
        using var back = RhinoDoc.CreateHeadless(null);
        if (!FileDwg.Read(path, back, new FileDwgReadOptions { ModelUnits = UnitSystem.Millimeters }))
            return new CadCheck(false, layers.Count, 0, written, 0, new List<string> { "쓴 파일을 다시 읽지 못했습니다." });
        var readLayers = back.Layers.Where(l => l is { IsDeleted: false }).Select(l => l.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var name in layers)
            if (!readLayers.Contains(name)) problems.Add($"다시 읽은 파일에 레이어 {name}이(가) 없습니다.");
        var objects = back.Objects.Where(o => o.Attributes.Space == ActiveSpace.ModelSpace).ToList();
        if (objects.Count < written) problems.Add($"개체가 줄었습니다: 쓴 것 {written}, 읽은 것 {objects.Count}.");
        var box = BoundingBox.Empty;
        foreach (var obj in objects) box.Union(obj.Geometry.GetBoundingBox(true));
        if (extent.IsValid)
        {
            var tolerance = Math.Max(extent.Diagonal.Length * 1e-4, 1.0);
            if (!box.IsValid || box.Min.DistanceTo(extent.Min) > tolerance || box.Max.DistanceTo(extent.Max) > tolerance)
                problems.Add($"도면 범위가 다릅니다: 쓴 것 ({extent.Min.X:0},{extent.Min.Y:0})~({extent.Max.X:0},{extent.Max.Y:0}), 읽은 것 ({box.Min.X:0},{box.Min.Y:0})~({box.Max.X:0},{box.Max.Y:0}).");
        }
        return new CadCheck(problems.Count == 0, layers.Count, readLayers.Count(layers.Contains), written, objects.Count, problems);
    }
}
