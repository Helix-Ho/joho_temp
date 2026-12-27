using System.Net.Http;
using System.Text.Json.Nodes;

namespace Joho.Site;

/// <summary>읽은 결과의 상태. 앞의 둘은 값이 있고(Partial은 일부만), 나머지는 Notice가 무엇이 없었는지 말한다.</summary>
public enum SiteStatus { Ok, Partial, NotFound, NoKey, Failed }

public sealed record SiteAnswer<T>(SiteStatus Status, T? Value, string? Notice = null) where T : class;

/// <summary>토지이음에서 한 번 읽은 것: 후보값(Lookup)과 구역별 원문(Evidence). 모양은 EumClient가 정한다.</summary>
public sealed record SiteRegulation(JsonObject Lookup, JsonObject Evidence);

/// <summary>
/// 대지 도구가 바깥에서 읽는 것: 주소, 필지, 토지이용계획. 패널과 MCP가 함께 쓴다.
/// 키가 없거나 찾지 못했거나 연결이 안 되면 예외가 아니라 상태와 알림으로 돌려준다.
/// 예외는 둘뿐이다: 잘못 준 인자(ArgumentException)와 부른 쪽의 취소.
/// </summary>
public sealed class SiteData(Func<string?> readKey, Func<HttpMessageHandler>? transport = null)
{
    public const string NoKeyNotice = "VWorld 키가 없습니다. Rhino에서 JohoSiteKey 명령(또는 JohoSite 패널)으로 본인의 VWorld 인증키를 넣으세요.";

    public Task<SiteAnswer<IReadOnlyList<AddressCandidate>>> SearchAsync(string query, CancellationToken cancel = default)
    {
        if (string.IsNullOrWhiteSpace(query)) throw new ArgumentException("찾을 주소를 입력하세요.");
        return VWorldAsync<IReadOnlyList<AddressCandidate>>(async client =>
        {
            var found = await client.SearchAsync(query, cancel).ConfigureAwait(false);
            return found.Count > 0
                ? new(SiteStatus.Ok, found)
                : new(SiteStatus.NotFound, found, $"VWorld에 '{query.Trim()}'에 맞는 주소가 없습니다. 지번 주소나 도로명 주소로 다시 찾으세요.");
        }, cancel);
    }

    public Task<SiteAnswer<GeoFeature>> ParcelAsync(string pnu, CancellationToken cancel = default)
    {
        if (pnu.Length != 19 || pnu.Any(c => c is < '0' or > '9')) throw new ArgumentException("PNU는 19자리 숫자여야 합니다.");
        return ParcelAsync(client => client.ParcelByPnuAsync(pnu, cancel), $"VWorld의 연속지적도에 PNU {pnu}인 필지가 없습니다.", cancel);
    }

    public Task<SiteAnswer<GeoFeature>> ParcelAtAsync(double longitude, double latitude, CancellationToken cancel = default)
    {
        var point = new GeoPoint(longitude, latitude);
        Geo.Validate(point);
        return ParcelAsync(client => client.ParcelAtAsync(point, cancel), $"VWorld의 연속지적도에 경도 {longitude}, 위도 {latitude}를 품는 필지가 없습니다.", cancel);
    }

    /// <summary>토지이음의 다섯 쪽을 읽는다. 키는 쓰지 않는다.</summary>
    public Task<SiteAnswer<SiteRegulation>> RegulationAsync(string pnu, CancellationToken cancel = default)
    {
        if (!EumParser.IsPnu(pnu)) throw new ArgumentException("PNU는 일반/산 구분(11번째 자리의 1·2)을 포함한 19자리 숫자여야 합니다.");
        return GuardAsync<SiteRegulation>(async () =>
        {
            using var client = transport is null ? new EumClient() : new EumClient(transport());
            var (lookup, evidence) = await client.ReadAllAsync(pnu, cancel).ConfigureAwait(false);
            var complete = evidence["status"]!.GetValue<string>() == "ok";
            return new(complete ? SiteStatus.Ok : SiteStatus.Partial, new(lookup, evidence),
                complete ? null : "토지이음의 일부 구역을 읽지 못했거나 본문이 없습니다(warnings). 규제가 없다는 뜻이 아닙니다.");
        }, "토지이음", null, cancel);
    }

    /// <summary>배경 지도의 조각 하나(PNG). 키가 든 주소는 여기서만 만들어진다. 디스크에 남기지 않는다.</summary>
    public Task<SiteAnswer<byte[]>> TileAsync(int z, int x, int y, CancellationToken cancel = default) =>
        VWorldAsync<byte[]>(async client => new(SiteStatus.Ok, await client.TileAsync(z, x, y, cancel).ConfigureAwait(false)), cancel);

    /// <summary>
    /// 이 키로 필지 하나(서울특별시청)를 읽어 본다. 성공하면 true. 저장된 키를 쓰지 않고, 모든 서비스와 지역에서 쓸 수 있다는 뜻은 아니다.
    /// 원본(AHA의 Setting)이 검증에 쓴 것과 같은 요청이다.
    /// </summary>
    public static async Task<bool> CheckKeyAsync(string key, CancellationToken cancel = default, Func<HttpMessageHandler>? transport = null) =>
        (await new SiteData(() => key, transport).ParcelAsync("1114010300100310000", cancel).ConfigureAwait(false)).Status == SiteStatus.Ok;

    private Task<SiteAnswer<GeoFeature>> ParcelAsync(Func<VWorldClient, Task<GeoFeature>> read, string missing, CancellationToken cancel) =>
        VWorldAsync<GeoFeature>(async client =>
        {
            try { return new(SiteStatus.Ok, await read(client).ConfigureAwait(false)); }
            catch (ParcelNotFoundException) { return new(SiteStatus.NotFound, null, missing); }
        }, cancel);

    private Task<SiteAnswer<T>> VWorldAsync<T>(Func<VWorldClient, Task<SiteAnswer<T>>> read, CancellationToken cancel) where T : class
    {
        var key = readKey();
        if (string.IsNullOrWhiteSpace(key)) return Task.FromResult(new SiteAnswer<T>(SiteStatus.NoKey, null, NoKeyNotice));
        return GuardAsync(async () =>
        {
            using var client = transport is null ? new VWorldClient(key) : new VWorldClient(key, transport());
            return await read(client).ConfigureAwait(false);
        }, "VWorld", key.Trim(), cancel);
    }

    private static async Task<SiteAnswer<T>> GuardAsync<T>(Func<Task<SiteAnswer<T>>> read, string service, string? key, CancellationToken cancel) where T : class
    {
        try { return await read().ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
        catch (Exception error) { return new(SiteStatus.Failed, null, Explain(error, service, key)); }
    }

    /// <summary>사람에게 보일 실패의 글. 데이터 코드가 직접 쓴 글만 그대로 쓴다: 다른 예외의 글에는 주소(URL)와 키가 들어 있을 수 있다.</summary>
    internal static string Explain(Exception error, string service, string? key)
    {
        var text = error switch
        {
            HttpRequestException { StatusCode: { } code } => $"{service}이(가) HTTP {(int)code}로 답했습니다. 잠시 뒤에 다시 하세요.",
            HttpRequestException => $"{service}에 연결하지 못했거나 응답이 끝나지 않았습니다. 인터넷 연결을 확인하고 다시 하세요.",
            System.Text.RegularExpressions.RegexMatchTimeoutException => $"{service}의 응답을 제한 시간 안에 읽지 못했습니다.",
            InvalidOperationException or InvalidDataException or IOException or TimeoutException => error.Message,
            _ => $"{service}의 응답을 읽지 못했습니다({error.GetType().Name}).",
        };
        return key is null ? text : text.Replace(key, "(키)").Replace(Uri.EscapeDataString(key), "(키)");
    }
}
