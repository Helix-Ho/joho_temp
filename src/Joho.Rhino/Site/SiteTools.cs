using Joho.Mcp;
using static Joho.Mcp.McpTool;

namespace Joho.Site;

/// <summary>대지 도구의 MCP 도구. 읽는 일은 SiteData가 하고(패널과 같은 코드), 여기서는 인자와 결과만 다룬다.</summary>
internal static class SiteTools
{
    /// <summary>패널과 MCP가 함께 쓰는 하나. 키는 부를 때마다 다시 읽는다.</summary>
    public static readonly SiteData Data = new(VWorldKey.Read);

    private const string Instructions =
        "SITE tool: reads public Korean land data for a real address and changes nothing in the document. " +
        "Address → PNU (19-digit parcel code) with joho_site_search, the parcel's boundary with joho_site_parcel, land-use designations and candidate limits with joho_site_regulation. " +
        "Search and parcel need the user's own VWorld key, which only the user can enter (JohoSiteKey command). " +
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
    }
}
