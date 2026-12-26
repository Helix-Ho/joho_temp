using Xunit;

namespace Joho.Tests;

public class AnnotationTests
{
    private static readonly Standard Std = Standard.LoadBuiltIn();

    [Fact]
    public void BuiltInStandardCarriesAnnotation()
    {
        var a = Std.Annotation;
        Assert.Equal(new[] { "label", "room", "note", "title" }, a.Text.Keys);
        Assert.Equal(1.5, a.Dimension.TextHeight);
        Assert.Equal("J-ANNO-DIM", a.Dimension.Layer);
        Assert.Equal("grid", a.Grid.Symbol);
        Assert.Equal("J-ST-AXIS-BUB", a.FindSymbol("grid").Layer);
        Assert.Equal("J-ANNO-LEVEL", a.Level.Layer);
    }

    [Fact]
    public void TextStyleIsFoundWithoutCaseAndDefaultsToLabel()
    {
        Assert.Equal(2.0, Std.Annotation.FindText("ROOM").Height);
        Assert.Same(Std.Annotation.FindText("label"), Std.Annotation.FindText(null));
        Assert.Throws<ArgumentException>(() => Std.Annotation.FindText("없는 것"));
    }

    [Theory]
    [InlineData(6630, "6,630")]
    [InlineData(999.6, "1,000")]
    [InlineData(450, "450")]
    [InlineData(12000.4, "12,000")]
    public void DimensionTextHasThousandsSeparators(double length, string text) =>
        Assert.Equal(text, Std.Annotation.Dimension.Format(length));

    [Theory]
    [InlineData(0, "GL ± 0.00")]
    [InlineData(4000, "GL + 4.00")]
    [InlineData(18260, "GL + 18.26")]
    [InlineData(-300, "GL − 0.30")]
    public void LevelTextIsMetresFromDatum(double z, string text) =>
        Assert.Equal(text, Std.Annotation.Level.Format(z));

    [Fact]
    public void LevelDatumMoves()
    {
        var level = new LevelDef { DatumZ = 100, Datum = "EL", Unit = "mm" };
        Assert.Equal("EL + 3,900", level.Format(4000));
    }

    [Fact]
    public void AnnotationLayerMustExist()
    {
        var std = Std.Clone();
        std.Annotation.Dimension.Layer = "J-없는-레이어";
        Assert.Contains(std.Validate(), e => e.Contains("J-없는-레이어"));
    }

    [Fact]
    public void CloneKeepsAnnotation()
    {
        var std = Std.Clone();
        std.Annotation.Dimension.TextHeight = 2.0;
        Assert.Equal(2.0, std.Clone().Annotation.Dimension.TextHeight);
        Assert.Equal(1.5, Std.Annotation.Dimension.TextHeight);
    }

    [Fact]
    public void BuiltInSymbolsAreWellFormed()
    {
        Assert.Empty(Std.Annotation.SymbolProblems());
        Assert.Equal(new[] { "name" }, Std.Annotation.FindSymbol("GRID").Slots());
        Assert.Equal(new[] { "number", "series", "sheet", "title", "scale" }, Std.Annotation.FindSymbol("title").Slots());
        Assert.Throws<ArgumentException>(() => Std.Annotation.FindSymbol("없는 기호"));
    }

    [Fact]
    public void OldCopyWithoutSymbolsUsesBuiltInOnes()
    {
        var std = Std.Clone();
        std.Annotation.Symbols.Clear();
        Assert.Equal("J-ANNO-LEVEL", std.Annotation.FindSymbol("level").Layer);
        Assert.Empty(std.Validate());
    }

    [Fact]
    public void SymbolPartMustBeOneKind()
    {
        var std = Std.Clone();
        std.Annotation.Symbols["grid"].Parts.Add(new SymbolPart { Circle = new[] { 0.0, 0, 1 }, Line = new[] { new[] { 0.0, 0 }, new[] { 1.0, 0 } } });
        std.Annotation.Symbols["room"].Parts.Add(new SymbolPart { Frame = "없는 칸", At = new[] { 0.0, 0 }, Height = 4 });
        var problems = std.Validate();
        Assert.Contains(problems, e => e.Contains("기호 'grid'"));
        Assert.Contains(problems, e => e.Contains("없는 글자 칸"));
    }
}
