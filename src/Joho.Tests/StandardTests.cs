using Xunit;

namespace Joho.Tests;

public class StandardTests
{
    private static readonly Standard Std = Standard.LoadBuiltIn();

    [Fact]
    public void BuiltInStandardIsConsistent() => Assert.Empty(Std.Validate());

    [Fact]
    public void HasThreePresetsWithStandardDefault()
    {
        Assert.Equal(new[] { "standard", "thin", "thick" }, Std.Presets.Select(p => p.Id));
        Assert.Equal("standard", Std.DefaultPreset.Id);
    }

    // J_CTB_100.ctb의 값. Drawing1_All.pdf에서 잰 선두께와 같은 집합이다.
    [Theory]
    [InlineData("J-WALL-1", 0.30)]
    [InlineData("J-WALL-2", 0.20)]
    [InlineData("J-WALL-3", 0.10)]
    [InlineData("J-FIN-TYP1", 0.13)]
    [InlineData("J-WIN-GLAS", 0.05)]
    [InlineData("J-ELEV-OUT1", 0.30)]
    [InlineData("J-ELEV-OUT3", 0.10)]
    [InlineData("J-ELEV-OUT4", 0.05)]
    public void StandardPresetLineweights(string layer, double mm)
    {
        var (_, width) = Std.DefaultPreset.Resolve(Std.FindLayer(layer)!.Aci);
        Assert.Equal(mm, width, 3);
    }

    [Fact]
    public void HairlineAndObjectColorPens()
    {
        var preset = Std.DefaultPreset;
        // ACI 1: 검정, 0.00mm → 가장 가는 선
        Assert.Equal((0x000000, Pen.HairlineMm), preset.Resolve(1));
        // ACI 252: 개체 색(회색) 그대로
        Assert.Equal(Aci.ToRgb(252), preset.Resolve(252).Rgb);
        // ACI 30: 빨강 0.18 (변경 표시)
        Assert.Equal((0xFF0000, 0.18), preset.Resolve(30));
        // ACI 7의 개체 색(흰색)은 검정으로, 255는 흰색 그대로
        var objectColor = new PenPreset { Default = new Pen { Mm = 0.1 } };
        Assert.Equal(0x000000, objectColor.Resolve(7).Rgb);
        Assert.Equal(0xFFFFFF, objectColor.Resolve(255).Rgb);
    }

    [Fact]
    public void ScreeningFadesTowardWhite()
    {
        var preset = new PenPreset { Default = new Pen { Mm = 0.1, Color = "#000000", Screen = 60 } };
        var (rgb, _) = preset.Resolve(5);
        Assert.Equal(Aci.Join(102, 102, 102), rgb);
    }

    [Fact]
    public void AciRoundTrip()
    {
        Assert.Equal(0xFF0000, Aci.ToRgb(1));
        Assert.Equal(0xFFFF00, Aci.ToRgb(2));
        Assert.Equal(0xCC6666, Aci.ToRgb(13));
        Assert.Equal(13, Aci.FromRgb(0xCC6666));
        Assert.Null(Aci.FromRgb(0x123456));
        Assert.Throws<ArgumentOutOfRangeException>(() => Aci.ToRgb(0));
    }

    [Fact]
    public void JsonRoundTripKeepsEverything()
    {
        var copy = Std.Clone();
        Assert.Equal(Std.ToJson(), copy.ToJson());
        Assert.Empty(copy.Validate());
        Assert.Equal(Std.Layers.Count, copy.Layers.Count);
    }

    [Fact]
    public void ValidateReportsBrokenReferences()
    {
        var broken = Std.Clone();
        broken.Classes[0].Cut = "J-NOPE";
        broken.Layers[1].Aci = 300;
        var problems = broken.Validate();
        Assert.Contains(problems, p => p.Contains("J-NOPE"));
        Assert.Contains(problems, p => p.Contains("ACI 300"));
    }

    [Fact]
    public void PaperA3MatchesTitleBlock()
    {
        var a3 = Std.DefaultPaper;
        Assert.Equal((420.0, 297.0), (a3.Width, a3.Height));
        Assert.Equal((352.0, 279.0), (a3.AreaWidth, a3.AreaHeight));
        Assert.Contains("title", a3.Fields.Keys);
    }
}

public class RulesTests
{
    private static readonly Standard Std = Standard.LoadBuiltIn();

    [Theory]
    [InlineData("structure", LineKind.Cut, "J-WALL-1")]
    [InlineData("structure", LineKind.Seen, "J-ELEV-OUT3")]
    [InlineData("structure", LineKind.Outline, "J-ELEV-OUT1")]
    [InlineData("structure", LineKind.Opposite, "J-HIDDEN-ABOV")]
    [InlineData("glass", LineKind.Cut, "J-WIN-GLAS")]
    [InlineData("window-frame", LineKind.Seen, "J-WIN")]
    [InlineData("window-frame", LineKind.Outline, "J-ELEV-OUT1")]
    [InlineData("exclude", LineKind.Cut, null)]
    [InlineData("exclude", LineKind.Opposite, null)]
    public void ClassAndKindPickLayer(string classId, LineKind kind, string? layer) =>
        Assert.Equal(layer, DrawingRules.LayerFor(Std, Std.FindClass(classId), kind, UnclassifiedMode.Thin));

    [Fact]
    public void UnclassifiedFollowsMode()
    {
        Assert.Equal("J-NONE", DrawingRules.LayerFor(Std, null, LineKind.Cut, UnclassifiedMode.Thin));
        Assert.Equal("J-NONE", DrawingRules.LayerFor(Std, null, LineKind.Seen, UnclassifiedMode.Highlight));
        // 미분류의 선은 외곽선 자리에서도 미분류 레이어다(분류되지 않았다는 것이 보여야 한다).
        Assert.Equal("J-NONE", DrawingRules.LayerFor(Std, null, LineKind.Outline, UnclassifiedMode.Thin));
        Assert.Null(DrawingRules.LayerFor(Std, null, LineKind.Cut, UnclassifiedMode.Exclude));
        var none = Std.FindLayer("J-NONE")!;
        Assert.Equal(9, DrawingRules.DisplayAci(Std, none, UnclassifiedMode.Thin));
        Assert.Equal(30, DrawingRules.DisplayAci(Std, none, UnclassifiedMode.Highlight));
        Assert.Equal(2, DrawingRules.DisplayAci(Std, Std.FindLayer("J-WALL-1")!, UnclassifiedMode.Highlight));
    }

    [Fact]
    public void FillOnlyWhereDefined()
    {
        Assert.True(DrawingRules.FillFor(Std.FindClass("structure"))!.IsSolid);
        Assert.Equal("User_45_100", DrawingRules.FillFor(Std.FindClass("insulation"))!.Pattern);
        Assert.Null(DrawingRules.FillFor(Std.FindClass("finish")));
        Assert.Null(DrawingRules.FillFor(null));
    }

    [Fact]
    public void LayerLinkInheritsFromNearestAncestor()
    {
        Guid root = Guid.NewGuid(), mid = Guid.NewGuid(), leaf = Guid.NewGuid(), other = Guid.NewGuid();
        var own = new Dictionary<Guid, string?> { [root] = "structure", [mid] = null, [leaf] = " ", [other] = "glass" };
        var parent = new Dictionary<Guid, Guid> { [root] = Guid.Empty, [mid] = root, [leaf] = mid, [other] = root };
        LayerLink R(Guid id) => ClassLinks.Resolve(id, g => own[g], g => parent[g]);

        Assert.Equal(new LayerLink("structure", false), R(root));
        Assert.Equal(new LayerLink("structure", true), R(mid));
        Assert.Equal(new LayerLink("structure", true), R(leaf));
        Assert.Equal(new LayerLink("glass", false), R(other));

        own[root] = null;
        Assert.Equal(LayerLink.None, R(leaf));
    }

    [Fact]
    public void PaperFitAtScale()
    {
        var a3 = Std.DefaultPaper;
        Assert.Equal((35200.0, 27900.0), PaperFit.ModelSize(a3, 100));
        Assert.True(PaperFit.Fits(a3, 100, 35200, 27900));
        Assert.False(PaperFit.Fits(a3, 100, 35201, 1000));
        Assert.Equal(100, PaperFit.SuggestScale(a3, 30000, 20000));
        Assert.Equal(150, PaperFit.SuggestScale(a3, 40000, 20000));
        Assert.Equal("1/150", PaperFit.ScaleText(150));
    }
}

public class SchemaTests
{
    [Fact]
    public void SettingsRoundTripAndDefaults()
    {
        var s = JohoSettings.Parse(null);
        Assert.Equal(("standard", true, UnclassifiedMode.Thin, true), (s.Preset, s.AutoUpdate, s.Unclassified, s.ShowAdditions));
        s.Unclassified = UnclassifiedMode.Highlight;
        s.Preset = "thick";
        var back = JohoSettings.Parse(s.ToJson());
        Assert.Equal((UnclassifiedMode.Highlight, "thick"), (back.Unclassified, back.Preset));
        Assert.Contains("\"Highlight\"", s.ToJson());
    }

    [Fact]
    public void SectionRoundTripAndDate()
    {
        var sec = new SectionData { Id = SectionData.NewId(), Name = "지상 1층 평면도", Scale = 150, Opposite = true, Origin = new[] { 1000.0, -2000.0 } };
        var back = SectionData.Parse(sec.ToJson())!;
        Assert.Equal((sec.Id, "지상 1층 평면도", 150, true), (back.Id, back.Name, back.Scale, back.Opposite));
        Assert.Equal(new[] { 1000.0, -2000.0 }, back.Origin);
        Assert.Equal("2026.12", back.DateText(new DateTime(2026, 12, 24)));
        back.Date = "2027.01";
        Assert.Equal("2027.01", back.DateText(new DateTime(2026, 12, 24)));
        Assert.Null(SectionData.Parse("not json"));
        Assert.Null(SectionData.Parse(""));
    }
}

public class NumberSpreadTests
{
    [Fact]
    public void 닿지_않는_숫자는_제_구간의_가운데에_있다()
    {
        var placed = NumberSpread.Place(new[] { 500.0, 2000, 5000 }, new[] { 300.0, 300, 300 }, 100);
        Assert.Equal(new[] { 500.0, 2000, 5000 }, placed);
    }

    [Fact]
    public void 구간보다_넓어도_이웃과_닿지_않으면_가운데에_있다()
    {
        // 60 | 200 | 60 (표준 샘플 도면의 좁은 치수): 숫자의 폭이 구간보다 넓어도 서로 닿지 않는다.
        var placed = NumberSpread.Place(new[] { 30.0, 160, 290 }, new[] { 90.0, 130, 90 }, 15);
        Assert.Equal(new[] { 30.0, 160, 290 }, placed);
    }

    [Fact]
    public void 닿는_이웃은_닿지_않을_만큼만_양쪽으로_같이_밀린다()
    {
        // 가운데가 100 떨어진 두 숫자(폭 300, 간격 100): 400 떨어져야 하므로 150씩 벌어진다.
        var placed = NumberSpread.Place(new[] { 1000.0, 1100 }, new[] { 300.0, 300 }, 100);
        Assert.Equal(850, placed[0], 6);
        Assert.Equal(1250, placed[1], 6);
    }

    [Fact]
    public void 좁은_구간이_이어지면_한_묶음으로_벌어지고_멀리_있는_숫자는_그대로다()
    {
        var centers = new[] { 1000.0, 1100, 1200, 9000 };
        var widths = new[] { 300.0, 300, 300, 300 };
        var placed = NumberSpread.Place(centers, widths, 100);
        // 세 숫자가 400 간격으로 놓이고 묶음의 가운데(1100)는 그대로다.
        Assert.Equal(700, placed[0], 6);
        Assert.Equal(1100, placed[1], 6);
        Assert.Equal(1500, placed[2], 6);
        Assert.Equal(9000, placed[3]);
        for (var i = 1; i < placed.Length; i++)
            Assert.True(placed[i] - placed[i - 1] >= (widths[i] + widths[i - 1]) / 2 + 100 - 1e-9);
    }

    [Fact]
    public void 밀려난_묶음이_옆_숫자에_닿으면_그_숫자도_함께_밀린다()
    {
        var centers = new[] { 1000.0, 1100, 1450 };
        var widths = new[] { 300.0, 300, 300 };
        var placed = NumberSpread.Place(centers, widths, 100);
        for (var i = 1; i < placed.Length; i++)
            Assert.True(placed[i] - placed[i - 1] >= 400 - 1e-9);
        // 옮긴 거리의 합은 0이다(한쪽으로 쏠리지 않는다).
        Assert.Equal(0, placed.Zip(centers, (p, c) => p - c).Sum(), 6);
    }

    private static double[] Clear(double[] centers, double[] widths, double[] lines, params int[] pinned) =>
        NumberSpread.Clear(centers, widths, centers.Select((_, i) => pinned.Contains(i)).ToArray(), lines.Select(x => (x, x)).ToArray(), 100);

    [Fact]
    public void 축선이_지나는_숫자는_덜_움직이는_쪽으로_닿지_않을_만큼만_비킨다()
    {
        // 폭 300, 간격 100: 축선에서 250 떨어진 자리.
        Assert.Equal(new[] { 1250.0 }, Clear(new[] { 1020.0 }, new[] { 300.0 }, new[] { 1000.0 }));
        Assert.Equal(new[] { 750.0 }, Clear(new[] { 980.0 }, new[] { 300.0 }, new[] { 1000.0 }));
        // 같으면 +쪽(종이에서 오른쪽·위).
        Assert.Equal(new[] { 1250.0 }, Clear(new[] { 1000.0 }, new[] { 300.0 }, new[] { 1000.0 }));
        // 지나지 않으면 가까워도 그대로다.
        Assert.Equal(new[] { 1160.0 }, Clear(new[] { 1160.0 }, new[] { 300.0 }, new[] { 1000.0 }));
        // 비킨 자리를 다른 축선이 지나면 그 축선까지 벗어난 자리로 견준다: 오른쪽은 1640, 왼쪽은 750.
        Assert.Equal(new[] { 750.0 }, Clear(new[] { 1020.0 }, new[] { 300.0 }, new[] { 1000.0, 1390 }));
    }

    [Fact]
    public void 비킨_숫자가_이웃에_닿으면_이웃도_같은_쪽으로_밀린다()
    {
        var placed = Clear(new[] { 600.0, 1010, 1420, 9000 }, new[] { 300.0, 300, 300, 300 }, new[] { 1000.0 });
        Assert.Equal(new[] { 600.0, 1250, 1650, 9000 }, placed);
        // 밀린 자리를 축선이 지나면 그 축선도 벗어난다.
        Assert.Equal(new[] { 1250.0, 1950 }, Clear(new[] { 1010.0, 1420 }, new[] { 300.0, 300 }, new[] { 1000.0, 1700 }));
    }

    [Fact]
    public void 손으로_자리를_정한_숫자는_비키지도_밀리지도_않는다()
    {
        Assert.Equal(new[] { 1000.0 }, Clear(new[] { 1000.0 }, new[] { 300.0 }, new[] { 1000.0 }, 0));
        Assert.Equal(new[] { 1250.0, 1420 }, Clear(new[] { 1010.0, 1420 }, new[] { 300.0, 300 }, new[] { 1000.0 }, 1));
    }

    [Fact]
    public void 표제란의_개정_칸은_다섯_줄이고_맨_위_칸이_첫_줄이다()
    {
        var revision = Standard.LoadBuiltIn().Paper[PaperDef.DefaultId].Revision!;
        Assert.Equal((5, 87.0, 5.0), (revision.Rows, revision.RowsFrom, revision.RowHeight));
        Assert.Equal(109.5, revision.RowMiddle(0));
        Assert.Equal(89.5, revision.RowMiddle(4));
        // DATE 칸 안의 점만 줄을 가진다.
        Assert.Equal(4, revision.DateRowAt(396.5, 89.5));
        Assert.Equal(0, revision.DateRowAt(396.5, 111.0));
        Assert.Equal(-1, revision.DateRowAt(396.5, 84.0));
        Assert.Equal(-1, revision.DateRowAt(396.5, 113.0));
        Assert.Equal(-1, revision.DateRowAt(385.0, 89.5));
    }

    [Fact]
    public void 개정_줄은_글로_적고_읽으며_칸보다_많으면_뒤의_것만_적는다()
    {
        var rows = RevisionLines.Parse("1 | 창호 변경 | 26.12.27 | HJ\n\n2 | 계단 수정\n | | | ");
        Assert.Equal(2, rows.Count);
        Assert.Equal(("1", "창호 변경", "26.12.27", "HJ"), (rows[0].No, rows[0].Note, rows[0].Date, rows[0].App));
        Assert.Equal(("2", "계단 수정", "", ""), (rows[1].No, rows[1].Note, rows[1].Date, rows[1].App));
        Assert.Equal("1 | 창호 변경 | 26.12.27 | HJ\n2 | 계단 수정", RevisionLines.Format(rows));
        Assert.True(RevisionLines.Parse(RevisionLines.Format(rows)).Zip(rows).All(p => p.First.Same(p.Second)));
        var many = Enumerable.Range(1, 7).Select(i => new RevisionRow { No = i.ToString() }).ToList();
        Assert.Equal(new[] { "3", "4", "5", "6", "7" }, RevisionLines.Shown(many, 5).Select(r => r.No));
        Assert.Equal(2, RevisionLines.Shown(rows, 5).Count);
        // 옛 파일의 단면 자료에는 개정이 없다.
        Assert.Empty(SectionData.Parse("{\"id\":\"a\",\"name\":\"n\"}")!.Revisions);
    }

    [Fact]
    public void 빈_도면은_목록으로_적고_읽으며_옛_자료는_빈_도면이_아니다()
    {
        var sheets = new List<SectionData>
        {
            new() { Id = "a1", Name = "건축개요", Scale = PaperFit.BlankScale, Blank = true, NoScale = true, Number = "A-001" },
            new() { Id = "b2", Name = "도면 목록표", Scale = 1, Blank = true, Revisions = { new RevisionRow { No = "1", Date = "26.12.27" } } },
        };
        var read = SectionData.ParseList(SectionData.FormatList(sheets));
        Assert.Equal(new[] { "a1", "b2" }, read.Select(d => d.Id));
        Assert.All(read, d => Assert.True(d.Blank));
        Assert.Equal(("건축개요", 100, "A-001"), (read[0].Name, read[0].Scale, read[0].Number));
        Assert.Equal("26.12.27", read[1].Revisions.Single().Date);
        // 없으면 적지 않고, 읽지 못하는 글은 빈 도면이 없는 것과 같다.
        Assert.Null(SectionData.FormatList(new List<SectionData>()));
        Assert.Empty(SectionData.ParseList(null));
        Assert.Empty(SectionData.ParseList("{ 깨진 글"));
        // 옛 파일의 단면 자료에는 이 항목이 없다: 단면이다.
        Assert.False(SectionData.Parse("{\"id\":\"a\",\"name\":\"n\"}")!.Blank);
        // 축척 없는 빈 도면: SCALE 칸에는 NONE(표준도의 도면 목록표), 모델 공간에서는 표준도의 시트(1/100 A3)와 같은 크기.
        Assert.True(read[0].NoScale);
        Assert.Equal(("NONE", "1/1"), (read[0].ScaleLabel, read[1].ScaleLabel));
        Assert.Equal(100, PaperFit.BlankScale);
        // 단면이 있는 도면은 언제나 제 축척을 적는다.
        Assert.Equal("1/200", new SectionData { Scale = 200, NoScale = true }.ScaleLabel);
    }

    [Fact]
    public void 표의_모양은_표준도의_도면_목록표에서_읽은_값이다()
    {
        var table = Standard.LoadBuiltIn().Annotation.Table;
        Assert.Equal(("J-ANNO-GRA1", "J-ANNO-TEXT1", "J-ANNO-TEXT2"), (table.LineLayer, table.TextLayer, table.HeaderLayer));
        Assert.Equal((2.0, 6.0, 8.0, 3.0), (table.TextHeight, table.RowHeight, table.HeaderHeight, table.TitleHeight));
        // 폭을 주지 않은 칸: 가장 긴 글자 + 왼쪽 5.0 + 오른쪽 1.4, 1mm 단위로 올림.
        Assert.Equal(17, table.ColumnWidth(10.0));
        Assert.Equal(7, table.ColumnWidth(0));
    }

    [Fact]
    public void 표준의_숫자_간격은_1mm다() => Assert.Equal(1.0, Standard.LoadBuiltIn().Annotation.Dimension.NumberGap);
}

public class M5RuleTests
{
    private static readonly Standard Std = Standard.LoadBuiltIn();

    [Fact]
    public void BackdropClassesAreGroundAndContext() =>
        Assert.Equal(new[] { "context", "entourage", "ground", "site-boundary" }, Std.Classes.Where(c => c.Backdrop).Select(c => c.Id).OrderBy(id => id).ToArray());

    [Fact]
    public void 보이는_선은_분류마다_하나이고_외곽선은_규칙_하나다()
    {
        Assert.Equal("J-ELEV-OUT1", Std.Rules.Outline);
        foreach (var cls in Std.Classes.Where(c => c is { Exclude: false, Vertical: false })) Assert.False(string.IsNullOrEmpty(cls.Seen));
        Assert.DoesNotContain("sceneOutline", Std.ToJson());
        Assert.False(new SectionData().Outline);
    }

    [Fact]
    public void 옛_표준_사본은_전체_윤곽이_외곽선_개체_윤곽이_보이는_선이_된다()
    {
        // 보이는 선을 전체 윤곽·개체 윤곽·안쪽 모서리로 나누던 때에 3dm에 저장된 사본
        var node = System.Text.Json.Nodes.JsonNode.Parse(Std.ToJson())!.AsObject();
        var rules = node["rules"]!.AsObject();
        rules.Remove("outline");
        rules["sceneOutline"] = "J-ELEV-OUT2";
        rules["objectOutline"] = "J-ELEV-OUT4";
        rules["innerEdge"] = "J-ELEV-OUT5";
        foreach (var cls in node["classes"]!.AsArray())
            if (cls!["id"]!.GetValue<string>() is "structure" or "finish") cls.AsObject().Remove("seen");
        var old = Standard.Parse(node.ToJsonString());
        Assert.Empty(old.Validate());
        Assert.Equal("J-ELEV-OUT2", old.Rules.Outline);
        Assert.Equal("J-ELEV-OUT4", old.FindClass("structure")!.Seen);
        Assert.Equal("J-ELEV-OUT4", old.FindClass("finish")!.Seen);
        Assert.Equal("J-WIN", old.FindClass("window-frame")!.Seen);
        Assert.Null(old.FindClass("site-boundary")!.Seen);
        // 다시 저장하면 지금의 꼴이다.
        var again = old.ToJson();
        Assert.DoesNotContain("sceneOutline", again);
        Assert.DoesNotContain("objectOutline", again);
        Assert.Equal("J-ELEV-OUT2", Standard.Parse(again).Rules.Outline);
    }

    [Fact]
    public void HighlightModeRecolorsOnlyTheUnclassifiedLayer()
    {
        var none = Std.FindLayer(Std.Rules.Unclassified)!;
        var wall = Std.FindLayer("J-WALL-1")!;
        Assert.Equal(Std.Rules.HighlightAci, DrawingRules.DisplayAci(Std, none, UnclassifiedMode.Highlight));
        Assert.Equal(none.Aci, DrawingRules.DisplayAci(Std, none, UnclassifiedMode.Thin));
        Assert.Equal(wall.Aci, DrawingRules.DisplayAci(Std, wall, UnclassifiedMode.Highlight));
    }

    [Fact]
    public void DashedLayersUseDefinedLinetypesWithGaps()
    {
        var opposite = Std.FindLayer(Std.Rules.Opposite)!;
        Assert.False(opposite.IsContinuous);
        foreach (var layer in Std.Layers.Where(l => !l.IsContinuous))
        {
            var linetype = Std.FindLinetype(layer.Linetype);
            Assert.NotNull(linetype);
            Assert.Contains(linetype!.Pattern, v => v < 0);
        }
    }

    [Fact]
    public void SuggestedScaleIsTheLargestThatFitsA3()
    {
        var paper = Std.DefaultPaper;
        Assert.Equal(60, PaperFit.SuggestScale(paper, 18000, 14000));
        Assert.Equal(100, PaperFit.SuggestScale(paper, 33000, 13000));
        Assert.True(PaperFit.Fits(paper, 60, 18000, 14000));
        Assert.False(PaperFit.Fits(paper, 50, 18000, 14000));
    }

    [Fact]
    public void SectionKeepsSheetStateAcrossRoundTrip()
    {
        var data = new SectionData { Id = "abcd1234", Name = "1층 평면도", Scale = 100, Origin = new[] { 40000.0, -8000.0 }, SheetScale = 60, Layout = "layout-id" };
        var back = SectionData.Parse(data.ToJson())!;
        Assert.Equal(new[] { 40000.0, -8000.0 }, back.Origin);
        Assert.Equal(60, back.SheetScale);
        Assert.Equal("layout-id", back.Layout);
        Assert.Null(SectionData.Parse("{ not json"));
    }
}

public class Revision1Tests
{
    private static readonly Standard Std = Standard.LoadBuiltIn();

    // 점 하나로 만드는 단면의 크기: 도면 칸(352×279)에서 위(36)·왼쪽(46)의 띠와 오른쪽·아래의 여백(10)을 뺀 296×233mm.
    [Theory]
    [InlineData(200, 59_200, 46_600)]
    [InlineData(100, 29_600, 23_300)]
    [InlineData(50, 14_800, 11_650)]
    public void FitSizeLeavesRoomForGridAndDimensions(int scale, double width, double height)
    {
        var paper = Std.DefaultPaper;
        Assert.Equal((width, height), PaperFit.FitSize(paper, scale));
        Assert.True(PaperFit.Fits(paper, scale, width, height));
        Assert.Equal(new[] { 16 + 46.0, 9 + 10, 368 - 10, 288 - 36 }, paper.ContentArea);
    }

    // 표준도의 띠: 도면 칸의 끝에서 축선 기호 20, 치수선 32·28·24(안쪽 단부터), 안쪽 끝 36. 위와 왼쪽에만 있다.
    [Fact]
    public void BandFollowsTheStandardSheet()
    {
        var band = Std.DefaultPaper.Band;
        Assert.Equal(new[] { "top", "left" }, band.Sides);
        Assert.Equal((20, 36, 10), (band.Grid, band.Inner, band.Margin));
        Assert.Equal(new[] { 32.0, 28, 24 }, band.Dims);
        Assert.Equal((36, 10), (band.Depth("top"), band.Depth("bottom")));
        // 층 레벨 기호는 축선 기호처럼 도면틀에서 12 떨어져 놓인다(12 ~ 30). 그 자리를 내려고 왼쪽 띠는 10 깊다.
        Assert.Equal((12, 18), (band.Level, band.LevelLength));
        Assert.Equal((10, 0, 0), (band.Extra("left"), band.Extra("top"), band.Extra("right")));
        Assert.Equal((46, 46), (band.InnerOf("left"), band.Depth("left")));
        Assert.Equal((42, 38, 34), (band.DimOf("left", 1, 4), band.DimOf("left", 2, 4), band.DimOf("left", 3, 4)));
        Assert.Equal((32, 24, 20), (band.DimOf("top", 1, 4), band.DimOf("top", 3, 4), band.DimOf("top", 4, 4)));
        Assert.True(band.Level + band.LevelLength < band.DimOf("left", 3, 4));
    }

    // 띠의 새 값이 없는 옛 표준 사본은 전과 같다: 레벨 2 ~ 20, 왼쪽도 36.
    [Fact]
    public void OldBandWithoutDeeperStaysAsItWas()
    {
        var band = System.Text.Json.JsonSerializer.Deserialize<BandDef>(
            "{\"sides\": [\"top\", \"left\"], \"grid\": 20, \"level\": 2, \"dims\": [32, 28, 24], \"refTier\": 2, \"inner\": 36, \"margin\": 10}",
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        Assert.Equal((2, 20), (band.Level, band.Level + band.LevelLength));
        Assert.Equal((36, 24), (band.Depth("left"), band.DimOf("left", 3, 4)));
    }

    // 계단 채움: 켠 도면에서만 계단의 잘린 면을 구조체처럼 그린다. 보이는 선과 다른 분류는 그대로다.
    [Fact]
    public void StairFillDrawsTheCutStairLikeStructure()
    {
        var stair = Std.FindClass("stair")!;
        var structure = Std.FindClass("structure")!;
        Assert.Equal("structure", stair.FillAs);
        Assert.Same(stair, DrawingRules.CutClass(Std, stair, stairFill: false));
        Assert.Same(structure, DrawingRules.CutClass(Std, stair, stairFill: true));
        Assert.Same(structure, DrawingRules.CutClass(Std, structure, stairFill: true));
        Assert.Null(DrawingRules.CutClass(Std, null, stairFill: true));
        var railing = Std.FindClass("railing")!;
        Assert.Same(railing, DrawingRules.CutClass(Std, railing, stairFill: true));
        // 가리킨 분류가 표준에 없으면 자기 분류 그대로(오류가 아니다).
        var copy = Std.Clone();
        copy.FindClass("stair")!.FillAs = "없는 분류";
        Assert.Same(copy.FindClass("stair"), DrawingRules.CutClass(copy, copy.FindClass("stair"), stairFill: true));
        Assert.Empty(copy.Validate());
    }

    // fitArea를 적은 표준 사본은 그 크기를 쓴다.
    [Fact]
    public void FitAreaOverridesTheContentArea()
    {
        var paper = Std.Clone().DefaultPaper;
        paper.FitArea = new[] { 264.0, 210 };
        Assert.Equal((264, 210), (paper.FitWidth, paper.FitHeight));
    }

    [Fact]
    public void DefaultScaleIsCommon() => Assert.Contains(PaperFit.DefaultScale, PaperFit.CommonScales);

    [Fact]
    public void CompanyNameIsFixedAndLarge()
    {
        var field = Std.DefaultPaper.Fields[TitleLines.Company];
        Assert.True(field.Fixed);
        Assert.Equal(2.5, field.Height);
        Assert.Equal("JOHO ARCHITECTURE", TitleLines.Normalize(field.Default));
    }

    [Fact]
    public void ContactDefaultsToThreeLines()
    {
        var field = Std.DefaultPaper.Fields[TitleLines.Contact];
        Assert.False(field.Fixed);
        Assert.Equal(new[] { "www.johoarchitecture.com", "joho@johoarchitecture.com", "02)6257-9101" }, field.DefaultLines);
        Assert.True(field.LineSpacing > field.Height);
    }

    [Fact]
    public void ContactFollowsFileThenMachineThenStandard()
    {
        var field = Std.DefaultPaper.Fields[TitleLines.Contact];
        var file = new[] { "서울시 ○○구", "02)000-0000" };
        var machine = new[] { "a", "b", "c", "d" };
        Assert.Equal(file, TitleLines.Resolve(file, machine, field));
        Assert.Equal(machine, TitleLines.Resolve(null, machine, field));
        Assert.Equal(field.DefaultLines, TitleLines.Resolve(null, null, field));
        // 기억한 값이 비어 있으면 기본값. 파일에 빈 목록을 적어 두었으면 그대로 비운다.
        Assert.Equal(field.DefaultLines, TitleLines.Resolve(null, Array.Empty<string>(), field));
        Assert.Empty(TitleLines.Resolve(Array.Empty<string>(), machine, field));
    }

    [Fact]
    public void ContactLinesAreCleaned()
    {
        Assert.Equal(new[] { "a", "b" }, TitleLines.Parse("  a \n\n b\r\n"));
        Assert.Equal(TitleLines.MaxLines, TitleLines.Parse("1\n2\n3\n4\n5\n6\n7").Length);
    }

    [Fact]
    public void ProjectInfoKeepsContact()
    {
        var info = new ProjectInfo { Project1 = "가", Contact = new() { "x", "y" } };
        var back = ProjectInfo.Parse(info.ToJson());
        Assert.Equal(new[] { "x", "y" }, back.Contact);
        Assert.Null(ProjectInfo.Parse(new ProjectInfo().ToJson()).Contact);
    }
}

public class SectionDefaultTests
{
    [Fact]
    public void 반대편_깊이를_적지_않은_단면은_1800()
    {
        Assert.Equal(1800, SectionDefaults.OppositeDepth);
        Assert.Equal(1800, new SectionData().OppositeDepth);
        Assert.False(new SectionData().Opposite);
        Assert.Equal(1800, SectionData.Parse("{\"id\":\"a\",\"name\":\"b\"}")!.OppositeDepth);
        Assert.Equal(1500, SectionData.Parse("{\"id\":\"a\",\"oppositeDepth\":1500}")!.OppositeDepth);
    }
}

public class PaperOverflowTests
{
    private static readonly PaperDef Paper = Standard.LoadBuiltIn().DefaultPaper;

    // 사용자가 겪은 경우: 1/20, 사각형 12.3×16.7m(도면 칸 7.04×5.58m보다 큼), 그려진 것은 가운데의 2.7m 상자.
    [Fact]
    public void LargeRectangleWithSmallContentFits()
    {
        double w = 12_252, h = 16_650;
        Assert.False(PaperFit.Fits(Paper, 20, w, h));
        var content = new[] { w / 2 - 1350, h / 2 - 1350, w / 2 + 1350, h / 2 + 1350 };
        Assert.Equal((0, 0), PaperFit.Overflow(Paper, 20, w, h, content));
        Assert.Equal(20, PaperFit.SuggestScaleForContent(Paper, w, h, content));
    }

    [Fact]
    public void ContentOutsideTheAreaIsReportedByAmount()
    {
        double w = 12_000, h = 6_000;
        // 도면 칸 7,040×5,580. 사각형의 중심은 내용 칸의 중심(도면 칸의 중심에서 오른쪽 13mm, 아래 13mm = 260)에 놓인다
        // → 가로 허용 범위 2,220~9,260, 세로 470~6,050
        var content = new[] { 2_000.0, 300, 9_600, 5_900 };
        var (x, y) = PaperFit.Overflow(Paper, 20, w, h, content);
        Assert.Equal(220 + 340, x, 6);
        Assert.Equal(170, y, 6);
        Assert.Equal(30, PaperFit.SuggestScaleForContent(Paper, w, h, content));
    }

    [Fact]
    public void NothingDrawnFits() => Assert.Equal((0, 0), PaperFit.Overflow(Paper, 20, 1e6, 1e6, null));

    [Fact]
    public void ContentInsideAFittingRectangleAlwaysFits()
    {
        var (w, h) = PaperFit.FitSize(Paper, 100);
        Assert.Equal((0, 0), PaperFit.Overflow(Paper, 100, w, h, new[] { 0, 0, w, h }));
    }

    [Fact]
    public void MovingTheDrawingOnThePaperIsCountedInTheFit()
    {
        // 내용 칸을 꽉 채운 도면. 오른쪽·아래 여백은 10mm, 왼쪽 띠는 46mm, 위쪽 띠는 36mm다.
        var (w, h) = PaperFit.FitSize(Paper, 100);
        var content = new[] { 0, 0, w, h };
        Assert.Equal((0, 0), PaperFit.Overflow(Paper, 100, w, h, content, offsetX: 10, offsetY: -10));
        Assert.Equal((0, 0), PaperFit.Overflow(Paper, 100, w, h, content, offsetX: -46, offsetY: 36));
        var (x, y) = PaperFit.Overflow(Paper, 100, w, h, content, offsetX: 15, offsetY: 40);
        Assert.Equal(500, x, 6);
        Assert.Equal(400, y, 6);
        // 옮긴 자리에서 들어가는 축척을 권한다.
        Assert.Equal(100, PaperFit.SuggestScaleForContent(Paper, w, h, content));
        Assert.Equal(150, PaperFit.SuggestScaleForContent(Paper, w, h, content, 15, 0));
    }

    [Fact]
    public void SheetOffsetIsOptionalAndKept()
    {
        var plain = SectionData.Parse(new SectionData { Name = "평면도" }.ToJson())!;
        Assert.Null(plain.SheetOffset);
        // 계산한 값은 파일에 적지 않는다.
        Assert.DoesNotContain("offset", new SectionData { Name = "평면도", SheetOffset = new[] { 1.0, 2 } }.ToJson().Replace("sheetOffset", ""), StringComparison.OrdinalIgnoreCase);
        Assert.Equal((0, 0), (plain.OffsetX, plain.OffsetY));
        var moved = SectionData.Parse(new SectionData { Name = "배치도", SheetOffset = new[] { -40.0, 12.5 } }.ToJson())!;
        Assert.Equal((-40, 12.5), (moved.OffsetX, moved.OffsetY));
    }

    [Fact]
    public void NorthIsAProjectSettingAndDefaultsToModelY()
    {
        // 북쪽을 적지 않은 옛 파일은 +Y다.
        var old = ProjectInfo.Parse("""{"project1":"공사"}""");
        Assert.Equal(0, old.North);
        var (x0, y0) = old.NorthVector();
        Assert.Equal(0, x0, 9);
        Assert.Equal(1, y0, 9);
        // 90도면 +X가 북쪽이다(시계 방향).
        var east = ProjectInfo.Parse(new ProjectInfo { North = 90 }.ToJson());
        var (x1, y1) = east.NorthVector();
        Assert.Equal(1, x1, 9);
        Assert.Equal(0, y1, 9);
        var (x2, y2) = new ProjectInfo { North = 180 }.NorthVector();
        Assert.Equal(0, x2, 9);
        Assert.Equal(-1, y2, 9);
    }
}
