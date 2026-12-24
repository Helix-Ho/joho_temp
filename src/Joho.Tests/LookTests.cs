using Xunit;

namespace Joho.Tests;

public class LookTests
{
    private static readonly Standard Std = Standard.LoadBuiltIn();
    private static readonly PenPreset Preset = Std.DefaultPreset;

    [Fact]
    public void 짧은_이름은_J를_뗀다()
    {
        var layer = Std.FindLayer("J-ELEV-OUT1")!;
        Assert.Equal("ELEV-OUT1", layer.ShortName);
        Assert.Equal("ELEV", layer.Group);
        Assert.Equal("NONE", Std.FindLayer("J-NONE")!.Group);
        Assert.Equal("이름", LayerDef.Short("이름"));
    }

    [Fact]
    public void 구조체는_절단_2번_채움_252번_보이는_선은_규칙()
    {
        var look = ClassLook.Resolve(Std, Std.FindClass("structure"), Preset);
        Assert.False(look.Hidden);
        Assert.Equal(("J-WALL-1", 2, 0.30), (look.Cut!.Layer, look.Cut.Aci, look.Cut.Mm));
        Assert.Equal(0x000000, look.Cut.PrintRgb);
        Assert.Equal(("J-ST-CONC-PAT1", 252), (look.FillLayer!.Layer, look.FillLayer.Aci));
        Assert.True(look.Fill!.IsSolid);
        Assert.True(look.SeenByRule);
        Assert.Equal(("J-ELEV-OUT1", 2), (look.SceneOutline!.Layer, look.SceneOutline.Aci));
        Assert.Equal(("J-ELEV-OUT3", 7), (look.Seen!.Layer, look.Seen.Aci));
        Assert.Equal(("J-ELEV-OUT4", 5), (look.InnerEdge!.Layer, look.InnerEdge.Aci));
        Assert.Equal("J-HIDDEN-ABOV", look.Opposite!.Layer);
        Assert.False(look.Opposite.IsContinuous);
        Assert.Equal("색 2 · 0.30", look.Cut.PenText);
    }

    [Fact]
    public void 창호_프레임은_보이는_선이_한_레이어()
    {
        var look = ClassLook.Resolve(Std, Std.FindClass("window-frame"), Preset);
        Assert.False(look.SeenByRule);
        Assert.Equal("J-WIN-FRAME", look.Cut!.Layer);
        Assert.Equal("J-WIN", look.Seen!.Layer);
        Assert.Equal("J-WIN", look.SceneOutline!.Layer);
        Assert.Equal("J-WIN", look.InnerEdge!.Layer);
        Assert.Null(look.Fill);
    }

    [Fact]
    public void 모든_분류가_엔진의_규칙과_같은_레이어로_풀린다()
    {
        foreach (var cls in Std.Classes)
        {
            var look = ClassLook.Resolve(Std, cls, Preset);
            Assert.Equal(cls.Exclude, look.Hidden);
            Assert.Equal(DrawingRules.LayerFor(Std, cls, LineKind.Cut, UnclassifiedMode.Thin), look.Cut?.Layer);
            Assert.Equal(DrawingRules.LayerFor(Std, cls, LineKind.ObjectOutline, UnclassifiedMode.Thin), look.Seen?.Layer);
            Assert.Equal(cls is { Exclude: false, Seen: null }, look.SeenByRule);
        }
    }

    [Fact]
    public void 미분류는_설정에_따라_가는_선_숨김_강조색()
    {
        var thin = ClassLook.Resolve(Std, null, Preset, UnclassifiedMode.Thin);
        Assert.Equal(("J-NONE", 9), (thin.Cut!.Layer, thin.Cut.Aci));
        Assert.Equal("J-NONE", thin.Seen!.Layer);
        Assert.False(thin.SeenByRule);
        Assert.True(ClassLook.Resolve(Std, null, Preset, UnclassifiedMode.Exclude).Hidden);
        Assert.Equal(30, ClassLook.Resolve(Std, null, Preset, UnclassifiedMode.Highlight).Cut!.Aci);
    }

    [Fact]
    public void 모델에서_나오는_레이어_44개는_표현_20가지()
    {
        var model = Std.Layers.Where(LayerLooks.IsModel).ToList();
        Assert.Equal(44, model.Count);
        var groups = LayerLooks.Group(Preset, model);
        Assert.Equal(20, groups.Count);
        Assert.Equal(44, groups.Sum(g => g.Layers.Count));
        // 굵은 것부터
        Assert.Equal(groups.Select(g => g.Mm).OrderByDescending(m => m), groups.Select(g => g.Mm));
        Assert.Equal((2, 0.30), (groups[0].Aci, groups[0].Mm));
        Assert.Equal(new[] { "WALL-1", "SECT-GL", "ELEV-OUT1" }, groups[0].Layers.Select(l => l.ShortName));
        // 문·창·계단은 표현이 같다
        var four = groups.Single(g => g.Aci == 4 && g.IsContinuous);
        Assert.Contains("DOOR", four.Layers.Select(l => l.ShortName));
        Assert.Contains("WIN-FRAME", four.Layers.Select(l => l.ShortName));
        Assert.Contains("STAIR-MAIN", four.Layers.Select(l => l.ShortName));
        // 벽 넷은 표현이 모두 다르다
        var walls = new[] { "J-WALL-1", "J-WALL-2", "J-WALL-3", "J-WALL-4" }.Select(n => LookGroup.KeyOf(Std.FindLayer(n)!)).ToList();
        Assert.Equal(4, walls.Distinct().Count());
        Assert.Equal("0.30 · 실선 · 색 2", LayerLooks.Text(groups[0], LayerLooks.LinetypeName));
    }

    [Fact]
    public void 채움_레이어는_HAT와_COL()
    {
        Assert.Equal(32, Std.Layers.Count(LayerLooks.IsFill));
        Assert.False(LayerLooks.IsModel(Std.FindLayer("J-ANNO-DIM")!));
    }

    private sealed record Row(int Order, string Name, string? Class);

    private static readonly Row[] Rows =
    {
        new(0, "구조", "structure"),
        new(1, "벽", "structure"),
        new(2, "창", "glass"),
        new(3, "Wall", null),
        new(4, "벽", "masonry"),
        new(5, "가구", "없는분류"),
        new(6, "wall", "glass"),
    };

    [Fact]
    public void 이름순_정렬은_이름이_같으면_Rhino_순서()
    {
        var sorted = LayerOrder.ByName(Rows, r => r.Name);
        Assert.Equal(new[] { 3, 6, 5, 0, 1, 4, 2 }, sorted.Select(r => r.Order));
    }

    [Fact]
    public void 분류순_정렬은_표준의_분류_순서_안에서_Rhino_순서_미분류는_끝()
    {
        var groups = LayerOrder.ByClass(Rows, r => r.Class, Std.Classes.Select(c => c.Id).ToList());
        Assert.Equal(new string?[] { "structure", "masonry", "glass", null }, groups.Select(g => g.ClassId));
        Assert.Equal(new[] { 0, 1 }, groups[0].Rows.Select(r => r.Order));
        Assert.Equal(new[] { 2, 6 }, groups[2].Rows.Select(r => r.Order));
        Assert.Equal(new[] { 3, 5 }, groups[3].Rows.Select(r => r.Order));
    }
}
