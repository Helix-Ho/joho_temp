# 대지 도구: 데이터

실제 주소의 필지와 규제를 읽는 부분. 코드는 `src/Joho.Core/Site/`(Rhino 없이 돈다)와 `src/Joho.Rhino/Site/SiteTools.cs`(MCP).
AHA 0.1.1(MIT)의 Topo·EumCrawl에서 옮겼다. 어느 파일이 어디서 왔고 무엇을 고쳤는지는 `DEV.md`의 '대지 도구의 코드'.
지금은 읽기만 한다. 지형을 계산하고 문서에 만드는 부분과 지도는 아직 없다.

## 어디서 무엇을 받는가

| 쓰임 | 끝점 | 받는 것 | 쓰는 곳 |
|---|---|---|---|
| 주소 찾기 | `api.vworld.kr/req/search` (`type=ADDRESS`, `category=ROAD`·`PARCEL`, `key={key}`) | 주소 후보, 좌표, PNU | `joho_site_search` |
| 필지 하나 | `api.vworld.kr/req/data` (`data=LP_PA_CBND_BUBUN`, `key={key}`) | 점 또는 PNU의 필지 도형, 주소, 지번 | `joho_site_parcel` |
| 범위 안의 필지 | `api.vworld.kr/ned/wfs/getCtnlgsSpceWFS` (`dt_d002`, `key={key}`) | 연속지적도 도형, PNU, 지번·지목 | 코드만(아직 쓰는 도구 없음) |
| 건물 | `api.vworld.kr/req/data` (`LT_C_SPBD`, `key={key}`) | 건물 도형, 관리번호, 층수, 이름, 도로명 | 코드만 |
| 건물의 지상·지하 | `api.vworld.kr/req/wfs` (`lt_c_spbd`, `key={key}`) | 도형 번호마다의 구분 | 코드만 |
| 지도 그림 | `api.vworld.kr/req/wmts/1.0.0/{key}/Base/{z}/{y}/{x}.png` | PNG | 코드만 |
| 지형 인증 | `map.vworld.kr/dtkmap/selectApiKeyJson.do` (`apiKey={key}`) | 지형 요청에 쓸 인증값 | 코드만 |
| 지형 높이 | `xdworld.vworld.kr/XDServer/3DData` (`Layer=dem`, `Level`·`IDX`·`IDY`, `Key={인증값}`) | 65×65 float32(16,900바이트)의 표고 | 코드만 |
| 토지이용계획 | `www.eum.go.kr/web/ar/lu/` 의 `luLandDet.jsp`, `luLandDetUseGYAjax.jsp`, `luLandDetUseCAjax.jsp`, `luLandDetUseKDAjax.jsp`(두 번) | 필지 정보, 건폐율·용적률, 층수·높이제한, 건축선, 대지 안의 공지(HTML) | `joho_site_regulation` |

- 요청은 이 컴퓨터에서 바로 간다. 쿠키와 자동 리다이렉트를 쓰지 않는다. 위의 두 곳(`*.vworld.kr`, `www.eum.go.kr`) 말고는 부르지 않는다.
- 토지이음에는 키가 필요 없다. VWorld의 키는 사용자마다 자기 것을 넣는다(`JohoSite` 패널, `JohoSiteKey` 명령. `DEV.md`의 'VWorld 키').
- 키가 든 주소(URL)와 키는 예외 글, 결과, 로그에 넣지 않는다. 시험(`SiteDataTests`)이 이것을 지킨다: 서버의 답이나 통신 예외가 키를 되풀이해도 나오지 않는다.

## 무엇을 돌려주는가

세 도구 모두 `status`가 있고, `ok`가 아니면 `notice`가 무엇이 없었는지 말한다. 잘못 준 인자(PNU의 자리수 등)만 도구 오류다.

| `status` | 뜻 |
|---|---|
| `ok` | 읽었다 |
| `partial` | 토지이음의 일부 구역을 읽지 못했거나 본문이 없다(`warnings`). 규제가 없다는 뜻이 아니다 |
| `not_found` | 서비스는 답했고, 그런 주소나 필지가 없다 |
| `no_key` | VWorld 키가 없다 |
| `failed` | 연결 실패, 거절된 키, 기대와 다른 응답 |

- **필지**: 경계는 WGS84 경도·위도, `polygons` → 고리(첫째가 바깥, 나머지는 구멍) → `[경도, 위도]`. `area_m2`는 이 경계로 계산한 값이다(`area_method`: `calculated_from_boundary`).
  필지의 중심을 원점으로 한 지역 근사 좌표로 잰다. 정식 측량 좌표계 변환이나 지적측량 성과가 아니다.
- **주소 찾기**: 도로명과 지번으로 각각 최대 100개를 받아 PNU가 같은 것은 하나로 합친다. 전국의 주소를 다 늘어놓는 것이 아니다.
- **지번 표기**(`jibun`)는 원문 그대로다. 주소나 지목을 PNU에서 짐작하지 않는다.

## 토지이용계획의 후보값

값은 후보이고 판정이 아니다. 모든 값에 `requires_confirmation`이 붙는다.

| 항목 | 읽는 법 |
|---|---|
| 지목·면적·지역·지구(`parcel`) | 필지 화면의 정해진 칸. 지역·지구는 국토계획법에 따른 것과 다른 법령에 따른 것을 원문으로 |
| 건폐율·용적률 | 조례 칸에 보인 백분율의 **최솟값**(`method`: `minimum_percentage`). 보인 값 모두는 `observed_percentages`. 특례, 용도지역이 겹치는 경우, 면적 가중평균을 판정하지 않으므로 실제 허용값과 다를 수 있다 |
| 최고높이·최고층수 | 이름이 붙은 칸에 분명한 한 값이 있을 때만 숫자. 아니면 `conditional` 또는 `unknown` |
| 이격(`setback_m`) | 숫자로 만들지 않는다. 건축선·대지 안의 공지의 원문을 `conditional`로 |

- `unknown`은 읽지 못했거나 분명한 수치가 없다는 뜻이다. 제한이 없다는 뜻이 아니다.
- `sections`는 다섯 구역의 표와 문단을 원문의 차례와 칸 그대로(합친 칸 포함) 옮긴 것이다. 수를 고르지 않는다. 브라우저가 나중에 계산하는 도식과 면적은 `not_computed`로 둔다.
- `sources`에 구역마다의 주소, 읽은 때(UTC), 법령 기준일이 있다.

## 주의와 이용 조건 (AHA 0.1.1의 문서가 적은 것)

- **지형 높이의 두 경로는 공개 3D 지도 SDK의 전달 방식을 재현한 실험 어댑터다.** 공식적으로 지원되는 독립 DEM 다운로드 API로 소개하지 않는다. 공식 지원, 수직 기준, Rhino 모델 가공·저장·제공의 이용 조건은 확인이 필요한 상태다.
  관련 자료: [공식 SDK](https://map.vworld.kr/js/ws3dmap/WS3DRelease3/VWViewerStartup.v30.min.js), [VWorld DEM API 안내 답변](https://www.vworld.kr/v4po_brdqna_s002.do?brdIde=33492&bodIde=53), [이용약관](https://www.vworld.kr/v4po_prcint_a001.do).
- 공급 표고의 수직 기준은 확인되지 않았으므로 정확한 해발고도로 단정하지 않는다. 데이터가 없는 타일이나 잘못된 격자는 실패이고, 다른 레벨로 조용히 바꾸지 않는다.
- 토지이음 읽기는 **실험 기능**이다. 토지이음의 공개 화면과 내부 HTML 형식에 의존한다. 공식 OpenAPI나 법규 판정기가 아니며, 전체 법령·별표를 해석하거나 전국 필지·규제 유형의 완전성을 검증한 상태는 아니다. 자료 출처는 국토교통부의 [토지이음](https://www.eum.go.kr/)이다.
- 연속지적도의 도로는 등록된 도로 부지이고 실제 차도·보도의 경계가 아니다. 건물 원천에는 실높이가 없다. 건물과 필지는 갱신 시점이 다르다.
- 필지·건물은 전체 건수가 맞아야 받은 것으로 본다. 잘린 응답을 완전한 결과로 쓰지 않는다.
- 표본의 성공이 전국 데이터의 완전성이나 모든 레벨의 가용성을 보장하지 않는다.

## 실제 호출에서 확인한 것

| 날짜 | 무엇을 | 결과 |
|---|---|---|
| 2026-12-28 새벽(02:37 KST까지) | 토지이음, 서울특별시청(PNU `1114010300100310000`)과 부산광역시청(PNU `2647010200110000000`)의 필지 화면을 원문으로 한 번씩, 그 뒤 서울특별시청을 `joho_site_regulation`으로 한 번 | **필지 정보를 받지 못했다.** 원문 둘은 HTTP 200, EUC-KR이고 한글은 깨지지 않았다. 그러나 필지 정보의 칸(`present_class`, `present_area`, `present_mark1`~`3`)과 소재지가 없는 빈 검색 화면이었고, 화면의 스크립트에 "해당 시ㆍ군ㆍ구와의 지적관련정보 전송이 원활하지 않습니다. 잠시 후에 다시 이용하여주십시요. (코드:-1)"이 들어 있었다. 서비스가 잠시 안 되는 것인지, 요청에 필요한 것이 바뀐 것인지는 가리지 못했다. 도구는 `failed`와 알림, 필지 화면의 주소를 돌려주었다. 규제 구역 네 쪽의 실제 응답은 보지 못했다 |
| — | VWorld | 키가 없어 아직 부르지 않았다(주소, 필지, 지형 타일 모두) |
