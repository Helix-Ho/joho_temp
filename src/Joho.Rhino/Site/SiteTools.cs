using System.Text.Json.Nodes;
using Joho.Mcp;
using Rhino;
using static Joho.Mcp.McpTool;

namespace Joho.Site;

/// <summary>대지 도구의 MCP 도구. 읽는 일은 SiteData가, 만드는 일은 SiteBuilder가 하고(패널과 같은 코드), 여기서는 인자와 결과만 다룬다.</summary>
internal static class SiteTools
{
    /// <summary>패널과 MCP가 함께 쓰는 하나. 키는 부를 때마다 다시 읽는다.</summary>
    public static readonly SiteData Data = new(VWorldKey.Read);

    /// <summary>대지를 계산하고 만드는 일. 패널도 이것을 쓴다.</summary>
    public static readonly SiteBuilder Builder = new(VWorldKey.Read);

    private const string Instructions =
        "SITE tool: reads public Korean land data for a real address and builds the surroundings in the document: terrain, roads, neighbouring buildings, parcel boundaries. " +
        "Address → PNU (19-digit parcel code) with joho_site_search, the parcel's boundary with joho_site_parcel, land-use designations and candidate limits with joho_site_regulation. " +
        "joho_site_create builds the site for one or more PNUs on its own layers '대지 <지번>::…'; the parcels' centre becomes the model origin, +Y is north, Z is the source elevation. " +
        "It also writes the document's location if none is set. joho_site_read lists the sites already in the document. " +
        "Search, parcel and create need the user's own VWorld key, which only the user can enter (JohoSiteKey command). " +
        "Regulation values are candidates scraped from 토지이음, not legal determinations: keep 'requires_confirmation', cite the url and never state them as confirmed limits. " +
        "Every result has 'status'; when it is not ok, 'notice' says what was missing. Method: joho_guide topic=site.";

    private const string StatusNote = "status: ok | not_found | no_key (the user must enter a VWorld key) | failed (network, refused key or changed response; see notice). ";

    public static void Register()
    {
        McpHost.Registry.Add(new ToolSet("site", "대지", Instructions));

        McpHost.AddAsync("joho_site_search",
            "Find a Korean site by parcel (지번) or road (도로명) address with VWorld. Returns candidates {pnu, parcel_address, road_address, building, longitude, latitude} in WGS84 degrees; " +
            "an address part VWorld did not give is null. One candidate per parcel, from at most 100 road and 100 parcel matches: narrow the query if the site is not among them. " +
            "If several candidates could be meant, ask the user instead of choosing. " + StatusNote,
            new() { ["query"] = Prop("string", "Address text, parcel or road style.") }, ["query"], readOnly: true,
            async (args, cancel) =>
            {
                var query = args.NeedStr("query");
                return SiteResults.Search(query, await Data.SearchAsync(query, cancel));
            }, openWorld: true);

        McpHost.AddAsync("joho_site_parcel",
            "Read one parcel of the continuous cadastral map (연속지적도, VWorld) by PNU or by a point inside it: {pnu, address, jibun, area_m2, polygons}. " +
            "jibun is the map's own label (lot number + land-category letter). polygons is polygon → ring → [longitude, latitude] in WGS84 degrees; the first ring of a polygon is its exterior, the others are holes; rings are closed. " +
            "area_m2 is calculated from this boundary, so it is not the registered area (joho_site_regulation gives that one). Not a survey result. Creates nothing in Rhino. " + StatusNote,
            new()
            {
                ["pnu"] = Prop("string", "19-digit parcel code from joho_site_search. If given, the point is ignored."),
                ["longitude"] = Prop("number", "WGS84 longitude of a point inside the parcel (with latitude, instead of pnu)."),
                ["latitude"] = Prop("number", "WGS84 latitude of that point."),
            }, [], readOnly: true,
            async (args, cancel) =>
            {
                if (args.Str("pnu") is { } pnu) return SiteResults.Parcel(await Data.ParcelAsync(pnu.Trim(), cancel));
                if (args.Num("longitude") is not { } longitude || args.Num("latitude") is not { } latitude)
                    throw new ArgumentException("pnu를 주거나, longitude와 latitude를 함께 주세요.");
                return SiteResults.Parcel(await Data.ParcelAtAsync(longitude, latitude, cancel));
            }, openWorld: true);

        McpHost.AddAsync("joho_site_regulation",
            "Read the land-use plan (토지이용계획) of one parcel from the public pages of 토지이음 (eum.go.kr, not an official API; no key needed). " +
            "parcel: land_category, area_m2 (registered), land_use_zones. candidates: bcr_percent, far_percent, max_height_m, max_floors, setback_m, each {status: candidate | unknown | conditional, value (only for candidate), text, source_text, requires_confirmation}. " +
            "BCR/FAR (건폐율/용적률) candidates are the SMALLEST percentage seen in the ordinance cells (method minimum_percentage, all of them in observed_percentages): conditions, exceptions and overlapping zones are not judged. " +
            "unknown and conditional never mean 'no limit'. sections: the five source sections (parcel, bcr_far, height_floors, building_line, open_space) as tables and paragraphs in their own words, to read the conditions. " +
            "sources: page urls, when they were read, the legal reference date. Give the user 'url', the parcel's page, to check. " +
            "status: ok | partial (some sections missing, see warnings) | failed (see notice).",
            new() { ["pnu"] = Prop("string", "19-digit parcel code, e.g. from joho_site_search.") }, ["pnu"], readOnly: true,
            async (args, cancel) =>
            {
                var pnu = args.NeedStr("pnu").Trim();
                return SiteResults.Regulation(pnu, await Data.RegulationAsync(pnu, cancel));
            }, openWorld: true);

        McpHost.AddAsync("joho_site_create",
            "Build the real site of one or more parcels in the Rhino document from VWorld data: terrain, roads (cadastral road parcels), neighbouring buildings as solids, the site boundary and the source parcel lines. " +
            "Touching parcels become one site. Everything goes on new layers under '대지 <지번>' (numbered if the name exists); objects get a name (jibun, building name) and no other data. " +
            "The centre of the parcels is the model origin, +Y north, Z the source elevation (not lowered to 0), in document units. Existing objects are not touched. One undo removes it all. " +
            "The document's location (anchor point and sun, UTC+9) is written only if none is set (location_written). " +
            "Returns layer, objects {total, by_layer}, origin, parcels and site_area_m2 (calculated from the boundary), site_elevation_m [min, max] of the ground inside the parcels, model_bounds in document units, buildings (how each height was decided), options, warnings, seconds. " +
            "Building heights come from floor counts or a default where the source has none (layers 층수로 추정, 기본 높이): not measured. " +
            "Waits until it is done; Rhino stays usable meanwhile. Time grows with the range and faster with the size of the site (the near region follows it). Measured with default options: " +
            "a 12,700 m2 site at 400 m 7-14 s, 800 m 12 s, 1600 m 26 s, 3000 m 185 s; a 19,500 m2 site (807 x 870 m) 218 s; a 70,400 m2 site (813 x 836 m) about 306 s, with near_region=false 15 s. " +
            "If your call times out, the work goes on and the site still appears: look at joho_site_read before calling again. " +
            "status: ok | partial (built from what could be read; 'missing' and warnings say what is absent) | not_found (a PNU is not on the map; nothing built) | no_key (the user must enter a VWorld key) | failed (nothing built; see notice).",
            new()
            {
                ["pnus"] = ArrayOf(new() { ["type"] = "string" }, "1-100 different 19-digit parcel codes."),
                ["width_m"] = Prop("number", "East-west size of the model in metres, 50-3000. Default 400, or as much more as the parcels and the near region need."),
                ["depth_m"] = Prop("number", "North-south size in metres, same rule."),
                ["xy_only"] = Prop("boolean", "true: only the source lines (site, parcels, roads, building footprints) as flat curves at Z=0, no terrain or buildings. Uses only the options roads and min_building_area_m2. Default false."),
                ["terrain_level"] = Prop("integer", "Terrain tile level 3-15; each step halves the sample spacing and takes more tiles. Default 12."),
                ["near_region"] = Prop("boolean", "Split into a near region around the site (closed editable solids) and a far region (meshes). Default true."),
                ["near_ratio"] = Prop("number", "Near region radius as a multiple of the site radius, at least 1.5. Default 2."),
                ["near_depth_m"] = Prop("number", "Depth of the near ground solid below its lowest point, metres. Default 30."),
                ["contour"] = Prop("boolean", "Build the near ground as stacked contour plates instead of a smooth solid (needs near_region). Default false."),
                ["contour_interval_m"] = Prop("number", "Plate thickness in metres; near_depth_m must be more than twice this. Default 1."),
                ["terrain_nurbs"] = Prop("boolean", "Far terrain as NURBS surfaces instead of meshes. Default false."),
                ["buildings_nurbs"] = Prop("boolean", "Far buildings as NURBS solids instead of meshes. Default false."),
                ["roads"] = Prop("boolean", "Take roads from the cadastral road parcels. Default true."),
                ["separate_roads"] = Prop("boolean", "Roads as their own surfaces instead of part of the terrain. Default true."),
                ["lower_roads"] = Prop("boolean", "Lower separated roads by road_drop_m. Default true."),
                ["road_drop_m"] = Prop("number", "Default 0.2."),
                ["separate_foundations"] = Prop("boolean", "Split each building at the mean ground height into foundation and building. Default false."),
                ["parapets"] = Prop("boolean", "Parapets on near buildings. Default true."),
                ["parapet_width_m"] = Prop("number", "Default 0.3."),
                ["parapet_height_m"] = Prop("number", "Default 0.3."),
                ["unknown_height_m"] = Prop("number", "Height of buildings with neither a height nor a floor count. Default 6."),
                ["floor_height_m"] = Prop("number", "Metres per floor when only the floor count is known. Default 3."),
                ["min_building_area_m2"] = Prop("number", "Leave out smaller building footprints. Default 10."),
                ["document_id"] = CoreTools.DocProp(),
            }, ["pnus"], readOnly: false, CreateAsync, openWorld: true);

        McpHost.AddAsync("joho_site_read",
            "List the sites joho_site_create built in the document: sites [{id, created_at, layer, mode, origin, parcels, width_m, depth_m, terrain_level, options, sources, missing, layer_exists, objects {total, by_layer}}], oldest first. " +
            "objects counts what is on those layers now, including anything added since; layer_exists is false if the layer was deleted. Empty list if none. Reads only the document.",
            new() { ["document_id"] = CoreTools.DocProp() }, [], readOnly: true,
            async (args, _) => await RhinoDispatch.InvokeAsync(() => SiteBuildResults.Read(CoreTools.Doc(args))));
    }

    private static async Task<JsonNode?> CreateAsync(JsonObject args, CancellationToken cancel)
    {
        var request = new SiteRequest((args.StrList("pnus") ?? throw new ArgumentException("'pnus' must be an array of strings.")).Select(p => p.Trim()).ToArray())
        {
            WidthMetres = args.Num("width_m"),
            DepthMetres = args.Num("depth_m"),
            TerrainLevel = args.Int("terrain_level") ?? SiteRequest.DefaultTerrainLevel,
            XYOnly = args.Bool("xy_only") ?? false,
            Options = SiteOptions.Read(args),
        };
        request.Validate();
        var (serial, context, problem) = await RhinoDispatch.InvokeAsync<(uint, ModelContext?, string?)>(() =>
        {
            var doc = CoreTools.Doc(args);
            // 길이 단위가 없는 문서에는 만들 수 없다.
            try { return (doc.RuntimeSerialNumber, ModelContext.Capture(doc), null); }
            catch (InvalidOperationException error) { return (doc.RuntimeSerialNumber, null, error.Message); }
        });
        if (context is null) return SiteBuildResults.NotCreated(SiteStatus.Failed, problem);
        var computed = await Builder.ComputeAsync(context, request, null, cancel);
        if (computed.Value is not { } plan) return SiteBuildResults.NotCreated(computed.Status, computed.Notice);
        using (plan)
        {
            // 사용자가 Rhino 명령을 쓰는 중이면 끝나기를 잠시 기다린다.
            for (var waited = 0; ; waited++)
            {
                var result = await RhinoDispatch.InvokeAsync(() =>
                {
                    if (RhinoDoc.FromRuntimeSerialNumber(serial) is not { } doc)
                        return SiteBuildResults.NotCreated(SiteStatus.Failed, "계산하는 동안 문서가 닫혔습니다.");
                    if (SiteBuilder.InCommand(doc) && waited < 60) return null;
                    var created = SiteBuilder.Create(doc, plan);
                    return created.Value is { } value
                        ? SiteBuildResults.Created(doc, plan, computed.Status, computed.Notice, value)
                        : SiteBuildResults.NotCreated(created.Status, created.Notice);
                });
                if (result is not null) return result;
                await Task.Delay(1000, cancel);
            }
        }
    }
}
