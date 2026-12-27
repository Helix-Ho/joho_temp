using Joho.Site;
using Xunit;
using static Joho.Tests.SiteChecks;

namespace Joho.Tests;

/// <summary>키 구역의 상태와 저장소 접근(AHA 0.1.1의 setting/checks에서 키에 관한 것). 진짜 저장소는 쓰지 않는다.</summary>
public class VWorldKeyStateTests
{
    private static readonly KeyControlState Off = new(false, true, false, false, false, false);

    [Fact]
    public void 단추는_키가_있는지와_하는_중인지로_켜진다()
    {
        Assert.Equal(new KeyControlState(true, false, true, false, false, false), KeyControlState.From(known: true, stored: false, busy: false, hasInput: false));
        Assert.Equal(new KeyControlState(true, false, true, false, true, true), KeyControlState.From(true, false, false, true));
        // 저장된 키는 읽기만 되고, 지운 뒤에만 새로 넣는다.
        Assert.Equal(new KeyControlState(true, true, false, true, true, true), KeyControlState.From(true, true, false, true));
        Assert.Equal(Off, KeyControlState.From(false, true, false, true));
        Assert.Equal(Off, KeyControlState.From(true, true, true, true));
        Assert.Equal(Off, KeyControlState.From(true, false, true, true));
    }

    [Fact]
    public void 검증_결과는_검증한_그_키에만_붙는다()
    {
        var state = new VWorldKeyStateTracker();
        var events = 0;
        state.Changed += () => events++;
        Check(state.State == VWorldKeyStatus.Unknown, "읽기 전에는 모른다");
        state.Observe(false);
        Check(state.State == VWorldKeyStatus.Missing && events == 1, "없음을 알린다");
        state.Saved();
        var revision = state.Revision;
        Check(state.State == VWorldKeyStatus.Registered, "저장하면 새로 검증해야 한다");
        Check(state.ReportValidation(revision, true) && state.State == VWorldKeyStatus.Validated, "검증 성공");
        state.Observe(true);
        Check(state.State == VWorldKeyStatus.Validated && state.Revision == revision, "다시 읽어도 검증 결과는 남는다");
        Check(state.ReportValidation(revision, false) && state.State == VWorldKeyStatus.ValidationFailed, "검증 실패");
        state.Deleted();
        Check(state.State == VWorldKeyStatus.Missing && !state.ReportValidation(revision, true), "지운 키의 늦은 검증은 버린다");
        state.Saved();
        var previous = state.Revision;
        state.Saved();
        Check(!state.ReportValidation(previous, true) && state.State == VWorldKeyStatus.Registered, "바꾼 키에 앞 키의 검증이 붙지 않는다");
        var fresh = new VWorldKeyStateTracker();
        Check(!fresh.ReportValidation(fresh.Revision, true) && fresh.State == VWorldKeyStatus.Unknown, "저장하지 않은 키의 검증은 상태를 바꾸지 않는다");
        state.Changed += () => throw new InvalidOperationException("화면 쪽 오류");
        state.Deleted();
        Check(state.State == VWorldKeyStatus.Missing, "보는 쪽의 오류가 지우기를 실패로 만들지 않는다");
    }

    [Fact]
    public void 저장소의_일이_실패하면_상태가_바뀌지_않는다()
    {
        string? stored = null;
        string? failing = null;
        void Fail(string operation) { if (failing == operation) throw new IOException("시험"); }
        var access = new KeyAccess(() => { Fail("read"); return stored; }, value => { Fail("write"); stored = value; }, () => { Fail("delete"); stored = null; });
        Assert.Equal("", access.Read());
        Assert.Equal(VWorldKeyStatus.Missing, access.State);
        Assert.Throws<ArgumentException>(() => access.Save("  "));
        access.Save("  TEST-0000  ");
        Assert.Equal("TEST-0000", stored);
        Assert.True(access.Contains());
        var revision = access.Revision;
        foreach (var (operation, action) in new (string, Action)[] { ("read", () => access.Read()), ("write", () => access.Save("다른 값")), ("delete", access.Delete) })
        {
            failing = operation;
            Assert.Throws<IOException>(action);
            Assert.Equal((revision, "TEST-0000"), (access.Revision, stored));
        }
        failing = null;
        access.Delete();
        Assert.False(access.Contains());
        Assert.Equal(VWorldKeyStatus.Missing, access.State);
    }

    [Fact]
    public async Task 검증은_받은_키로_필지_하나를_읽어_본다()
    {
        var asked = new List<string>();
        FakeHandler Answer(string body) => new(uri => { asked.Add(Query(uri)["key"]); return Json(body); });
        Assert.False(await SiteData.CheckKeyAsync("TEST-0000", default, () => Answer("{\"response\":{\"status\":\"ERROR\",\"error\":{\"code\":\"INVALID_KEY\",\"text\":\"x\"}}}")));
        Assert.False(await SiteData.CheckKeyAsync("TEST-0000", default, () => new FakeHandler(_ => throw new HttpRequestException("끊김"))));
        Assert.Equal(new[] { "TEST-0000" }, asked);
    }
}
