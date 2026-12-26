using System.Text.Json.Nodes;
using Joho.Data;
using Joho.Drawing;
using Rhino;
using Rhino.Commands;
using Rhino.Geometry;
using Rhino.Input;
using Rhino.Input.Custom;

namespace Joho.Commands;

/// <summary>
/// JohoDim: 도면 위에 점을 찍어 치수를 놓는다. 잴 점들(Enter로 끝), 치수선이 지나는 자리.
/// 결과는 MCP의 joho_annotate가 놓는 치수 항목과 같은 것이다(같은 코드, 같은 스타일, joho_annotate_read로 다시 읽힌다).
/// 찍은 점은 모델 좌표로 적어 두므로 축척을 바꿔도 제자리에 다시 놓인다.
/// 자리를 도면 내용의 바깥에 찍으면 그 쪽의 가장 가까운 단(1~3단)에 붙는다(Band=Yes, MCP의 side·tier와 같은 자리).
/// 내용 안쪽에 찍거나 Band=No면 찍은 자리를 지난다(through).
/// </summary>
public sealed class JohoDimCommand : Command
{
    public override string EnglishName => "JohoDim";

    private static readonly string[] ExtensionNames = { "Standard", "Short", "Long" };
    private static readonly string[] DirectionNames = { "Auto", "X", "Y" };
    private static int extension;
    private static int direction;
    private static bool band = true;
    private static string set = "치수";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        SectionFrame? frame = null;
        var picked = new List<Point3d>();
        while (true)
        {
            var get = new GetPoint();
            get.SetCommandPrompt(picked.Count == 0 ? "치수: 도면 위의 첫 점" : picked.Count == 1 ? "치수: 다음 점" : "치수: 다음 점 (Enter로 끝)");
            var extensionOption = get.AddOptionList("Extension", ExtensionNames, extension);
            var directionOption = get.AddOptionList("Direction", DirectionNames, direction);
            var setOption = get.AddOption("Set", set);
            if (picked.Count > 0)
            {
                get.SetBasePoint(picked[^1], true);
                get.DrawLineFromPoint(picked[^1], true);
            }
            if (picked.Count >= 2) get.AcceptNothing(true);
            var got = get.Get();
            if (got == GetResult.Nothing) break;
            if (got == GetResult.Option)
            {
                var option = get.Option();
                if (option.Index == extensionOption) extension = option.CurrentListOptionIndex;
                else if (option.Index == directionOption) direction = option.CurrentListOptionIndex;
                else if (option.Index == setOption && AnnotateCommand.AskSet(ref set) != Result.Success) return Result.Cancel;
                continue;
            }
            if (got != GetResult.Point) return Result.Cancel;
            var point = get.Point();
            if (frame is null)
            {
                frame = AnnotateCommand.DrawingAt(doc, point);
                if (frame is null) { RhinoApp.WriteLine("JOHO: 도면 위의 점을 찍으세요(만든 도면의 도곽 안)."); continue; }
            }
            picked.Add(new Point3d(point.X, point.Y, 0));
        }

        // 치수선의 자리. 내용 바깥에 찍으면 그 쪽의 단에 붙는다. 아니면 찍은 자리를 지나고, 잰 방향은 Direction 옵션대로(Auto는 첫 점에서 끝 점 방향).
        var place = DrawingWriter.Place(doc, frame!, allocate: false);
        var content = Annotator.Content(doc, frame!, place);
        var free = direction switch { 1 => Vector3d.XAxis, 2 => Vector3d.YAxis, _ => picked[^1] - picked[0] };
        if (!free.Unitize()) { RhinoApp.WriteLine("JOHO: 첫 점과 끝 점이 같습니다."); return Result.Failure; }
        // 찍은 점 → (치수선 위의 한 점, 잰 방향, 붙은 단)
        (Point3d On, Vector3d Along, (string Side, int Tier, double Offset)? Tier) Where(Point3d cursor)
        {
            if (!band || Annotator.BandAt(doc, frame!, place, cursor) is not { } hit) return (cursor, free, null);
            return hit.Side switch
            {
                "top" => (new Point3d(cursor.X, content.Max.Y + hit.Offset, 0), Vector3d.XAxis, hit),
                "bottom" => (new Point3d(cursor.X, content.Min.Y - hit.Offset, 0), Vector3d.XAxis, hit),
                "left" => (new Point3d(content.Min.X - hit.Offset, cursor.Y, 0), Vector3d.YAxis, hit),
                _ => (new Point3d(content.Max.X + hit.Offset, cursor.Y, 0), Vector3d.YAxis, hit),
            };
        }
        Point3d at;
        while (true)
        {
            var where = new GetPoint();
            where.SetCommandPrompt("치수선이 지나는 자리 (도면 바깥에 찍으면 가까운 단에 붙습니다)");
            var toggle = new OptionToggle(band, "No", "Yes");
            var bandOption = where.AddOptionToggle("Band", ref toggle);
            where.DynamicDraw += (_, e) =>
            {
                // 치수선과 보조선의 자리만 미리 보인다. 놓인 뒤의 모양은 표준 스타일이 정한다.
                var (on, along, _) = Where(e.CurrentPoint);
                Point3d Foot(Point3d p) => on + along * ((p - on) * along);
                var feet = picked.Select(Foot).OrderBy(p => (p - Point3d.Origin) * along).ToList();
                e.Display.DrawLine(feet[0], feet[^1], System.Drawing.Color.OrangeRed, 2);
                foreach (var p in picked) e.Display.DrawLine(p, Foot(p), System.Drawing.Color.OrangeRed, 1);
            };
            var got = where.Get();
            if (got == GetResult.Option)
            {
                if (where.Option().Index == bandOption) band = toggle.CurrentValue;
                continue;
            }
            if (got != GetResult.Point) return Result.Cancel;
            at = where.Point();
            break;
        }
        var item = new JsonObject
        {
            ["type"] = "dimension",
            ["points"] = new JsonArray(picked.Select(p => (JsonNode?)AnnotateCommand.ModelPoint(frame!, place, p)).ToArray()),
        };
        if (Where(at).Tier is { } tier)
        {
            item["side"] = tier.Side;
            item["tier"] = tier.Tier;
            if (extension > 0) item["extension"] = extension == 1 ? "short" : "long";
            return AnnotateCommand.Place(doc, frame!, set, item);
        }
        item["through"] = AnnotateCommand.ModelPoint(frame!, place, at);
        if (direction > 0) item["direction"] = direction == 1 ? "x" : "y";
        if (extension > 0) item["extension"] = extension == 1 ? "short" : "long";
        return AnnotateCommand.Place(doc, frame!, set, item);
    }
}

/// <summary>
/// JohoSymbol: 기호 모음의 기호 하나를 도면 위에 놓는다. 기호, 자리, 방향(Enter면 그대로), 글자 칸.
/// MCP의 joho_annotate가 놓는 symbol 항목과 같은 것이다.
/// </summary>
public sealed class JohoSymbolCommand : Command
{
    public override string EnglishName => "JohoSymbol";

    private static string symbol = "entrance";
    private static string set = "기호";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        var std = JohoDoc.GetStandard(doc);
        var names = std.Annotation.SymbolNames().ToList();
        if (!names.Contains(symbol, StringComparer.OrdinalIgnoreCase)) symbol = names[0];
        SectionFrame? frame;
        Point3d at;
        while (true)
        {
            var get = new GetPoint();
            get.SetCommandPrompt($"기호 '{symbol}': 도면 위의 자리");
            var symbolOption = get.AddOption("Symbol", symbol);
            var setOption = get.AddOption("Set", set);
            var got = get.Get();
            if (got == GetResult.Option)
            {
                if (get.Option().Index == symbolOption)
                {
                    RhinoApp.WriteLine("JOHO 기호: " + string.Join(", ", names.Select(n => $"{n}({std.Annotation.FindSymbol(n).Use.Split('.')[0]})")));
                    var ask = new GetString();
                    ask.SetCommandPrompt("기호 이름");
                    ask.SetDefaultString(symbol);
                    if (ask.Get() != GetResult.String) return Result.Cancel;
                    var wanted = ask.StringResult().Trim();
                    if (names.FirstOrDefault(n => n.Equals(wanted, StringComparison.OrdinalIgnoreCase)) is { } found) symbol = found;
                    else RhinoApp.WriteLine($"JOHO: 없는 기호 '{wanted}'.");
                }
                else if (get.Option().Index == setOption && AnnotateCommand.AskSet(ref set) != Result.Success) return Result.Cancel;
                continue;
            }
            if (got != GetResult.Point) return Result.Cancel;
            at = get.Point();
            frame = AnnotateCommand.DrawingAt(doc, at);
            if (frame is not null) break;
            RhinoApp.WriteLine("JOHO: 도면 위의 점을 찍으세요(만든 도면의 도곽 안).");
        }
        var place = DrawingWriter.Place(doc, frame, allocate: false);
        var item = new JsonObject { ["type"] = "symbol", ["name"] = symbol, ["at"] = AnnotateCommand.ModelPoint(frame, place, at) };
        // 높이를 적는 기호는 level_mark 항목으로 놓는다: 높이 글자를 JOHO가 적는다(MCP와 같다).
        var mark = std.Annotation.Level.MarkSymbol;
        if (symbol.Equals(mark, StringComparison.OrdinalIgnoreCase) || symbol.Equals("level-spot", StringComparison.OrdinalIgnoreCase))
        {
            item["type"] = "level_mark";
            item.Remove("name");
            if (!symbol.Equals(mark, StringComparison.OrdinalIgnoreCase)) item["symbol"] = symbol;
            var z = AnnotateCommand.ModelPoint(frame, place, at)[2]!.GetValue<double>();
            var height = new GetNumber();
            height.SetCommandPrompt("높이 (모델 Z, mm. 평면에서는 그 바닥의 높이를 적는다)");
            height.SetDefaultNumber(z);
            height.AcceptNothing(true);
            var answered = height.Get();
            if (answered == GetResult.Number) item["value"] = height.Number();
            else if (answered != GetResult.Nothing) return Result.Cancel;
            var label = new GetString();
            label.SetCommandPrompt("이름 (Enter면 높이만 적는다)");
            label.AcceptNothing(true);
            var named = label.Get();
            if (named == GetResult.String && label.StringResult().Trim().Length > 0) item["name"] = label.StringResult().Trim();
            else if (named != GetResult.Nothing && named != GetResult.String) return Result.Cancel;
            var way = new GetOption();
            way.SetCommandPrompt("글자가 뻗는 쪽 (Enter면 오른쪽)");
            var leftOption = way.AddOption("Left");
            way.AddOption("Right");
            way.AcceptNothing(true);
            var chosen = way.Get();
            if (chosen == GetResult.Option) { if (way.Option().Index == leftOption) item["side"] = "left"; }
            else if (chosen != GetResult.Nothing) return Result.Cancel;
            return AnnotateCommand.Place(doc, frame, set, item);
        }

        var toward = new GetPoint();
        toward.SetCommandPrompt("기호가 향하는 쪽의 점 (Enter면 돌리지 않음)");
        toward.SetBasePoint(at, true);
        toward.DrawLineFromPoint(at, true);
        toward.AcceptNothing(true);
        var turned = toward.Get();
        if (turned == GetResult.Point && toward.Point().DistanceTo(at) > 1e-6) item["toward"] = AnnotateCommand.ModelPoint(frame, place, toward.Point());
        else if (turned != GetResult.Nothing && turned != GetResult.Point) return Result.Cancel;

        var texts = new JsonObject();
        foreach (var part in std.Annotation.FindSymbol(symbol).Parts.Where(p => p.Text is not null))
        {
            var ask = new GetString();
            ask.SetCommandPrompt($"'{part.Text}' 칸의 글자" + (part.Value is null ? " (Enter면 비움)" : $" (Enter면 {part.Value})"));
            ask.AcceptNothing(true);
            var got = ask.Get();
            if (got == GetResult.String && ask.StringResult().Trim().Length > 0) texts[part.Text!] = ask.StringResult().Trim();
            else if (got != GetResult.Nothing && got != GetResult.String) return Result.Cancel;
        }
        if (texts.Count > 0) item["texts"] = texts;
        return AnnotateCommand.Place(doc, frame, set, item);
    }
}

internal static class AnnotateCommand
{
    /// <summary>이 점이 놓인 도면(도곽 안). 없으면 null.</summary>
    public static SectionFrame? DrawingAt(RhinoDoc doc, Point3d point)
    {
        foreach (var frame in SectionStore.All(doc))
        {
            if (!DrawingService.HasDrawing(frame)) continue;
            var box = DrawingWriter.Place(doc, frame, allocate: false).Bounds;
            if (point.X >= box.Min.X && point.X <= box.Max.X && point.Y >= box.Min.Y && point.Y <= box.Max.Y) return frame;
        }
        return null;
    }

    /// <summary>도면 위의 점 → 그 점이 가리키는 절단면 위의 모델 좌표 [x, y, z].</summary>
    public static JsonArray ModelPoint(SectionFrame frame, SheetPlace place, Point3d onSheet)
    {
        var corner = DrawingWriter.ToSheet(frame, place) * Point3d.Origin;
        var p = frame.Plane.PointAt(onSheet.X - corner.X, onSheet.Y - corner.Y);
        return new JsonArray(Math.Round(p.X, 3), Math.Round(p.Y, 3), Math.Round(p.Z, 3));
    }

    public static Result AskSet(ref string set)
    {
        var ask = new GetString();
        ask.SetCommandPrompt("묶음 이름");
        ask.SetDefaultString(set);
        if (ask.Get() != GetResult.String) return Result.Cancel;
        if (ask.StringResult().Trim() is { Length: > 0 } name) set = name;
        return Result.Success;
    }

    /// <summary>항목 하나를 묶음에 더한다(있던 것은 그대로).</summary>
    public static Result Place(RhinoDoc doc, SectionFrame frame, string set, JsonObject item)
    {
        if (set.Trim() == Annotator.RefSet) { RhinoApp.WriteLine($"JOHO: '{Annotator.RefSet}' 묶음은 JOHO가 놓습니다. 다른 묶음 이름을 쓰세요."); return Result.Failure; }
        try
        {
            // MCP가 받는 것과 글자 하나까지 같은 항목으로 넘긴다(JSON으로 적었다가 다시 읽는다).
            var sent = (JsonObject)JsonNode.Parse(item.ToJsonString())!;
            var result = Annotator.Apply(doc, frame, set, replace: false, new[] { sent });
            foreach (var warning in result.Warnings) RhinoApp.WriteLine("JOHO: " + warning);
            RhinoApp.WriteLine($"JOHO: '{frame.Data.Name}'의 '{result.Set}' 묶음에 놓았습니다.");
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException) { RhinoApp.WriteLine("JOHO: " + error.Message); return Result.Failure; }
        doc.Views.Redraw();
        JohoDoc.RaiseChanged(doc, JohoChange.Drawings);
        return Result.Success;
    }
}
