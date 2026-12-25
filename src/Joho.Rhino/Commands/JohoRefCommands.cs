using Joho.Data;
using Joho.Drawing;
using Rhino;
using Rhino.Commands;
using Rhino.Geometry;
using Rhino.Input;
using Rhino.Input.Custom;

namespace Joho.Commands;

/// <summary>
/// JohoGrid: 축선 하나를 만들거나(새 이름) 옮긴다(있는 이름). 이름, 평면에서 두 점.
/// 축선은 3D의 기준이다. 걸치는 모든 도면에 표준 모양으로 나타나고, 옮기면 따라온다.
/// </summary>
public sealed class JohoGridCommand : Command
{
    public override string EnglishName => "JohoGrid";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        if (RefCommand.Name("축선 이름 (있는 이름이면 그 축선을 옮깁니다)", out var name) is not Result.Success and var cancelled) return cancelled;
        var first = new GetPoint();
        first.SetCommandPrompt($"축선 {name}: 첫 점");
        if (first.Get() != GetResult.Point) return Result.Cancel;
        var from = first.Point();
        var second = new GetPoint();
        second.SetCommandPrompt($"축선 {name}: 둘째 점");
        second.SetBasePoint(from, true);
        second.DrawLineFromPoint(from, true);
        if (second.Get() != GetResult.Point) return Result.Cancel;
        return RefCommand.Finish(doc, () => RefStore.SetGrid(doc, name, from, second.Point()));
    }
}

/// <summary>
/// JohoLevel: 레벨 하나를 만들거나(새 이름) 옮긴다(있는 이름). 이름, 높이(점을 찍거나 숫자를 입력).
/// 레벨은 3D의 기준이다. 단면도와 입면도에 표준 모양으로 나타나고, 옮기면 따라온다.
/// </summary>
public sealed class JohoLevelCommand : Command
{
    public override string EnglishName => "JohoLevel";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        if (RefCommand.Name("레벨 이름 (있는 이름이면 그 레벨을 옮깁니다)", out var name) is not Result.Success and var cancelled) return cancelled;
        var get = new GetPoint();
        get.SetCommandPrompt($"레벨 {name}: 높이 (그 높이의 점을 찍거나 Z 값을 입력)");
        get.AcceptNumber(true, true);
        var got = get.Get();
        double z;
        if (got == GetResult.Point) z = get.Point().Z;
        else if (got == GetResult.Number) z = get.Number();
        else return Result.Cancel;
        return RefCommand.Finish(doc, () => RefStore.SetLevel(doc, name, z));
    }
}

internal static class RefCommand
{
    public static Result Name(string prompt, out string name)
    {
        name = "";
        var get = new GetString();
        get.SetCommandPrompt(prompt);
        if (get.Get() != GetResult.String) return Result.Cancel;
        name = get.StringResult().Trim();
        if (name.Length > 0) return Result.Success;
        RhinoApp.WriteLine("JOHO: 이름이 비어 있습니다.");
        return Result.Failure;
    }

    /// <summary>기준을 바꾸고, 도면이 있으면 축선·레벨을 다시 놓는다.</summary>
    public static Result Finish(RhinoDoc doc, Action change)
    {
        try
        {
            using (DrawingWriter.Quiet()) change();
            var drawings = RefStore.ApplyAll(doc);
            if (drawings > 0) RhinoApp.WriteLine($"JOHO: 도면 {drawings}장의 축선·레벨을 다시 놓았습니다.");
        }
        catch (ArgumentException error) { RhinoApp.WriteLine("JOHO: " + error.Message); return Result.Failure; }
        doc.Views.Redraw();
        JohoDoc.RaiseChanged(doc, JohoChange.Drawings);
        return Result.Success;
    }
}
