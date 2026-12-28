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
/// 재는 방향(Direction): Auto(첫 점에서 끝 점), X·Y(종이의 가로·세로), TwoPoints(찍은 두 점을 잇는 선을 따라), Perpendicular(찍은 두 점을 잇는 선에 직각으로).
/// TwoPoints와 Perpendicular는 띠에 붙지 않는다(띠의 치수는 종이의 가로·세로다). MCP의 direction: [p, q], across: [p, q]와 같다.
/// </summary>
public sealed class JohoDimCommand : Command
{
    public override string EnglishName => "JohoDim";

    private static readonly string[] ExtensionNames = { "Standard", "Short", "Long" };
    private static readonly string[] DirectionNames = { "Auto", "X", "Y", "TwoPoints", "Perpendicular" };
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

        // 치수선의 자리. 종이의 띠 안(띠가 없는 쪽은 내용 바깥)에 찍으면 그 쪽의 단에 붙는다. 아니면 찍은 자리를 지나고, 잰 방향은 Direction 옵션대로(Auto는 첫 점에서 끝 점 방향).
        var place = DrawingWriter.Place(doc, frame!, allocate: false);
        // 방향을 두 점으로 정한다(TwoPoints: 그 선을 따라, Perpendicular: 그 선에 직각으로).
        var pair = new List<Point3d>();
        if (direction >= 3)
        {
            while (pair.Count < 2)
            {
                var ask = new GetPoint();
                ask.SetCommandPrompt((direction == 3 ? "잴 방향을 정하는 선" : "직각으로 잴 선") + (pair.Count == 0 ? "의 첫 점" : "의 둘째 점"));
                if (pair.Count == 1)
                {
                    ask.SetBasePoint(pair[0], true);
                    ask.DrawLineFromPoint(pair[0], true);
                }
                if (ask.Get() != GetResult.Point) return Result.Cancel;
                var p = ask.Point();
                pair.Add(new Point3d(p.X, p.Y, 0));
            }
        }
        var free = direction switch
        {
            1 => Vector3d.XAxis, 2 => Vector3d.YAxis,
            3 => pair[1] - pair[0],
            4 => new Vector3d(pair[0].Y - pair[1].Y, pair[1].X - pair[0].X, 0),
            _ => picked[^1] - picked[0],
        };
        if (!free.Unitize()) { RhinoApp.WriteLine(direction >= 3 ? "JOHO: 방향을 정하는 두 점이 같습니다." : "JOHO: 첫 점과 끝 점이 같습니다."); return Result.Failure; }
        // 찍은 점 → (치수선 위의 한 점, 잰 방향, 붙은 단)
        (Point3d On, Vector3d Along, (string Side, int Tier, double Line)? Tier) Where(Point3d cursor)
        {
            if (!band || direction >= 3 || Annotator.BandAt(doc, frame!, place, cursor) is not { } hit) return (cursor, free, null);
            return hit.Side is "top" or "bottom"
                ? (new Point3d(cursor.X, hit.Line, 0), Vector3d.XAxis, hit)
                : (new Point3d(hit.Line, cursor.Y, 0), Vector3d.YAxis, hit);
        }
        Point3d at;
        while (true)
        {
            var where = new GetPoint();
            where.SetCommandPrompt("치수선이 지나는 자리 (위·왼쪽의 띠에 찍으면 가까운 단에 붙습니다)");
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
        if (direction is 1 or 2) item["direction"] = direction == 1 ? "x" : "y";
        else if (direction >= 3)
            item[direction == 3 ? "direction" : "across"] = new JsonArray(pair.Select(p => (JsonNode?)AnnotateCommand.ModelPoint(frame!, place, p)).ToArray());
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
            // 빈 도면에는 모델의 높이가 없다. 적을 높이는 묻는 값 그대로다.
            var z = frame.Blank ? 0 : AnnotateCommand.ModelPoint(frame, place, at)[2]!.GetValue<double>();
            var height = new GetNumber();
            height.SetCommandPrompt("높이 (모델 Z, mm. 평면에서는 그 바닥의 높이를 적는다)");
            height.SetDefaultNumber(z);
            height.AcceptNothing(true);
            var answered = height.Get();
            if (answered == GetResult.Number) item["value"] = height.Number();
            else if (answered != GetResult.Nothing) return Result.Cancel;
            else if (frame.Blank) item["value"] = z;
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

/// <summary>JohoDetail: 상세 표시. 상자의 두 모서리, 원의 자리(Enter면 왼쪽 위 바깥), 상세 이름, 도면 번호. MCP의 detail_mark 항목과 같다.</summary>
public sealed class JohoDetailCommand : Command
{
    public override string EnglishName => "JohoDetail";
    private static string set = "기호";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        if (AnnotateCommand.Pick(doc, "상세 표시: 상자의 첫 모서리", null, ref set, out var frame, out var first) != Result.Success) return Result.Cancel;
        var place = DrawingWriter.Place(doc, frame!, allocate: false);
        var corner = new GetPoint();
        corner.SetCommandPrompt("반대쪽 모서리");
        corner.DynamicDraw += (_, e) => e.Display.DrawPolyline(new[] { first, new Point3d(e.CurrentPoint.X, first.Y, 0), new Point3d(e.CurrentPoint.X, e.CurrentPoint.Y, 0), new Point3d(first.X, e.CurrentPoint.Y, 0), first }, System.Drawing.Color.OrangeRed, 2);
        if (corner.Get() != GetResult.Point) return Result.Cancel;
        var item = new JsonObject { ["type"] = "detail_mark", ["from"] = AnnotateCommand.ModelPoint(frame!, place, first), ["to"] = AnnotateCommand.ModelPoint(frame!, place, corner.Point()) };
        var bubble = new GetPoint();
        bubble.SetCommandPrompt("원의 자리 (Enter면 상자의 왼쪽 위 바깥)");
        bubble.AcceptNothing(true);
        var where = bubble.Get();
        if (where == GetResult.Point) item["bubble"] = AnnotateCommand.ModelPoint(frame!, place, bubble.Point());
        else if (where != GetResult.Nothing) return Result.Cancel;
        if (AnnotateCommand.AskText("상세 이름 (예: 1)", false, out var name) != Result.Success) return Result.Cancel;
        item["name"] = name;
        if (AnnotateCommand.AskText("그 상세가 실린 도면 번호 (Enter면 비움)", true, out var sheet) != Result.Success) return Result.Cancel;
        if (sheet.Length > 0) item["sheet"] = sheet;
        return AnnotateCommand.Place(doc, frame!, set, item);
    }
}

/// <summary>
/// JohoNotes: 여러 줄 주기(벽체·지붕의 재료 표기). 켜마다 가리키는 점(Enter로 끝), 맨 아래 줄의 자리, 점의 차례대로 재료(빈 줄로 끝). MCP의 notes 항목과 같다.
/// 첫 점의 글이 맨 아래 줄이고 위로 쌓인다.
/// </summary>
public sealed class JohoNotesCommand : Command
{
    public override string EnglishName => "JohoNotes";
    private static string set = "주기";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        if (AnnotateCommand.Pick(doc, "여러 줄 주기: 가리키는 첫 점", null, ref set, out var frame, out var first) != Result.Success) return Result.Cancel;
        var place = DrawingWriter.Place(doc, frame!, allocate: false);
        var picked = new List<Point3d> { first };
        while (true)
        {
            var more = new GetPoint();
            more.SetCommandPrompt("가리키는 다음 점 (Enter로 끝)");
            more.SetBasePoint(picked[^1], true);
            more.DrawLineFromPoint(picked[^1], true);
            more.AcceptNothing(true);
            var got = more.Get();
            if (got == GetResult.Nothing) break;
            if (got != GetResult.Point) return Result.Cancel;
            picked.Add(new Point3d(more.Point().X, more.Point().Y, 0));
        }
        var to = new GetPoint();
        to.SetCommandPrompt("맨 아래 줄(첫 점의 글)의 자리. 나머지는 위로 쌓인다 (오른쪽에 찍으면 글자가 오른쪽으로, 왼쪽이면 왼쪽으로)");
        to.SetBasePoint(picked[^1], true);
        to.DrawLineFromPoint(picked[^1], true);
        if (to.Get() != GetResult.Point) return Result.Cancel;
        var texts = new JsonArray();
        while (true)
        {
            if (AnnotateCommand.AskText($"{texts.Count + 1}번째 점의 글자, 아래에서 {texts.Count + 1}번째 줄 (Enter로 끝)", true, out var row) != Result.Success) return Result.Cancel;
            if (row.Length == 0) break;
            texts.Add(row);
        }
        if (texts.Count == 0) return Result.Cancel;
        var item = new JsonObject
        {
            ["type"] = "notes",
            ["points"] = new JsonArray(picked.Select(p => (JsonNode?)AnnotateCommand.ModelPoint(frame!, place, p)).ToArray()),
            ["to"] = AnnotateCommand.ModelPoint(frame!, place, to.Point()),
            ["texts"] = texts,
        };
        if (to.Point().X < picked[^1].X) item["side"] = "left";
        return AnnotateCommand.Place(doc, frame!, set, item);
    }
}

/// <summary>
/// JohoTable: 표. 왼쪽 위 모서리를 찍고 줄을 적는다(칸은 | 로 나눈다). 첫 줄에서 그냥 Enter를 치면 클립보드의 표를 쓴다
/// (엑셀이나 숫자 표에서 복사한 것: 탭이 칸, 줄바꿈이 줄). MCP의 table 항목과 같다.
/// </summary>
public sealed class JohoTableCommand : Command
{
    public override string EnglishName => "JohoTable";
    private static string set = "표";
    private static bool header;

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        var headerOption = new OptionToggle(header, "No", "Yes");
        if (AnnotateCommand.Pick(doc, "표: 왼쪽 위 모서리", get => get.AddOptionToggle("Header", ref headerOption), ref set, out var frame, out var corner) != Result.Success) return Result.Cancel;
        header = headerOption.CurrentValue;
        var place = DrawingWriter.Place(doc, frame!, allocate: false);
        var rows = new JsonArray();
        while (true)
        {
            var prompt = rows.Count == 0
                ? "1번째 줄: 칸은 | 로 나눈다 (그냥 Enter: 클립보드의 표를 쓴다)"
                : $"{rows.Count + 1}번째 줄: 칸은 | 로 나눈다 (Enter로 끝)";
            if (AnnotateCommand.AskText(prompt, true, out var line) != Result.Success) return Result.Cancel;
            if (line.Length > 0) { rows.Add(Cells(line, '|')); continue; }
            if (rows.Count > 0) break;
            var pasted = Eto.Forms.Clipboard.Instance.Text ?? "";
            foreach (var row in pasted.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
                if (row.Trim().Length > 0) rows.Add(Cells(row, '\t'));
            if (rows.Count == 0) { RhinoApp.WriteLine("JOHO: 클립보드에 표로 쓸 글자가 없습니다."); return Result.Cancel; }
            break;
        }
        if (AnnotateCommand.AskText("표의 제목 (Enter로 없음)", true, out var title) != Result.Success) return Result.Cancel;
        var item = new JsonObject
        {
            ["type"] = "table",
            ["at"] = AnnotateCommand.ModelPoint(frame!, place, corner),
            ["rows"] = rows,
        };
        if (header) item["header"] = true;
        if (title.Length > 0) item["title"] = title;
        return AnnotateCommand.Place(doc, frame!, set, item);
    }

    private static JsonArray Cells(string line, char separator) =>
        new(line.Split(separator).Select(cell => (JsonNode?)JsonValue.Create(cell.Trim())).ToArray());
}

/// <summary>JohoRevision: 변경 구름. 바뀐 곳을 두르는 점들(Enter로 끝, 셋 이상). MCP의 revision 항목과 같다.</summary>
public sealed class JohoRevisionCommand : Command
{
    public override string EnglishName => "JohoRevision";
    private static string set = "변경";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        if (AnnotateCommand.Pick(doc, "변경 구름: 첫 점", null, ref set, out var frame, out var first) != Result.Success) return Result.Cancel;
        var place = DrawingWriter.Place(doc, frame!, allocate: false);
        var picked = new List<Point3d> { first };
        while (true)
        {
            var more = new GetPoint();
            more.SetCommandPrompt(picked.Count < 3 ? "다음 점" : "다음 점 (Enter로 끝)");
            more.DynamicDraw += (_, e) => e.Display.DrawPolyline(picked.Append(e.CurrentPoint).Append(picked[0]), System.Drawing.Color.OrangeRed, 2);
            if (picked.Count >= 3) more.AcceptNothing(true);
            var got = more.Get();
            if (got == GetResult.Nothing) break;
            if (got != GetResult.Point) return Result.Cancel;
            picked.Add(new Point3d(more.Point().X, more.Point().Y, 0));
        }
        var item = new JsonObject { ["type"] = "revision", ["points"] = new JsonArray(picked.Select(p => (JsonNode?)AnnotateCommand.ModelPoint(frame!, place, p)).ToArray()) };
        return AnnotateCommand.Place(doc, frame!, set, item);
    }
}

internal static class AnnotateCommand
{
    /// <summary>도면 위의 첫 점을 받는다. 그 점이 놓인 도면이 주기를 놓을 도면이다. Set 옵션으로 묶음 이름을 바꾼다.</summary>
    public static Result Pick(RhinoDoc doc, string prompt, Action<GetPoint>? options, ref string set, out SectionFrame? frame, out Point3d point)
    {
        frame = null;
        point = Point3d.Origin;
        while (true)
        {
            var get = new GetPoint();
            get.SetCommandPrompt(prompt);
            var setOption = get.AddOption("Set", set);
            options?.Invoke(get);
            var got = get.Get();
            if (got == GetResult.Option)
            {
                if (get.Option().Index == setOption && AskSet(ref set) != Result.Success) return Result.Cancel;
                continue;
            }
            if (got != GetResult.Point) return Result.Cancel;
            point = new Point3d(get.Point().X, get.Point().Y, 0);
            frame = DrawingAt(doc, point);
            if (frame is not null) return Result.Success;
            RhinoApp.WriteLine("JOHO: 도면 위의 점을 찍으세요(만든 도면의 도곽 안).");
        }
    }

    /// <summary>글자 한 줄을 받는다. empty가 참이면 Enter로 비울 수 있다.</summary>
    public static Result AskText(string prompt, bool empty, out string text)
    {
        text = "";
        var ask = new GetString();
        ask.SetCommandPrompt(prompt);
        if (empty) ask.AcceptNothing(true);
        var got = ask.GetLiteralString();
        if (got == GetResult.String) { text = ask.StringResult().Trim(); return text.Length > 0 || empty ? Result.Success : Result.Cancel; }
        return got == GetResult.Nothing && empty ? Result.Success : Result.Cancel;
    }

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

    /// <summary>도면 위의 점 → 그 점이 가리키는 절단면 위의 모델 좌표 [x, y, z]. 빈 도면에서는 종이 위 mm [x, y].</summary>
    public static JsonArray ModelPoint(SectionFrame frame, SheetPlace place, Point3d onSheet)
    {
        if (frame.Blank)
            return new JsonArray(Math.Round((onSheet.X - place.Origin.X) / place.Scale, 3), Math.Round((onSheet.Y - place.Origin.Y) / place.Scale, 3));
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
