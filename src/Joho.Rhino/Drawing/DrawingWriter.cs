using Joho.Data;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace Joho.Drawing;

/// <summary>도면 한 장이 모델 공간에서 차지하는 자리.</summary>
/// <param name="Origin">도곽 왼쪽 아래(모델 좌표).</param>
/// <param name="Scale">축척의 분모.</param>
public readonly record struct SheetPlace(Point3d Origin, int Scale, PaperDef Paper)
{
    public double Width => Paper.Width * Scale;
    public double Height => Paper.Height * Scale;
    public BoundingBox Bounds => new(Origin, Origin + new Vector3d(Width, Height, 0));
    /// <summary>종이 위 mm → 모델 좌표.</summary>
    public Point3d At(double x, double y) => Origin + new Vector3d(x * Scale, y * Scale, 0);
    /// <summary>도면 내용이 놓이는 칸(도면 칸에서 띠와 여백을 뺀 것)의 가운데.</summary>
    public Point3d ContentCenter
    {
        get { var c = Paper.ContentArea; return At((c[0] + c[2]) / 2, (c[1] + c[3]) / 2); }
    }
    /// <summary>도면 칸의 그 쪽(top, bottom, left, right) 끝에서 안으로 mm 들어온 자리. top·bottom은 Y, left·right는 X.</summary>
    public double FromFrame(string side, double mm)
    {
        var area = Paper.DrawingArea;
        return side switch
        {
            "top" => At(0, area[3] - mm).Y,
            "bottom" => At(0, area[1] + mm).Y,
            "left" => At(area[0] + mm, 0).X,
            _ => At(area[2] - mm, 0).X,
        };
    }
}

/// <param name="FitsPaper">그려진 내용이 종이의 도면 칸 안에 있는가(단면 사각형이 칸보다 큰 것은 상관없다).</param>
public sealed record WriteResult(int Lines, int Fills, Dictionary<string, int> ByLayer, bool FitsPaper, List<string> Warnings, double Seconds, int Unclassified)
{
    /// <summary>선이 도곽 안에서 움직였다(단면 사각형을 옮겼거나 크기·방향·축척을 바꿨다). 주기를 보낸 내용대로 다시 놓아야 한다.</summary>
    public bool Moved { get; init; }
}

/// <summary>
/// 엔진의 결과를 모델 공간에 1:1 도면으로 쓴다. 도곽은 축척배로 키워 놓는다.
/// 만든 개체에는 'joho.gen = 단면 id' 표식이 붙고, 다시 만들 때 그 표식이 있는 것만 바뀐다.
/// 사용자가 덧그린 것(표식 없는 것)은 건드리지 않는다.
/// </summary>
public static class DrawingWriter
{
    /// <summary>JOHO가 문서에 쓰는 중이면 true. 자동 갱신이 자기 변화를 다시 받지 않게 한다.</summary>
    public static bool Writing { get; private set; }

    private sealed class QuietScope : IDisposable
    {
        private readonly bool was = Writing;
        public QuietScope() => Writing = true;
        public void Dispose() => Writing = was;
    }

    /// <summary>이 범위 안의 문서 변화는 자동 갱신을 일으키지 않는다.</summary>
    public static IDisposable Quiet() => new QuietScope();

    public static IEnumerable<RhinoObject> Generated(RhinoDoc doc, string? sectionId = null)
    {
        var settings = new ObjectEnumeratorSettings
        {
            NormalObjects = true, LockedObjects = true, HiddenObjects = true, DeletedObjects = false, IncludeLights = false, IncludeGrips = false,
        };
        foreach (var obj in doc.Objects.GetObjectList(settings))
        {
            var id = obj.Attributes.GetUserString(JohoKeys.Generated);
            if (string.IsNullOrEmpty(id)) continue;
            if (sectionId is null || id == sectionId) yield return obj;
        }
    }

    public static int DeleteGenerated(RhinoDoc doc, string sectionId)
    {
        // 만든 것은 언제든 다시 만들 수 있으므로 실행 취소 기록에 남기지 않고 완전히 지운다.
        var recording = doc.UndoRecordingEnabled;
        doc.UndoRecordingEnabled = false;
        using var quiet = Quiet();
        try
        {
            var objects = Generated(doc, sectionId).ToList();
            foreach (var obj in objects)
            {
                var serial = obj.RuntimeSerialNumber;
                if (doc.Objects.Delete(obj, true, true)) doc.Objects.Purge(serial);
            }
            return objects.Count;
        }
        finally { doc.UndoRecordingEnabled = recording; }
    }

    /// <summary>단면이 없어진 도면(예: 단면 만들기를 실행 취소한 경우)을 지운다.</summary>
    public static int DeleteOrphans(RhinoDoc doc)
    {
        var alive = SectionStore.All(doc).Select(f => f.Data.Id).ToHashSet();
        var orphans = Generated(doc).Select(o => o.Attributes.GetUserString(JohoKeys.Generated)).Where(id => !alive.Contains(id)).Distinct().ToList();
        var count = 0;
        foreach (var id in orphans) count += DeleteGenerated(doc, id);
        // 단면이 사라진 도면의 축선·레벨 묶음(JOHO가 놓은 것)도 함께.
        var suffix = ":" + Annotator.RefSet;
        var stale = Additions(doc).Where(o => o.Attributes.GetUserString(JohoKeys.Annotation) is { Length: > 0 } tag
            && tag.EndsWith(suffix, StringComparison.Ordinal) && !alive.Contains(tag[..^suffix.Length])).Select(o => o.Id).ToList();
        if (stale.Count > 0)
        {
            using var quiet = Quiet();
            foreach (var id in stale) if (doc.Objects.Delete(id, true)) count++;
        }
        return count;
    }

    /// <summary>이 단면의 도면이 놓이는 자리. 아직 없으면 새 자리를 잡는다.</summary>
    public static SheetPlace Place(RhinoDoc doc, SectionFrame frame, bool allocate)
    {
        var paper = JohoDoc.GetStandard(doc).DefaultPaper;
        if (frame.Data.Origin is { Length: 2 } origin)
        {
            var place = new SheetPlace(new Point3d(origin[0], origin[1], 0), frame.Data.Scale, paper);
            // 축척을 키워서 옆 도면과 겹치게 되었으면 새 자리로 옮긴다.
            if (!allocate || !Overlaps(doc, frame, place)) return place;
        }
        else if (!allocate) throw new InvalidOperationException("아직 도면을 만들지 않았습니다.");
        return Allocate(doc, frame, paper);
    }

    private static IEnumerable<SheetPlace> OtherSheets(RhinoDoc doc, SectionFrame frame, PaperDef paper) =>
        SectionStore.All(doc).Where(f => f.Data.Id != frame.Data.Id && f.Data.Origin is { Length: 2 })
            .Select(f => new SheetPlace(new Point3d(f.Data.Origin![0], f.Data.Origin[1], 0), f.Data.SheetScale ?? f.Data.Scale, paper));

    private static bool Overlaps(RhinoDoc doc, SectionFrame frame, SheetPlace place)
    {
        var a = place.Bounds;
        foreach (var other in OtherSheets(doc, frame, place.Paper))
        {
            var b = other.Bounds;
            if (a.Min.X < b.Max.X && a.Max.X > b.Min.X && a.Min.Y < b.Max.Y && a.Max.Y > b.Min.Y) return true;
        }
        return false;
    }

    // 다른 도면들의 오른쪽 끝, 도면이 없으면 모델의 오른쪽에 둔다.
    private static SheetPlace Allocate(RhinoDoc doc, SectionFrame frame, PaperDef paper)
    {
        var others = OtherSheets(doc, frame, paper).ToList();
        double x, y;
        var width = paper.Width * frame.Data.Scale;
        if (others.Count > 0)
        {
            x = others.Max(o => o.Bounds.Max.X) + Math.Max(width, others.Max(o => o.Width)) * 0.1;
            y = others.Min(o => o.Origin.Y);
        }
        else
        {
            var box = Services.SectionService.ModelBounds(doc);
            if (!box.IsValid) box = new BoundingBox(Point3d.Origin, Point3d.Origin);
            x = box.Max.X + Math.Max(width * 0.5, 10_000);
            y = box.Min.Y;
        }
        return new SheetPlace(new Point3d(Math.Ceiling(x / 1000) * 1000, Math.Floor(y / 1000) * 1000, 0), frame.Data.Scale, paper);
    }

    /// <summary>그려진 선과 채움의 범위 [x0, y0, x1, y1] (도면 좌표). 그려진 것이 없으면 null.</summary>
    public static double[]? ContentBounds(EngineOutput output)
    {
        var box = BoundingBox.Empty;
        foreach (var line in output.Lines) box.Union(line.Curve.GetBoundingBox(true));
        foreach (var region in output.Regions) box.Union(region.Outer.GetBoundingBox(true));
        return box.IsValid ? new[] { box.Min.X, box.Min.Y, box.Max.X, box.Max.Y } : null;
    }

    /// <summary>
    /// 도면 좌표(원점 = 단면 사각형 왼쪽 아래) → 모델 공간. 단면 사각형을 내용이 놓이는 칸(도면 칸에서 띠와 여백을 뺀 것)의 가운데에 두고,
    /// 이 도면에 정해 둔 만큼(SectionData.SheetOffset, 종이 mm) 옮긴다.
    /// </summary>
    public static Transform ToSheet(SectionFrame frame, SheetPlace place)
    {
        var center = place.ContentCenter;
        return Transform.Translation(center.X - frame.Width / 2 + frame.Data.OffsetX * place.Scale, center.Y - frame.Height / 2 + frame.Data.OffsetY * place.Scale, 0);
    }

    public static WriteResult Write(RhinoDoc doc, SectionFrame frame, EngineOutput output)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var std = JohoDoc.GetStandard(doc);
        var settings = JohoDoc.GetSettings(doc);
        var project = JohoDoc.GetProject(doc);
        var warnings = new List<string>(output.Warnings);
        if (doc.ModelUnitSystem != UnitSystem.Millimeters)
            warnings.Add($"모델 단위가 mm가 아닙니다({doc.ModelUnitSystem}). JOHO는 mm 모델을 기준으로 하므로 종이 크기와 축척이 맞지 않습니다.");
        var place = Place(doc, frame, allocate: true);
        var paper = place.Paper;
        // 종이에 들어가는지는 단면 사각형이 아니라 그려진 내용으로 본다. 사각형을 넉넉히 잡아도 내용이 도면 칸 안이면 문제없는 도면이다.
        // 넘더라도 줄이지 않는다: 도면은 언제나 정한 축척 그대로다.
        var content = ContentBounds(output);
        var (overX, overY) = PaperFit.Overflow(paper, place.Scale, frame.Width, frame.Height, content, offsetX: frame.Data.OffsetX, offsetY: frame.Data.OffsetY);
        var fits = overX <= 0 && overY <= 0;
        if (!fits)
        {
            var parts = new List<string>();
            if (overX > 0) parts.Add($"가로 {overX:0}mm");
            if (overY > 0) parts.Add($"세로 {overY:0}mm");
            warnings.Add($"도면 내용이 A3 {PaperFit.ScaleText(place.Scale)}의 도면 칸 밖으로 나갑니다({string.Join(", ", parts)}). 맞는 축척: {PaperFit.ScaleText(PaperFit.SuggestScaleForContent(paper, frame.Width, frame.Height, content, frame.Data.OffsetX, frame.Data.OffsetY))}"
                + (frame.Data.SheetOffset is null ? "" : $" (종이에서 {frame.Data.OffsetX:0.#}, {frame.Data.OffsetY:0.#}mm 옮긴 자리 기준)"));
        }
        var toSheet = ToSheet(frame, place);
        var id = frame.Data.Id;
        // 도면의 자리나 축척이 바뀌면 도면이 종이 위에서 움직인다. 덧그린 것도 같이 옮긴다.
        SheetPlace? before = frame.Data.Origin is { Length: 2 } was
            ? new SheetPlace(new Point3d(was[0], was[1], 0), frame.Data.SheetScale ?? frame.Data.Scale, paper)
            : null;
        // 단면 사각형을 옮기거나 크기를 바꿔도, 종이에서 도면을 옮겨도 선이 움직인다(사각형은 내용 칸의 가운데에서 정해 둔 만큼 옮겨 놓인다).
        // 모델 좌표가 놓이는 자리를 지난번과 견주어, 덧그린 것을 얼마나 옮길지와 주기를 다시 놓을지를 정한다.
        var placed = Placed(frame, place);
        Vector3d? moved = null;
        var turned = false;
        if (before is not null && frame.Data.Placed is { Length: 8 } last)
        {
            foreach (var i in new[] { 0, 1, 2, 4, 5, 6 }) turned |= Math.Abs(placed[i] - last[i]) > 1e-9;
            if (!turned) moved = new Vector3d(placed[3] - last[3], placed[7] - last[7], 0);
        }
        var reanchor = false;
        var lines = 0;
        var fills = 0;

        // 도면은 모델에서 나온 결과다. 실행 취소 기록에 넣지 않는다(모델을 되돌리면 도면도 다시 만들어진다).
        var wasWriting = Writing;
        Writing = true;
        var recording = doc.UndoRecordingEnabled;
        doc.UndoRecordingEnabled = false;
        var redraw = doc.Views.RedrawEnabled;
        doc.Views.RedrawEnabled = false;
        try
        {
            DeleteGenerated(doc, id);
            if (before is { } old)
            {
                var sheetShift = place.ContentCenter - old.ContentCenter;
                var shift = moved ?? sheetShift;
                // 도곽째 옮긴 것이 아니면(선만 도곽 안에서 움직였거나, 돌았거나, 축척이 바뀌었으면) 주기는 다시 놓아야 제자리다:
                // 띠에 놓인 것과 종이 좌표로 준 것은 종이에 남고, 모델 좌표로 준 것은 선을 따라간다.
                reanchor = turned || old.Scale != place.Scale || (shift - sheetShift).Length > 1e-6;
                if (shift.Length > 1e-6)
                {
                    foreach (var addition in AdditionsIn(doc, old.Bounds).ToList())
                        doc.Objects.Transform(addition.Id, Transform.Translation(shift), true);
                }
            }
            var layerIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int Layer(string name) => layerIndex.TryGetValue(name, out var index) ? index : layerIndex[name] = DrawingLayers.Ensure(doc, std, settings, name);
            ObjectAttributes Attributes(string layerName)
            {
                var attributes = new ObjectAttributes { LayerIndex = Layer(layerName) };
                attributes.SetUserString(JohoKeys.Generated, id);
                // 선종류 무늬는 종이 위 mm로 정의되어 있다. 1:1 모델 공간에서는 축척배로 키운다.
                if (std.FindLayer(layerName) is { IsContinuous: false }) attributes.LinetypePatternScale = place.Scale;
                return attributes;
            }

            // 채움(선 아래에 깔린다)
            foreach (var region in output.Regions)
            {
                var fill = DrawingRules.FillFor(region.Class);
                if (fill is null) continue;
                var pattern = fill.IsSolid ? doc.HatchPatterns.FindName("Solid")?.Index ?? 0 : DrawingLayers.EnsureHatchPattern(doc, fill.Pattern);
                var loops = new List<Curve> { region.Outer.DuplicateCurve() };
                loops.AddRange(region.Holes.Select(h => h.DuplicateCurve()));
                foreach (var loop in loops) loop.Transform(toSheet);
                var hatches = Hatch.Create(loops, pattern, fill.Rotation * Math.PI / 180, fill.Scale, doc.ModelAbsoluteTolerance);
                if (hatches is null || hatches.Length == 0) { warnings.Add($"'{region.Class?.Name}' 채움을 만들지 못한 곳이 있습니다."); continue; }
                foreach (var hatch in hatches)
                {
                    var attributes = Attributes(fill.Layer);
                    attributes.DisplayOrder = -1;
                    if (fill.IsSolid)
                    {
                        if (doc.Objects.AddHatch(hatch, attributes) != Guid.Empty) fills++;
                        continue;
                    }
                    // 무늬 채움은 해치 개체가 아니라 무늬의 선으로 놓는다: Rhino는 레이아웃에서 해치 무늬를 디테일 축척만큼
                    // 다시 키우므로, 해치로 두면 종이에서 무늬가 틀어진다. CAD로 내보낼 때는 다시 해치 하나로 쓴다.
                    // 무늬의 기준점은 시트의 왼쪽 아래다. 시트를 옮겨도, CAD로 내보내도 무늬가 같은 자리에 놓인다.
                    hatch.BasePoint = place.Origin;
                    hatch.CreateDisplayGeometry(doc.HatchPatterns[pattern], fill.Scale, out _, out var strokes, out _);
                    attributes.SetUserString(JohoKeys.Part, JohoKeys.PartPattern);
                    foreach (var stroke in strokes ?? Array.Empty<Line>())
                        if (stroke.IsValid && stroke.Length > doc.ModelAbsoluteTolerance) doc.Objects.AddLine(stroke, attributes);
                    fills++;
                }
            }

            // 선
            foreach (var line in output.Lines)
            {
                var curve = line.Curve.DuplicateCurve();
                curve.Transform(toSheet);
                if (doc.Objects.AddCurve(curve, Attributes(line.Layer)) != Guid.Empty) lines++;
            }

            // 도곽과 표제란. 도곽은 블록으로 두지 않고 풀어서 놓는다:
            // 축척배로 키운 블록 안의 글자는 Rhino의 레이아웃 주석 축척과 맞지 않아 종이에서 크기가 틀어진다.
            var toSheetScale = Transform.Translation(place.Origin.X, place.Origin.Y, 0) * Transform.Scale(Point3d.Origin, place.Scale);
            var solid = doc.HatchPatterns.FindName("Solid")?.Index ?? 0;
            var font = DrawingLayers.TitleFont(std, paper);
            if (Platform.Fonts.Warning(font, paper.Font) is { } fontWarning) warnings.Add(fontWarning);
            if (doc.LayoutSpaceAnnotationScalingEnabled && !doc.ModelSpaceAnnotationScalingEnabled)
                warnings.Add("문서의 주석 설정에서 레이아웃 축척만 켜져 있어, 모델 공간에서는 표제란 글자가 작게 보입니다(종이와 내보낸 파일은 맞습니다).");
            foreach (var member in DrawingLayers.TitleBlock(std, paper))
            {
                var attributes = Attributes(member.Layer);
                attributes.SetUserString(JohoKeys.Part, JohoKeys.PartTitle);
                switch (member.Geometry)
                {
                    case TextEntity label:
                        var at = label.Plane.Origin;
                        doc.Objects.AddText(MakeText(doc, label.PlainText, place.At(at.X, at.Y), label.TextHeight, place.Scale, label.Justification, label.Font ?? font), attributes);
                        break;
                    case Hatch hatch:
                        var fill = (Hatch)hatch.Duplicate();
                        fill.PatternIndex = solid;
                        fill.Transform(toSheetScale);
                        doc.Objects.AddHatch(fill, attributes);
                        break;
                    default:
                        // 용지 테두리(도곽 블록의 바깥 사각형)는 종이의 끝에 놓여 있어, 인쇄하면 가장자리에 가는 선으로 걸려 찍힌다.
                        // 화면과 CAD 파일에는 두고 인쇄만 하지 않는다.
                        var bounds = member.Geometry.GetBoundingBox(true);
                        if (Math.Abs(bounds.Min.X) < 0.01 && Math.Abs(bounds.Min.Y) < 0.01
                            && Math.Abs(bounds.Max.X - paper.Width) < 0.01 && Math.Abs(bounds.Max.Y - paper.Height) < 0.01)
                        {
                            attributes.PlotWeightSource = ObjectPlotWeightSource.PlotWeightFromObject;
                            attributes.PlotWeight = -1;
                        }
                        var geometry = member.Geometry.Duplicate();
                        geometry.Transform(toSheetScale);
                        doc.Objects.Add(geometry, attributes);
                        break;
                }
            }
            // 표제란 칸. 값이 없는 칸은 표준의 기본 글을 쓰고, 고정 칸(회사 이름)은 언제나 기본 글이다.
            // 여러 줄 칸(회사 연락처)은 마지막 줄이 칸의 자리에 오고 앞줄이 그 위로 쌓인다.
            JohoDoc.PinContact(doc);
            var values = new Dictionary<string, string>
            {
                ["project1"] = project.Project1, ["project2"] = project.Project2, ["project3"] = project.Project3,
                ["title"] = frame.Data.Name, ["date"] = frame.Data.DateText(DateTime.Now), ["scale"] = frame.Blank && frame.Data.NoScale ? PaperFit.NoScaleText : PaperFit.ScaleText(place.Scale),
                ["number"] = frame.Data.Number, ["fileNumber"] = frame.Data.FileNumber,
                [TitleLines.Contact] = string.Join("\n", JohoDoc.GetContact(doc)),
            };
            // 회사 이름 칸의 왼쪽 끝 ~ 연락처 칸의 오른쪽 끝이 회사 정보 칸의 폭이다. 그보다 긴 연락처 줄은 알린다.
            var contactRoom = paper.Fields.TryGetValue(TitleLines.Company, out var companyField) && paper.Fields.TryGetValue(TitleLines.Contact, out var contactField)
                ? Math.Abs(contactField.X - companyField.X) * place.Scale
                : double.MaxValue;
            foreach (var (key, field) in paper.Fields)
            {
                var rows = field.Fixed || !values.TryGetValue(key, out var value) ? field.DefaultLines : TitleLines.Parse(value);
                if (rows.Length == 0) continue;
                var justification = Enum.TryParse<TextJustification>(field.Justify, out var parsed) ? parsed : TextJustification.BottomLeft;
                var spacing = field.LineSpacing > 0 ? field.LineSpacing : field.Height * 1.6;
                for (var i = 0; i < rows.Length; i++)
                {
                    var text = MakeText(doc, rows[i], place.At(field.X, field.Y + (rows.Length - 1 - i) * spacing), field.Height, place.Scale, justification, font);
                    doc.Objects.AddText(text, Attributes(paper.FieldLayer));
                    if (key != TitleLines.Contact) continue;
                    var box = text.GetBoundingBox(true);
                    var width = box.IsValid ? (box.Max.X - box.Min.X) * (doc.LayoutSpaceAnnotationScalingEnabled ? place.Scale : 1) : 0;
                    if (width > contactRoom) warnings.Add($"회사 연락처의 '{rows[i]}' 줄이 표제란 칸보다 깁니다.");
                }
            }
            // REVISION 칸. 줄은 맨 위 칸부터 아래로 채운다. 칸보다 많으면 뒤의 것(새것)만 적는다.
            // DATE 칸의 대각선은 빈 칸 표시다: 날짜가 없는 줄에만 긋는다.
            if (paper.Revision is { } revision)
            {
                var shown = RevisionLines.Shown(frame.Data.Revisions, revision.Rows);
                if (frame.Data.Revisions.Count > revision.Rows)
                    warnings.Add($"개정이 {frame.Data.Revisions.Count}줄입니다. 표제란에는 뒤의 {revision.Rows}줄만 적었습니다.");
                var marks = DrawingLayers.RevisionMarks(std, paper);
                for (var row = 0; row < revision.Rows; row++)
                {
                    var entry = row < shown.Count ? shown[row] : null;
                    var y = revision.RowMiddle(row);
                    void Cell(string value, double[] column, bool left)
                    {
                        if (value.Length == 0 || column.Length != 2) return;
                        var x = left ? column[0] + revision.Pad : (column[0] + column[1]) / 2;
                        var text = MakeText(doc, value, place.At(x, y), revision.Height, place.Scale, left ? TextJustification.MiddleLeft : TextJustification.MiddleCenter, font);
                        doc.Objects.AddText(text, Attributes(paper.FieldLayer));
                        var box = text.GetBoundingBox(true);
                        var width = box.IsValid ? (box.Max.X - box.Min.X) * (doc.LayoutSpaceAnnotationScalingEnabled ? place.Scale : 1) : 0;
                        if (width > (column[1] - column[0] - (left ? revision.Pad : 0)) * place.Scale) warnings.Add($"개정의 '{value}'가 표제란 칸보다 깁니다.");
                    }
                    if (entry is not null)
                    {
                        Cell(entry.No, revision.No, false);
                        Cell(entry.Note, revision.Note, true);
                        Cell(entry.Date, revision.Date, false);
                        Cell(entry.App, revision.App, false);
                    }
                    if (entry is { Date.Length: > 0 } || !marks.TryGetValue(row, out var empty)) continue;
                    foreach (var mark in empty)
                    {
                        var geometry = mark.Geometry.Duplicate();
                        geometry.Transform(toSheetScale);
                        var attributes = Attributes(mark.Layer);
                        attributes.SetUserString(JohoKeys.Part, JohoKeys.PartTitleMark);
                        doc.Objects.Add(geometry, attributes);
                    }
                }
            }

            // 종이(레이아웃)
            var layout = frame.Data.Layout;
            try { layout = SheetLayout.Ensure(doc, frame, place).MainViewport.Id.ToString(); }
            catch (Exception error) { warnings.Add("레이아웃을 맞추지 못했습니다: " + error.Message); }

            if (before is not { } kept || kept.Origin.DistanceTo(place.Origin) > 1e-6 || frame.Data.SheetScale != place.Scale || frame.Data.Layout != layout
                || frame.Data.Placed is not { Length: 8 } saved || !saved.SequenceEqual(placed))
            {
                SectionStore.SetData(doc, frame, d =>
                {
                    d.Origin = new[] { place.Origin.X, place.Origin.Y };
                    d.SheetScale = place.Scale;
                    d.Layout = layout;
                    d.Placed = placed;
                }, raise: false);
            }
        }
        finally
        {
            doc.Views.RedrawEnabled = redraw;
            doc.UndoRecordingEnabled = recording;
            Writing = wasWriting;
        }
        ApplyAdditionsVisibility(doc);
        doc.Views.Redraw();
        JohoDoc.RaiseChanged(doc, JohoChange.Drawings);
        return new WriteResult(lines, fills, output.CountByLayer(), fits, warnings, output.Seconds + watch.Elapsed.TotalSeconds, output.UnclassifiedObjects) { Moved = reanchor };
    }

    /// <summary>모델 좌표가 도면에서 놓이는 자리(SectionData.Placed의 여덟 수).</summary>
    private static double[] Placed(SectionFrame frame, SheetPlace place)
    {
        var map = ToSheet(frame, place) * Transform.PlanarProjection(Plane.WorldXY) * frame.ToDrawing;
        return new[] { map.M00, map.M01, map.M02, map.M03, map.M10, map.M11, map.M12, map.M13 }.Select(v => Math.Round(v, 6)).ToArray();
    }

    /// <summary>
    /// 종이에서 높이 paperHeight(mm)로 찍히는 글자를 1:scale 도면(모델 공간 1:1)에 놓는다.
    /// 문서의 '레이아웃 주석 축척'이 켜져 있으면 Rhino 방식대로 글자 높이는 종이 크기, 모델 공간 축척은 도면 축척으로 주고,
    /// 꺼져 있으면 글자 자체를 축척배로 키운다. 어느 쪽이든 모델 공간과 종이에서 같은 크기로 보인다.
    /// </summary>
    public static TextEntity MakeText(RhinoDoc doc, string value, Point3d at, double paperHeight, int scale, TextJustification justification, Rhino.DocObjects.Font? font)
    {
        var text = TextEntity.Create(value, new Plane(at, Vector3d.ZAxis), doc.DimStyles.Current, false, 0, 0);
        if (font is not null) text.Font = font;
        if (doc.LayoutSpaceAnnotationScalingEnabled)
        {
            text.TextHeight = paperHeight;
            text.DimensionScale = scale;
        }
        else
        {
            text.TextHeight = paperHeight * scale;
            text.DimensionScale = 1.0;
        }
        text.Justification = justification;
        return text;
    }

    // ---- 덧그린 것: JOHO 도면 레이어에 있지만 JOHO가 만들지 않은 개체

    public static IEnumerable<RhinoObject> Additions(RhinoDoc doc)
    {
        var layers = DrawingLayers.Existing(doc);
        if (layers.Count == 0) yield break;
        var settings = new ObjectEnumeratorSettings
        {
            NormalObjects = true, LockedObjects = true, HiddenObjects = true, DeletedObjects = false, IncludeLights = false, IncludeGrips = false,
        };
        foreach (var obj in doc.Objects.GetObjectList(settings))
        {
            if (!layers.ContainsKey(obj.Attributes.LayerIndex)) continue;
            if (!string.IsNullOrEmpty(obj.Attributes.GetUserString(JohoKeys.Generated))) continue;
            yield return obj;
        }
    }

    /// <summary>
    /// 이 도곽의 덧그린 것. 도면마다 레이어가 따로 있지 않으므로(J 레이어는 문서에 하나씩이다) 어느 도면의 것인지는 자리로 안다:
    /// JOHO 도면 레이어에 있고, 모델 공간에 있고, 상자의 가운데가 도곽 안에 있는 것. 레이아웃이 창으로 보여 주는 것과 같은 판정이다.
    /// 도면을 옮길 때 따라가는 것, 내보낼 때 담기는 것, 단면을 지울 때 함께 지워지는 것이 모두 이것이다.
    /// 도곽 밖에 그린 것은 어느 도면의 것도 아니다. 도면 레이어가 아닌 레이어의 개체는 도곽 안에 있어도 건드리지 않는다.
    /// </summary>
    public static IEnumerable<RhinoObject> AdditionsIn(RhinoDoc doc, BoundingBox sheet)
    {
        foreach (var obj in Additions(doc))
        {
            if (obj.Attributes.Space != ActiveSpace.ModelSpace) continue;
            var center = obj.Geometry.GetBoundingBox(false).Center;
            if (center.X < sheet.Min.X || center.X > sheet.Max.X || center.Y < sheet.Min.Y || center.Y > sheet.Max.Y) continue;
            yield return obj;
        }
    }

    /// <summary>설정대로 덧그린 것을 보이거나 숨긴다.</summary>
    public static int ApplyAdditionsVisibility(RhinoDoc doc)
    {
        var show = JohoDoc.GetSettings(doc).ShowAdditions;
        using var quiet = Quiet();
        var count = 0;
        foreach (var obj in Additions(doc).ToList())
        {
            count++;
            if (show && obj.IsHidden) doc.Objects.Show(obj.Id, true);
            else if (!show && !obj.IsHidden) doc.Objects.Hide(obj.Id, true);
        }
        return count;
    }
}
