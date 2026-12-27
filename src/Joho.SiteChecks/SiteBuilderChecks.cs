using System.Text.Json.Nodes;
using Joho.Data;
using Joho.Mcp;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace Joho.Site.Checks;

/// <summary>
/// 연산 → 생성의 서비스(SiteBuilder). 꾸민 자료로 창 없는 문서에서 돈다: 네트워크도 키도 쓰지 않는다.
/// 원본의 service 시험(TopoServiceChecks, TerrainCoverageServiceChecks, XYServiceChecks)에 해당하는 것과 JOHO의 기록·위치·되돌리기.
/// </summary>
internal static class SiteBuilderChecks
{
    internal const string A = "9900000000100010000", B = "9900000000100020000", Absent = "9900000000100990000";
    internal static readonly GeoPoint Centre = new(127, 37.5);

    internal sealed class Source(double shift = 0) : ISiteSource
    {
        public bool NoTerrain, NoBuildings, NoParcels;
        public Func<Task>? BeforeParcels;
        public bool Disposed { get; private set; }
        public int Requests;
        public List<GeoBounds> BuildingBounds { get; } = new();
        public List<GeoBounds> ParcelBounds { get; } = new();
        public List<GeoBounds> TerrainBounds { get; } = new();
        private readonly LocalProjection projection = new(new(Centre.Lon + shift, Centre.Lat));

        private GeoFeature Box(string id, string pnu, string label, double x0, double y0, double x1, double y1, double? floors = null, int category = 8) => new()
        {
            Id = id, Pnu = pnu, ParcelLabel = label, Address = label.Length == 0 ? "" : "가상시 예시구 예시동 " + label, LandCategoryCode = category, Floors = floors, SourceLayer = "시험",
            BuildingDetails = floors is null ? null : new("가상빌딩", "A동", "", "", "", "", "", ""),
            Polygons = new() { new() { new() { projection.ToGeo(x0, y0), projection.ToGeo(x1, y0), projection.ToGeo(x1, y1), projection.ToGeo(x0, y1), projection.ToGeo(x0, y0) } } },
        };

        private GeoFeature First => Box("a", A, "31대", -10, -10, 0, 10);
        private GeoFeature Second => Box("b", B, "32대", 0, -10, 10, 10);

        public Task<GeoFeature> ParcelByPnuAsync(string pnu, CancellationToken cancel)
        {
            Requests++;
            return pnu == A ? Task.FromResult(First) : pnu == B ? Task.FromResult(Second) : Task.FromException<GeoFeature>(new ParcelNotFoundException("없음"));
        }

        public async Task<List<GeoFeature>> ParcelsAsync(GeoBounds bounds, CancellationToken cancel)
        {
            ParcelBounds.Add(bounds);
            if (BeforeParcels is { } wait) await wait().WaitAsync(cancel);
            if (NoParcels) throw new IOException("필지 끊김");
            return new() { First, Second, Box("road", "9900000000100030000", "33도", -200, 14, 200, 22, category: ParcelLandCategory.Road) };
        }

        public Task<List<GeoFeature>> BuildingsAsync(GeoBounds bounds, CancellationToken cancel)
        {
            BuildingBounds.Add(bounds);
            if (NoBuildings) throw new IOException("건물 끊김");
            return Task.FromResult(new List<GeoFeature> { Box("near", "", "", 12, -8, 18, 2, 3), Box("far", "", "", 60, 40, 120, 60, 5) });
        }

        public Task<TerrainGrid> TerrainAsync(GeoBounds bounds, int level, CancellationToken cancel, IProgress<string>? progress)
        {
            TerrainBounds.Add(bounds);
            if (NoTerrain) throw new InvalidDataException("타일 없음");
            var plan = TerrainClient.Plan(bounds, level);
            return Task.FromResult(new TerrainGrid(from y in Enumerable.Range(plan.MinY, plan.MaxY - plan.MinY + 1)
                from x in Enumerable.Range(plan.MinX, plan.MaxX - plan.MinX + 1)
                // 타일마다 자리로 정한 기울기. 이웃 타일의 경계 높이가 같다.
                select new TerrainTile(level, x, y, Enumerable.Range(0, TerrainTile.ValueCount)
                    .Select(i => (float)(20 + 0.01 * (((x - plan.MinX) * 64 + i % 65) + ((y - plan.MinY) * 64 + 64 - i / 65)))).ToArray())));
        }

        public string Explain(Exception error) => error.Message;
        public void Dispose() => Disposed = true;
    }

    internal static async Task<Dictionary<string, object?>> RunAsync()
    {
        var checks = new Dictionary<string, object?>();
        void Check(string name, bool pass) => checks[name] = pass;
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var ct = limit.Token;
        var docs = new List<RhinoDoc>();
        Task<T> Ui<T>(Func<T> action) => RhinoDispatch.InvokeAsync(action);
        async Task<RhinoDoc> Doc(UnitSystem units = UnitSystem.Meters) => await Ui(() =>
        {
            var doc = RhinoDoc.CreateHeadless(null);
            doc.ModelUnitSystem = units; doc.ModelAbsoluteTolerance = units == UnitSystem.Meters ? .001 : 1; doc.UndoRecordingEnabled = true;
            docs.Add(doc);
            return doc;
        });
        async Task<(SiteAnswer<SitePlan> Plan, Source Source)> Compute(RhinoDoc doc, SiteRequest request, Source? source = null, IProgress<string>? progress = null, CancellationToken? cancel = null)
        {
            source ??= new Source();
            var context = await Ui(() => ModelContext.Capture(doc));
            return (await new SiteBuilder(() => "꾸민 값", _ => source).ComputeAsync(context, request, progress, cancel ?? ct), source);
        }
        static int Live(RhinoDoc doc) => ModelGeometryChecks.AllObjects(doc).Count();
        static int Layers(RhinoDoc doc) => doc.Layers.Count(l => !l.IsDeleted);
        try
        {
            var one = new SiteRequest(new[] { A, B }) { WidthMetres = 200, DepthMetres = 160 };
            var none = await new SiteBuilder(() => null, _ => throw new InvalidOperationException()).ComputeAsync(await Ui(() => ModelContext.Capture(docs.Count > 0 ? docs[0] : RhinoDoc.ActiveDoc)), one, null, ct);
            Check("키가_없으면_아무것도_부르지_않는다", none is { Status: SiteStatus.NoKey, Value: null });

            foreach (var units in new[] { UnitSystem.Meters, UnitSystem.Millimeters })
            {
                var doc = await Doc(units);
                double scale = units == UnitSystem.Meters ? 1 : 1000;
                var (marker, layersBefore) = await Ui(() => (doc.Objects.AddPoint(1, 2, 3), Layers(doc)));
                var offUi = true; var stages = new List<string>();
                var (answer, source) = await Compute(doc, one, progress: new Inline(s => { offUi &= RhinoApp.InvokeRequired; lock (stages) stages.Add(s); }));
                var plan = answer.Value!;
                Check(units + "_연산은_UI_스레드_밖에서_돌고_문서를_건드리지_않는다", answer.Status == SiteStatus.Ok && offUi && stages.Count > 3
                    && await Ui(() => Live(doc) == 1 && Layers(doc) == layersBefore));
                Check(units + "_건물은_범위에서_한_번_필지와_지형은_건물까지_덮는_범위에서_한_번", source is { Disposed: true, BuildingBounds.Count: 1, ParcelBounds.Count: 1, TerrainBounds.Count: 1 }
                    && source.BuildingBounds[0] == plan.Input.Bounds && source.ParcelBounds[0] == source.TerrainBounds[0] && source.TerrainBounds[0].East > plan.Input.Bounds.East);
                var created = (await Ui(() => SiteBuilder.Create(doc, plan))).Value!;
                var record = await Ui(() => JohoDoc.GetSites(doc));
                Check(units + "_만든_것의_수와_레이어", created.ObjectIds.Count == plan.ObjectCount && created.LayerCounts.Values.Sum() == plan.ObjectCount && created.Layer == "대지 31 외 1필지"
                    && await Ui(() => Live(doc) == plan.ObjectCount + 1 && doc.Layers.FindId(created.LayerId)?.Name == created.Layer));
                Check(units + "_개체와_레이어에_사용자_문자열이_없다", await Ui(() => ModelGeometryChecks.AllObjects(doc).All(o => Parts.Clean(o.Attributes) && o.Geometry.UserStringCount == 0)
                    && doc.Layers.Where(l => !l.IsDeleted).All(l => l.UserStringCount == 0)));
                Check(units + "_이름은_지번과_건물_이름", await Ui(() => created.Parts.All(p => p.Value.Role switch
                {
                    "TargetBoundary" => doc.Objects.FindId(p.Key).Name == "31대, 32대", "Building" => doc.Objects.FindId(p.Key).Name == "가상빌딩 A동",
                    "RoadBoundary" => doc.Objects.FindId(p.Key).Name == "33도", _ => true,
                })));
                Check(units + "_붙은_필지는_한_대지이고_면적이_맞다", plan.Input.Selection.Components.Count == 1 && Math.Abs(plan.SiteArea - 400) < 0.01);
                Check(units + "_표고_범위와_모델_상자", plan.SiteElevation() is { } z && z.Minimum >= 20 && z.Maximum > z.Minimum && z.Maximum < 23
                    && Math.Abs(plan.ModelBounds.Max.X - 120 * scale) < 1 * scale);
                Check(units + "_기록", record.Count == 1 && SiteRecords.Text(record[0], "id") == created.RecordId && SiteRecords.Text(record[0], "layer") == created.Layer
                    && record[0]["parcels"]!.AsArray().Select(p => (string)p!["pnu"]!).SequenceEqual(new[] { A, B }) && SiteRecords.Origin(record[0]) is { } origin
                    && Math.Abs(origin.Lat - Centre.Lat) < 1e-8 && Math.Abs(origin.Lon - Centre.Lon) < 1e-8);
                Check(units + "_문서의_위치", created.LocationWritten && await Ui(() => DocLocation.Read(doc) is ({ } anchor, { } sun) && anchor == sun
                    && Math.Abs(anchor.Latitude - Centre.Lat) < 1e-6 && Math.Abs(anchor.Longitude - Centre.Lon) < 1e-6 && anchor.North == 0 && doc.RenderSettings.Sun.TimeZone == 9));
                Check(units + "_같은_계산을_다시_만들지_않는다", (await Ui(() => SiteBuilder.Create(doc, plan))).Value == created && await Ui(() => Live(doc) == plan.ObjectCount + 1));
                var undone = await Ui(() =>
                {
                    var undo = doc.Undo(); TopoWorkflowChecks.EndHostRecord(doc);
                    var objects = Live(doc) == 1 && doc.Objects.FindId(marker) is { IsDeleted: false } && Layers(doc) == layersBefore;
                    var data = JohoDoc.GetSites(doc).Count == 0; var place = DocLocation.Read(doc).Location is null;
                    var redo = doc.Redo(); TopoWorkflowChecks.EndHostRecord(doc);
                    var back = Live(doc) == plan.ObjectCount + 1 && JohoDoc.GetSites(doc).Count == 1 && DocLocation.Read(doc).Location is not null;
                    return (undo, objects, data, place, redo, back);
                });
                Check(units + "_되돌리기_한_번에_개체와_레이어가_사라진다", undone.undo && undone.objects);
                Check(units + "_되돌리기_한_번에_기록이_사라진다", undone.data);
                Check(units + "_되돌리기_한_번에_위치가_돌아간다", undone.place);
                Check(units + "_다시_실행", undone.redo && undone.back);

                var again = (await Compute(doc, one)).Plan.Value!;
                var second = (await Ui(() => SiteBuilder.Create(doc, again))).Value!;
                Check(units + "_같은_입력은_같은_결과이고_이름에_번호가_붙는다", second.Layer == created.Layer + " (2)" && !second.LocationWritten
                    && second.LayerCounts.SequenceEqual(created.LayerCounts) && again.ModelBounds.Min == plan.ModelBounds.Min && again.ModelBounds.Max == plan.ModelBounds.Max
                    && second.Warnings.SequenceEqual(created.Warnings));

                var far = (await Compute(doc, one, new Source(0.01))).Plan.Value!;
                var third = (await Ui(() => SiteBuilder.Create(doc, far))).Value!;
                Check(units + "_이미_있는_위치는_덮어쓰지_않고_알린다", !third.LocationWritten && third.Warnings.Any(w => w.Contains("이미 다른 위치")) && third.Warnings.Any(w => w.Contains("원점이 다른 대지"))
                    && await Ui(() => Math.Abs(DocLocation.Read(doc).Location!.Longitude - Centre.Lon) < 1e-6));
                Check(units + "_기록_읽기", await Ui(() =>
                {
                    var sites = SiteBuildResults.Read(doc)["sites"]!.AsArray();
                    doc.Layers.Delete(doc.Layers.FindId(second.LayerId).Index, true);
                    var after = SiteBuildResults.Read(doc)["sites"]!.AsArray();
                    return sites.Count == 3 && sites.All(s => (bool)s!["layer_exists"]! && s["layer_id"] is null) && (int)sites[0]!["objects"]!["total"]! == plan.ObjectCount
                        && after.Count == 3 && (!(bool)after[1]!["layer_exists"]! || (int)after[1]!["objects"]!["total"]! == plan.ObjectCount);
                }));
                foreach (var p in new[] { plan, again, far }) p.Dispose();
            }

            var spare = await Doc();
            var missing = (await Compute(spare, new SiteRequest(new[] { A, Absent }))).Plan;
            Check("없는_필지가_있으면_만들지_않는다", missing is { Status: SiteStatus.NotFound, Value: null } && missing.Notice!.Contains(Absent));
            var flat = await Compute(spare, one with { XYOnly = true });
            Check("원본_선만", flat.Plan is { Status: SiteStatus.Ok, Value.Details: null } && flat.Source.TerrainBounds.Count == 0 && flat.Plan.Value!.SiteElevation() is null
                && (await Ui(() => SiteBuilder.Create(spare, flat.Plan.Value!))).Value!.LayerCounts.Keys.All(k => k.StartsWith("XY 원본::")));
            var noTerrain = (await Compute(spare, one, new Source { NoTerrain = true })).Plan;
            var lines = (await Ui(() => SiteBuilder.Create(spare, noTerrain.Value!))).Value!;
            Check("지형이_없으면_선만_만들고_알린다", noTerrain.Status == SiteStatus.Partial && lines.Warnings.Any(w => w.Contains("타일 없음")) && lines.LayerCounts.Keys.All(k => k.StartsWith("XY 원본::")));
            var bare = (await Compute(spare, one, new Source { NoBuildings = true, NoParcels = true })).Plan;
            var ground = (await Ui(() => SiteBuilder.Create(spare, bare.Value!))).Value!;
            Check("건물과_필지가_없어도_지형은_만든다", bare.Status == SiteStatus.Partial && bare.Value!.Input.Missing.Count == 2 && ground.LayerCounts.Keys.Any(k => k.EndsWith("::지형")) && !ground.LayerCounts.Keys.Any(k => k.Contains("도로")));

            using (var cancel = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var waiting = new Source { BeforeParcels = () => { cancel.CancelAfter(50); return hold.Task; } };
                var stopped = false;
                try { await Compute(spare, one, waiting, cancel: cancel.Token); } catch (OperationCanceledException) { stopped = true; }
                Check("읽는_동안_취소", stopped && waiting.Disposed);
            }
            using (var cancel = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                var stopped = false; var before = await Ui(() => Live(spare));
                try { await Compute(spare, one, progress: new Inline(s => { if (s.StartsWith("Rhino 형상")) cancel.Cancel(); }), cancel: cancel.Token); }
                catch (OperationCanceledException) { stopped = true; }
                Check("계산하는_동안_취소", stopped && await Ui(() => Live(spare) == before));
            }

            var changed = (await Compute(spare, one)).Plan.Value!;
            var refused = await Ui(() =>
            {
                spare.ModelAbsoluteTolerance = .01;
                var layers = Layers(spare);
                var answer = SiteBuilder.Create(spare, changed);
                return answer.Status == SiteStatus.Failed && answer.Value is null && Layers(spare) == layers;
            });
            Check("단위나_허용오차가_바뀌면_만들지_않는다", refused);
            foreach (var plan in new[] { flat.Plan.Value!, noTerrain.Value!, bare.Value!, changed }) plan.Dispose();
        }
        finally { await Ui(() => { foreach (var doc in docs) doc.Dispose(); return true; }); }
        checks["geometry_checks_passed"] = checks.Values.All(v => v is true);
        return checks;
    }

    private sealed class Inline(Action<string> report) : IProgress<string> { public void Report(string value) => report(value); }
}
