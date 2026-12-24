using Xunit;

namespace Joho.Tests;

public class CtbTests
{
    private static readonly Standard Std = Standard.LoadBuiltIn();

    private static void AssertSamePens(PenPreset expected, PenPreset actual)
    {
        for (var aci = 1; aci <= 255; aci++)
        {
            var (a, b) = (expected.PenFor(aci), actual.PenFor(aci));
            Assert.True(PenPreset.Same(a, b), $"색 {aci}: {a.Mm}/{a.Color}/{a.Screen} ≠ {b.Mm}/{b.Color}/{b.Screen}");
        }
    }

    [Fact]
    public void 내장_선두께표_셋은_CTB로_썼다가_읽어도_같다()
    {
        foreach (var preset in Std.Presets)
        {
            var bytes = CtbFile.Write(preset);
            Assert.StartsWith("PIAFILEVERSION_2.0,CTBVER1,compress\r\npmzlibcodec", System.Text.Encoding.ASCII.GetString(bytes, 0, 60));
            AssertSamePens(preset, CtbFile.Read(bytes, "x", "x", "x.ctb"));
        }
    }

    [Fact]
    public void 머리말의_검사합은_압축한_데이터의_adler32()
    {
        var bytes = CtbFile.Write(Std.DefaultPreset);
        var at = System.Text.Encoding.ASCII.GetString(bytes, 0, 60).IndexOf("pmzlibcodec", StringComparison.Ordinal) + 11;
        var sum = BitConverter.ToUInt32(bytes, at);
        var packedLength = BitConverter.ToUInt32(bytes, at + 8);
        var packed = bytes[(at + 12)..];
        Assert.Equal((uint)packed.Length, packedLength);
        Assert.Equal(CtbFile.Adler32(packed), sum);
        Assert.Equal((uint)CtbFile.Text(bytes).Length, BitConverter.ToUInt32(bytes, at + 4));
        // adler32("Wikipedia") = 0x11E60398
        Assert.Equal(0x11E60398u, CtbFile.Adler32(System.Text.Encoding.ASCII.GetBytes("Wikipedia")));
    }

    [Fact]
    public void 개체_색과_흰색과_개체_선두께를_구분해서_쓴다()
    {
        var preset = Std.DefaultPreset.Clone();
        preset.Set(1, new Pen { Mm = null, Color = null, Screen = 100 });
        preset.Set(2, new Pen { Mm = 0.3, Color = "#ffffff", Screen = 40 });
        preset.Set(3, new Pen { Mm = 0, Color = "#ff3f00", Screen = 0 });
        var back = CtbFile.Read(CtbFile.Write(preset), "x", "x", "x.ctb");
        AssertSamePens(preset, back);
        Assert.Null(back.PenFor(1).Mm);
        Assert.Null(back.PenFor(1).Color);
        Assert.Equal("#ffffff", back.PenFor(2).Color);
        Assert.Equal(40, back.PenFor(2).Screen);
    }

    [Fact]
    public void 표에_없는_두께는_쓰지_않는_가까운_칸을_대신_쓴다()
    {
        var preset = Std.DefaultPreset.Clone();
        preset.Set(2, new Pen { Mm = 0.33, Color = "#000000", Screen = 100 });
        preset.Set(3, new Pen { Mm = 0.07, Color = "#000000", Screen = 100 });
        var table = CtbFile.WeightTable(Enumerable.Range(1, 255).Select(preset.PenFor));
        Assert.Equal(27, table.Count);
        Assert.Contains(0.33, table);
        Assert.Contains(0.07, table);
        Assert.Equal(table.OrderBy(v => v), table);
        foreach (var mm in Enumerable.Range(1, 255).Select(a => preset.PenFor(a).Mm).OfType<double>()) Assert.Contains(mm, table);
        AssertSamePens(preset, CtbFile.Read(CtbFile.Write(preset), "x", "x", "x.ctb"));
    }

    [Fact]
    public void 두께가_27가지를_넘으면_쓰지_않고_이유를_말한다()
    {
        var preset = Std.DefaultPreset.Clone();
        for (var i = 1; i <= 40; i++) preset.Set(i, new Pen { Mm = 0.01 * i + 2.2, Color = "#000000", Screen = 100 });
        Assert.Throws<InvalidOperationException>(() => CtbFile.Write(preset));
    }

    [Fact]
    public void CTB가_아닌_파일은_읽지_않는다()
    {
        Assert.Throws<InvalidDataException>(() => CtbFile.ReadPens(System.Text.Encoding.ASCII.GetBytes("hello world, this is not a ctb file at all")));
        var cut = CtbFile.Write(Std.DefaultPreset)[..80];
        Assert.Throws<InvalidDataException>(() => CtbFile.ReadPens(cut));
    }

    [Fact]
    public void 펜을_기본값과_같게_바꾸면_따로_적지_않는다()
    {
        var preset = Std.DefaultPreset.Clone();
        var count = preset.Pens.Count;
        preset.Set(2, preset.Default);
        Assert.Equal(count - 1, preset.Pens.Count);
        Assert.True(PenPreset.Same(preset.Default, preset.PenFor(2)));
        Assert.Throws<ArgumentOutOfRangeException>(() => preset.Set(256, preset.Default));
    }

    [Fact]
    public void 불러오기_복제_삭제_원래대로()
    {
        var std = Std.Clone();
        var bytes = CtbFile.Write(Std.FindPreset("thick")!);
        var a = PresetEdit.Import(std, Std, bytes, "/어딘가/SD용 도면.ctb");
        Assert.Equal(("sd용-도면", "SD용 도면", "SD용 도면.ctb"), (a.Id, a.Name, a.Source));
        Assert.Equal(4, std.Presets.Count);
        // 같은 파일을 다시 불러오면 바뀐다(늘지 않는다)
        var again = PresetEdit.Import(std, Std, CtbFile.Write(Std.FindPreset("thin")!), "SD용 도면.ctb");
        Assert.Equal(4, std.Presets.Count);
        Assert.Equal(a.Id, again.Id);
        AssertSamePens(Std.FindPreset("thin")!, std.FindPreset(a.Id)!);
        // 회사 CTB와 같은 파일 이름이어도 내장 표는 그대로 두고 새로 넣는다
        var c = PresetEdit.Import(std, Std, bytes, "J_CTB_100.ctb");
        Assert.Equal("j-ctb-100", c.Id);
        AssertSamePens(Std.DefaultPreset, std.DefaultPreset);

        var copy = PresetEdit.Duplicate(std, "standard");
        Assert.Equal("기본 사본", copy.Name);
        Assert.NotEqual("standard", copy.Id);
        copy.Set(2, new Pen { Mm = 0.5, Color = "#000000", Screen = 100 });
        Assert.Equal(0.3, std.DefaultPreset.PenFor(2).Mm);

        Assert.Throws<InvalidOperationException>(() => PresetEdit.Remove(std, Std, "standard"));
        PresetEdit.Remove(std, Std, copy.Id);
        Assert.Null(std.FindPreset(copy.Id));

        std.DefaultPreset.Set(2, new Pen { Mm = 0.5, Color = "#000000", Screen = 100 });
        Assert.True(PresetEdit.IsEdited(Std, std.DefaultPreset));
        PresetEdit.Restore(std, Std, "standard");
        Assert.False(PresetEdit.IsEdited(Std, std.DefaultPreset));
        Assert.Throws<InvalidOperationException>(() => PresetEdit.Restore(std, Std, a.Id));
        Assert.Empty(std.Validate());
    }

    [Fact]
    public void 틀린_펜_값은_표준_검사에_걸린다()
    {
        var std = Std.Clone();
        std.DefaultPreset.Pens["2"] = new Pen { Mm = 9, Color = "red", Screen = 140 };
        std.DefaultPreset.Pens["300"] = new Pen();
        var problems = std.Validate();
        Assert.Equal(4, problems.Count);
    }

    [Fact]
    public void 회사_CTB를_읽으면_내장_선두께표와_같다()
    {
        // 원본 CTB는 저장소에 넣지 않는다(initial_src). 있을 때만 견준다.
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "initial_src", "temp_guide", "CTB"))) dir = Path.GetDirectoryName(dir);
        if (dir is null) return;
        foreach (var preset in Std.Presets)
        {
            var path = Path.Combine(dir, "initial_src", "temp_guide", "CTB", preset.Source);
            if (!File.Exists(path)) continue;
            var read = CtbFile.Read(File.ReadAllBytes(path), preset.Id, preset.Name, preset.Source);
            AssertSamePens(preset, read);
            Assert.True(PenPreset.Same(preset.Default, read.Default));
            Assert.Equal(preset.Pens.Count, read.Pens.Count);
        }
    }
}
