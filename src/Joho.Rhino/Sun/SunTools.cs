using System.Globalization;
using System.Text.Json.Nodes;
using Joho.Mcp;
using Rhino;
using Rhino.Display;
using static Joho.Mcp.McpTool;

namespace Joho.Sun;

/// <summary>해 도구의 MCP 도구. 하는 일은 SunService와 SunLocation이 하고(패널과 같은 코드), 여기서는 인자와 결과만 다룬다.</summary>
internal static class SunTools
{
    private const string Instructions =
        "SUN tool: the sun at the document's location, shadow pictures and time-lapse movies of a view, and sunlight hours on chosen surfaces. " +
        "It uses the location in the document's sun settings (joho_sun_read, joho_sun_set); without one it answers no_location. " +
        "Times are local clock times at the document's UTC offset. " +
        "joho_sun_image draws one moment, joho_sun_movie a whole day or a run of dates. Both borrow the document's sun, lights and the view's display while they work and put everything back when they end, also after an error. " +
        "joho_sun_hours gives hours, not a judgement of regulations. Method: joho_guide topic=sun.";

    private const string StatusNote = "status: ok | no_location (the document has no location) | busy (another picture, movie or Rhino command is running) | failed; when not ok, 'notice' says what to do. ";

    public static void Register()
    {
        McpHost.Registry.Add(new ToolSet("sun", "해", Instructions));

        McpHost.Add("joho_sun_read",
            "Read the document's location for the sun and where the sun is at one local time. Changes nothing. " +
            "location {latitude, longitude, north, utc_offset, daylight_saving}: degrees; north clockwise from model +Y (as in joho_context); utc_offset in hours, daylight saving included. " +
            "sun {date, time, altitude, azimuth, up, light_direction}: altitude in degrees above the horizon, azimuth in degrees clockwise from true north, up = above the horizon, light_direction = unit vector in model axes along which sunlight travels (shadows fall that way). " +
            "analyses: the sunlight-hours analyses made in this document, oldest first, as recorded by joho_sun_hours, with layer_exists. analysis_running: progress of the one being made now, if any. " +
            "movie: the last movie job of this Rhino session, if any, with its state (running | ok | frames_only | cancelled | failed), progress text and paths. " + StatusNote,
            new()
            {
                ["date"] = Prop("string", "yyyy-MM-dd. Default: the date in the document's sun settings."),
                ["time"] = Prop("string", "HH:mm, 24 hours. Default: the time in the document's sun settings."),
                ["document_id"] = CoreTools.DocProp(),
            }, [], readOnly: true, Read);

        McpHost.Add("joho_sun_set",
            "Set where on earth the model stands, in the document's sun settings; Rhino's earth anchor point follows. The sun's date and time are kept, a manually aimed sun is switched back to a calculated one. One undo step. " +
            "Returns previous and location in the same shape as joho_sun_read. Only use a location the user gave or that comes from the project; never guess one. " + StatusNote,
            new()
            {
                ["latitude"] = Prop("number", "Degrees, north positive, -90 to 90."),
                ["longitude"] = Prop("number", "Degrees, east positive, -180 to 180."),
                ["north"] = Prop("number", "True north in degrees clockwise from model +Y, 0 to 360 (0 = +Y is north). Omit to keep the present value."),
                ["utc_offset"] = Prop("number", "Hours the local clock is ahead of UTC, -12 to 14, daylight saving included (Korea 9). Omit to keep the present value; the notice says so if it does not fit Korea."),
                ["document_id"] = CoreTools.DocProp(),
            }, ["latitude", "longitude"], readOnly: false, Set);

        var image = new JsonObject
        {
            ["view"] = Prop("string", "Name of an open model view, e.g. Perspective. Default: the active view. Its camera is used as it is."),
            ["date"] = Prop("string", "yyyy-MM-dd."),
            ["time"] = Prop("string", "HH:mm, 24 hours, local."),
            ["width"] = Prop("integer", "Pixels, even, 320-4096. Default 1280."),
            ["height"] = Prop("integer", "Pixels, even. Omit to keep the view's own proportions; if given, the view is cropped at the centre on one axis."),
            ["path"] = Prop("string", "Absolute path of a PNG file to write as well. An existing file is not overwritten: a number is added and the real path returned."),
        };
        AddStyle(image);
        image["document_id"] = CoreTools.DocProp();
        McpHost.AddAsync("joho_sun_image",
            "Draw one view with the sun and shadows of one local time and return it as a PNG image. By default a plain white diagram with thin edges and clear shadows (style diagram); style current keeps the view's own display mode. " +
            "The document's sun, lights, view and display modes are put back afterwards; document_restored is false and changed lists the parts if something differs. marked_modified true: everything is back, but Rhino now shows the document as having unsaved changes (Mac). " +
            "Also returns view, date, time, sun (as in joho_sun_read), width, height and path. With the sun below the horizon the picture has no sunlight (sun.up false). " + StatusNote,
            image, ["date", "time"], readOnly: false, ImageAsync);

        var movie = new JsonObject
        {
            ["view"] = Prop("string", "Name of an open model view. Default: the active view. Do not move it, edit the model or change the location while the movie is made: that stops it."),
            ["mode"] = McpTool.Enum("day: one date, the time runs. dates: one clock time, the date runs. Default day.", "day", "dates"),
            ["date"] = Prop("string", "mode day: yyyy-MM-dd. Default: the date in the document's sun settings."),
            ["start_time"] = Prop("string", "mode day: HH:mm. Default 08:00."),
            ["end_time"] = Prop("string", "mode day: HH:mm. Default 21:00. Earlier than start_time means the next day."),
            ["step_minutes"] = Prop("integer", "mode day: one picture every so many minutes, 1-1440. Default 10."),
            ["start_date"] = Prop("string", "mode dates: yyyy-MM-dd. Default 1 January of the document's sun year."),
            ["end_date"] = Prop("string", "mode dates: yyyy-MM-dd. Default 31 December of that year."),
            ["time"] = Prop("string", "mode dates: HH:mm. Default 12:00."),
            ["step_days"] = Prop("integer", "mode dates: one picture every so many days, 1-3660. Default 1."),
            ["holds"] = ArrayOf(new() { ["type"] = "string" }, "Moments to pause at: HH:mm in mode day (default 09:00, 12:00, 15:00, 18:00), MM-dd or yyyy-MM-dd in mode dates (default the equinoxes and solstices). Added to the timetable if they fall between steps; [] for none."),
            ["hold_seconds"] = Prop("number", "Extra seconds at each hold, 0-600. Default 2."),
            ["fps"] = Prop("integer", "Pictures per second, 1-60. Default 10."),
            ["width"] = Prop("integer", "Pixels, even, 320-4096. Default 1280."),
            ["height"] = Prop("integer", "Pixels, even, information band included. Omit to keep the view's proportions; if given, the view is cropped at the centre on one axis."),
            ["title"] = Prop("string", "Title in the information band. Default 'Daylight Analysis'; empty for none."),
            ["footer_percent"] = Prop("integer", "Height of the information band (title, date, time, place, timeline) in percent of the picture, 0-50. Default 5; 0 = no band."),
            ["folder"] = Prop("string", "Absolute folder for the result. Default JohoSun_Exports next to the 3dm (in the user's documents folder if the document was never saved)."),
            ["name"] = Prop("string", "Name of the result without extension. Default JohoSun_<date>_<time>. A number is added if it exists."),
            ["save_frames"] = Prop("boolean", "Also keep every picture as PNG with an info.txt, in a folder of that name. Default false."),
        };
        AddStyle(movie);
        movie["document_id"] = CoreTools.DocProp();
        McpHost.AddAsync("joho_sun_movie",
            "Make a sun and shadow time-lapse of one view as an MP4 file (H.264), with an information band. Waits until it is done; Rhino stays usable meanwhile, but leave the view, the model and the location alone. " +
            "Returns path, folder, view, images (pictures drawn), frames (movie frames), fps, seconds (length), width, height, start, end, elapsed_seconds, document_restored (as in joho_sun_image). " +
            "The default is 79 pictures. If your call times out, the work goes on: look at 'movie' in joho_sun_read before calling again. " +
            "status frames_only: the pictures are in frames_folder with an info.txt timetable but no MP4 could be made (notice says why). cancelled: the user stopped it. " + StatusNote,
            movie, [], readOnly: false, MovieAsync);

        McpHost.AddAsync("joho_sun_hours",
            "Count, for points on the chosen surfaces, how long the sun is seen on one date and time range, and add a coloured mesh with a legend to the document (like a Ladybug heat map). " +
            "Rule: the surface is divided into cells no larger than grid_m; from the centre of each cell one ray goes to the sun at the middle of every step; the step counts as sunlight if the sun is above the horizon and nothing is hit. " +
            "Shade comes from every visible object with faces, the analysed ones included (blocks too), except layers under JOHO and earlier analyses. A closed solid shades its own back; a single open surface counts sun from either side. " +
            "Returns hours for total (all sunlight) and longest (longest unbroken stretch): {min, max, mean (weighted by area), zero_area_m2, area_by_hours [{from, to, area_m2, percent}]}; " +
            "also sun_up_hours (the most possible), cells, area_m2, objects (per analysed object, first 100; object_count is all), occluders {objects, triangles, left_out}, layer, analysis_id, seconds. " +
            "Everything is on one new layer '일조 분석 <date>' (numbered if it exists); one undo removes it. The sun settings, lights and views are not changed. " +
            "These are hours only: it does not judge legal sunlight rules (such as two unbroken hours). " +
            "Time grows with cells x steps; a huge analysis runs rather than being refused, Rhino stays usable, and if your call times out the work goes on: look at joho_sun_read before calling again. " +
            "status: ok | no_location | no_target (nothing with faces was chosen) | no_sun (the sun is not up in that range) | too_fine (more cells than fit in memory; notice gives a workable grid_m) | busy | cancelled | failed. Only ok adds anything; 'notice' says what was left out or what to do.",
            new()
            {
                ["objects"] = ArrayOf(new() { ["type"] = "string" }, "Ids of the objects whose faces are analysed. Give objects, layers or both."),
                ["layers"] = ArrayOf(new() { ["type"] = "string" }, "Layers whose visible objects are analysed, sublayers included: full path (Parent::Child), unique name or id."),
                ["grid_m"] = Prop("number", "Resolution: longest cell edge in metres, whatever the document's units. No default: choose it from the size of the surface and the detail needed. Halving it makes about four times as many cells."),
                ["date"] = Prop("string", "yyyy-MM-dd. Default: the date in the document's sun settings."),
                ["start_time"] = Prop("string", "HH:mm. Default 00:00."),
                ["end_time"] = Prop("string", "HH:mm, or 24:00. Default 24:00. Not later than start_time means the next day."),
                ["step_minutes"] = Prop("integer", "Length of a step, 1-1440. Default 10."),
                ["color_by"] = McpTool.Enum("Which value colours the mesh. Default total.", "total", "longest"),
                ["occluder_objects"] = ArrayOf(new() { ["type"] = "string" }, "Only these objects (and the analysed ones) cast shade. Default: every visible object."),
                ["occluder_layers"] = ArrayOf(new() { ["type"] = "string" }, "The same by layer, sublayers included. Together with occluder_objects if both are given."),
                ["document_id"] = CoreTools.DocProp(),
            }, ["grid_m"], readOnly: false, HoursAsync);
    }

    private static void AddStyle(JsonObject properties)
    {
        properties["style"] = McpTool.Enum("diagram: one surface colour, thin edges, neutral white sunlight. current: the view's display mode as it is (the options below are then unused; Raytraced is not supported). Default diagram.", "diagram", "current");
        properties["surface_color"] = Prop("string", "#RRGGBB. Default #FFFFFF.");
        properties["edge_color"] = Prop("string", "#RRGGBB. Default #35414B.");
        properties["edge_width"] = Prop("integer", "Pixels at the view's size, 0-10; 0 hides edges and curves. Default 1.");
        properties["shadow_strength"] = Prop("integer", "Percent, 0-100. Default 85.");
        properties["dark_brightness"] = Prop("integer", "Brightness of faces without direct light, 0-255. Default 160. Unused with ambient_shadows.");
        properties["ambient_shadows"] = Prop("boolean", "Add soft skylight shadows. Default false.");
        properties["shadow_resolution"] = Prop("integer", "Shadow map size in pixels: 1024, 2048, 4096, 8192 or 16384. Default 8192.");
    }

    // ── 읽기와 위치 ───────────────────────────────────────────────

    private static JsonNode Read(JsonObject args)
    {
        var doc = CoreTools.Doc(args);
        var clock = doc.RenderSettings.Sun.GetDateTime(DateTimeKind.Local);
        var when = When(args.Str("date") is { } date ? SunText.Date(date) : clock.Date, args.Str("time") ?? clock.ToString("HH:mm", CultureInfo.InvariantCulture));
        var site = SunSite.Read(doc);
        var problem = SunService.LocationProblem(doc);
        var result = new JsonObject
        {
            ["status"] = problem is null ? "ok" : "no_location",
            ["location"] = problem is null ? Location(site) : null,
            ["sun"] = problem is null ? Angle(SunPosition.At(site, when)) : null,
        };
        if ((problem ?? KoreaNotice(site)) is { } notice) result["notice"] = notice;
        result["analyses"] = new JsonArray(Data.JohoDoc.GetSunHours(doc).Select(record =>
        {
            record["layer_exists"] = SunModel.Layer(doc, record) is not null;
            return (JsonNode?)record;
        }).ToArray());
        if (SunHours.Current is { } run) result["analysis_running"] = new JsonObject { ["document_id"] = run.Document, ["progress"] = run.Stage, ["percent"] = Math.Round(run.Part * 100) };
        if (SunService.Current is { } job) result["movie"] = Movie(job);
        return result;
    }

    private static JsonNode Set(JsonObject args)
    {
        var doc = CoreTools.Doc(args);
        var latitude = Within(args.Num("latitude") ?? throw new ArgumentException("latitude must be a number."), -90, 90, "latitude");
        var longitude = Within(args.Num("longitude") ?? throw new ArgumentException("longitude must be a number."), -180, 180, "longitude");
        if (latitude == 0 && longitude == 0) throw new ArgumentException("위도 0, 경도 0은 '위치 없음'을 뜻합니다. 실제 위치를 주세요.");
        var now = SunSite.Read(doc);
        var site = now with { Latitude = latitude, Longitude = longitude };
        if (args.Num("north") is { } north) site = site with { North = SunText.RhinoNorth(Within(north, 0, 360, "north")) };
        // 받은 값은 서머타임까지 더한 값이다. 읽을 때와 같은 뜻이 되게 서머타임은 끈다.
        if (args.Num("utc_offset") is { } offset) site = site with { TimeZone = Within(offset, -12, 14, "utc_offset"), DaylightSaving = false };
        if (SunService.Busy) return Problem("busy", "그림이나 영상을 만드는 중입니다. 끝난 뒤에 위치를 바꾸세요.");
        if (doc.InCommand(false) > 0) return Problem("busy", CommandNotice);
        SunService.StopPreview();
        SunService.ReleaseStyle();
        SunLocation.Write(doc, site);
        var written = SunSite.Read(doc);
        var result = new JsonObject { ["status"] = "ok", ["previous"] = now.IsSet ? Location(now) : null, ["location"] = Location(written) };
        if (KoreaNotice(written) is { } notice) result["notice"] = notice;
        return result;
    }

    // ── 그림 ─────────────────────────────────────────────────────

    private static async Task<JsonNode?> ImageAsync(JsonObject args, CancellationToken cancel)
    {
        var options = new MotionOptions();
        Style(args, options);
        Size(args, options);
        var when = When(SunText.Date(args.NeedStr("date")), args.NeedStr("time"));
        var path = args.Str("path") is { } text ? PngPath(text) : null;
        return await Guard(async () =>
        {
            var (doc, view) = await ReadyAsync(args, cancel);
            var still = await SunService.CaptureAsync(doc, view, options, when, cancel);
            var result = new JsonObject
            {
                ["status"] = "ok", ["view"] = still.View, ["date"] = Day(when), ["time"] = Clock(when), ["sun"] = Angle(still.Sun),
                ["width"] = still.Width, ["height"] = still.Height,
            };
            Restored(result, still.Leftovers, still.MarkedModified);
            if (path is not null)
            {
                try { result["path"] = Save(path, still.Png); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { result["path"] = null; result["notice"] = "그림을 파일로 적지 못했습니다: " + error.Message; }
            }
            result[McpProtocol.ImageKey] = Convert.ToBase64String(still.Png);
            return result;
        });
    }

    private static string PngPath(string text)
    {
        if (!Path.IsPathFullyQualified(text)) throw new ArgumentException("path는 절대 경로여야 합니다.");
        return text.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? text : text + ".png";
    }

    private static string Save(string path, byte[] png)
    {
        var folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        var free = path;
        for (var n = 1; File.Exists(free) || Directory.Exists(free); n++) free = Path.Combine(folder, Path.GetFileNameWithoutExtension(path) + "_" + n + ".png");
        File.WriteAllBytes(free, png);
        return free;
    }

    // ── 영상 ─────────────────────────────────────────────────────

    private static async Task<JsonNode?> MovieAsync(JsonObject args, CancellationToken cancel)
    {
        var options = await RhinoDispatch.InvokeAsync(() => SunService.Defaults(CoreTools.Doc(args)));
        Style(args, options);
        Size(args, options);
        options.Mode = Choice(args, "mode", "day", "dates") == 0 ? MotionMode.TimeOfDay : MotionMode.Calendar;
        if (args.Str("date") is { } date) options.FixedDate = SunText.Date(date);
        if (args.Str("start_date") is { } first) options.StartDate = SunText.Date(first);
        if (args.Str("end_date") is { } last) options.EndDate = SunText.Date(last);
        options.StartClock = args.Str("start_time") ?? options.StartClock;
        options.EndClock = args.Str("end_time") ?? options.EndClock;
        options.FixedClock = args.Str("time") ?? options.FixedClock;
        options.StepMinutes = Whole(args, "step_minutes", options.StepMinutes, 1, 1440);
        options.StepDays = Whole(args, "step_days", options.StepDays, 1, 3660);
        options.FramesPerSecond = Whole(args, "fps", options.FramesPerSecond, 1, 60);
        if (args.Num("hold_seconds") is { } hold) options.HoldSeconds = Within(hold, 0, 600, "hold_seconds");
        if (args.StrList("holds") is { } holds)
        {
            var text = string.Join(", ", holds);
            if (options.Mode == MotionMode.TimeOfDay) options.TimeHolds = text; else options.DateHolds = text;
        }
        options.FooterTitle = args.Str("title") ?? options.FooterTitle;
        options.FooterPercent = Whole(args, "footer_percent", options.FooterPercent, 0, 50);
        options.OutputName = args.Str("name") ?? "";
        OutputNaming.Name(options.OutputName, DateTime.Now);
        options.SaveFrames = args.Bool("save_frames") ?? false;
        if (args.Str("folder") is { } folder) options.OutputFolder = Path.IsPathFullyQualified(folder) ? folder : throw new ArgumentException("folder는 절대 경로여야 합니다.");
        Timeline.Build(options); // 시간표가 틀렸으면 여기서 인자 오류로 알린다.

        return await Guard(async () =>
        {
            var (doc, view) = await ReadyAsync(args, cancel);
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var job = await RhinoDispatch.InvokeAsync(() =>
            {
                var started = SunService.StartExport(doc, view, options);
                started.Changed += (_, _) => { if (started.Finished) done.TrySetResult(); };
                if (started.Finished) done.TrySetResult();
                return started;
            });
            // MCP 서버를 끄면 영상도 그만둔다. 부르는 쪽이 기다리다 끊은 것은 여기에 오지 않는다.
            using (cancel.Register(() => RhinoApp.InvokeOnUiThread((Action)job.Cancel))) await done.Task;
            return await RhinoDispatch.InvokeAsync(() => Movie(job));
        });
    }

    private static JsonObject Movie(ExportJob job)
    {
        var plan = job.Plan;
        var result = new JsonObject
        {
            ["status"] = job.Outcome switch
            {
                ExportOutcome.Running => "running", ExportOutcome.Video => "ok", ExportOutcome.FramesOnly => "frames_only", ExportOutcome.Cancelled => "cancelled", _ => "failed",
            },
            ["path"] = job.Outcome == ExportOutcome.Video ? job.VideoPath : null,
            ["folder"] = job.Folder, ["view"] = job.ViewName,
            ["images"] = job.Captured, ["frames"] = plan.TotalPlaybackFrames, ["fps"] = plan.Options.FramesPerSecond, ["seconds"] = Math.Round(plan.DurationSeconds, 3),
            ["width"] = job.Width, ["height"] = job.Height,
            ["start"] = Day(plan.Start) + " " + Clock(plan.Start), ["end"] = Day(plan.End) + " " + Clock(plan.End),
            ["elapsed_seconds"] = Math.Round(job.Seconds, 1),
        };
        if (job.Outcome == ExportOutcome.Running) { result["progress"] = job.Status; result["images_planned"] = plan.Frames.Count; }
        else Restored(result, job.Leftovers, job.MarkedModified);
        if (job.FramesFolder is { } frames) { result["frames_folder"] = frames; result["info"] = job.InfoPath; }
        if (plan.IgnoredHolds > 0) result["ignored_holds"] = plan.IgnoredHolds;
        if (job.Finished && (job.Outcome != ExportOutcome.Video || job.Error.Length > 0)) result["notice"] = job.Error;
        return result;
    }

    // ── 일조 시간 ─────────────────────────────────────────────────

    private const int ItemLimit = 100;

    private static async Task<JsonNode?> HoursAsync(JsonObject args, CancellationToken cancel)
    {
        static IReadOnlyList<string> List(JsonObject from, string key) => from.StrList(key) ?? new();
        var request = new SunHoursRequest(new(List(args, "objects"), List(args, "layers")), args.Num("grid_m") ?? throw new ArgumentException("grid_m must be a number."))
        {
            Date = args.Str("date") is { } date ? SunText.Date(date) : null,
            StartTime = args.Str("start_time") ?? SunHoursTime.WholeDayStart,
            EndTime = args.Str("end_time") ?? SunHoursTime.WholeDayEnd,
            StepMinutes = Whole(args, "step_minutes", 10, 1, 1440),
            ColorByLongest = Choice(args, "color_by", "total", "longest") == 1,
            Occluders = new(List(args, "occluder_objects"), List(args, "occluder_layers")),
        };
        request.Validate();
        var doc = await RhinoDispatch.InvokeAsync(() => CoreTools.Doc(args));
        return Hours(request, await SunHours.RunAsync(doc, request, cancel));
    }

    internal static JsonObject Hours(SunHoursRequest request, SunHoursAnswer answer)
    {
        if (answer.Result is not { } made) return Problem(answer.Status, answer.Notice ?? "");
        static JsonObject Figures(SunFigures f, bool areas)
        {
            var node = SunRecords.Hours(f);
            if (!areas) return node;
            node["zero_area_m2"] = SunRecords.Round(f.ZeroArea);
            node["area_by_hours"] = SunRecords.Areas(f);
            return node;
        }
        var result = new JsonObject { ["status"] = answer.Status, ["layer"] = made.LayerName, ["analysis_id"] = made.RecordId };
        foreach (var (key, value) in SunRecords.Conditions(made.Time, request.GridMetres, request.ColorByLongest)) result[key] = value?.DeepClone();
        result["location"] = Location(made.Site);
        result["sun_up_hours"] = SunRecords.Round(made.SunUpHours);
        result["cells"] = made.Cells.Count;
        result["area_m2"] = SunRecords.Round(made.Area);
        result["total"] = Figures(made.Total, true);
        result["longest"] = Figures(made.Longest, true);
        result["object_count"] = made.Items.Count;
        result["objects"] = new JsonArray(made.Items.Take(ItemLimit).Select(item => (JsonNode?)new JsonObject
        {
            ["id"] = item.Id.ToString(), ["name"] = item.Name, ["layer"] = item.Layer, ["cells"] = item.Cells, ["area_m2"] = SunRecords.Round(item.Area),
            ["total"] = item.Total is { } total ? Figures(total, false) : null, ["longest"] = item.Longest is { } longest ? Figures(longest, false) : null,
        }).ToArray());
        result["occluders"] = new JsonObject
        {
            ["objects"] = made.Occluders, ["triangles"] = made.Triangles,
            ["left_out"] = new JsonObject { ["joho"] = made.LeftJoho, ["earlier_analyses"] = made.LeftResults, ["without_faces"] = made.LeftWithoutFaces, ["not_meshed"] = made.LeftFailed },
        };
        result["seconds"] = Math.Round(made.Seconds, 2);
        if (answer.Notice is { } notice) result["notice"] = notice;
        return result;
    }

    // ── 함께 쓰는 것 ──────────────────────────────────────────────

    private const string CommandNotice = "Rhino 명령이 진행 중입니다. 명령을 마친 뒤 다시 부르세요.";

    /// <summary>문서와 뷰를 고르고, 사용자가 명령을 쓰는 중이면 끝나기를 잠시 기다린다.</summary>
    private static async Task<(RhinoDoc, RhinoView)> ReadyAsync(JsonObject args, CancellationToken cancel)
    {
        for (var waited = 0; ; waited++)
        {
            var ready = await RhinoDispatch.InvokeAsync<(RhinoDoc, RhinoView)?>(() =>
            {
                var doc = CoreTools.Doc(args);
                var view = View(doc, args.Str("view"));
                return doc.InCommand(false) > 0 ? null : (doc, view);
            });
            if (ready is { } found) return found;
            if (waited >= 60) throw new SunException("busy", CommandNotice);
            await Task.Delay(1000, cancel);
        }
    }

    private static RhinoView View(RhinoDoc doc, string? name)
    {
        var views = doc.Views.GetViewList(Rhino.Display.ViewTypeFilter.Model);
        if (views.Length == 0) throw new SunException("failed", "문서에 모델 뷰가 없습니다.");
        if (name is null)
            return doc.Views.ActiveView switch
            {
                null => views[0],
                RhinoPageView => throw new SunException("failed", "활성 뷰가 레이아웃입니다. view로 모델 뷰를 고르세요: " + Names(views)),
                var active => active,
            };
        var found = views.Where(v => string.Equals(v.MainViewport.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
        return found.Length == 1 ? found[0]
            : throw new ArgumentException((found.Length == 0 ? $"없는 뷰입니다: '{name}'. " : $"이름이 '{name}'인 뷰가 여럿입니다. ") + "열린 뷰: " + Names(views));
    }

    private static string Names(IEnumerable<RhinoView> views) => string.Join(", ", views.Select(v => v.MainViewport.Name));

    /// <summary>할 수 없는 까닭은 오류가 아니라 결과로 준다. 틀린 인자(ArgumentException)만 도구 오류다.</summary>
    private static async Task<JsonNode?> Guard(Func<Task<JsonObject>> work)
    {
        try { return await work(); }
        catch (SunException stop) { return Problem(stop.Status, stop.Message); }
        catch (OperationCanceledException) { return Problem("failed", "MCP 서버가 꺼져 그만두었습니다."); }
        catch (Exception error) when (error is not ArgumentException) { return Problem("failed", error.Message); }
    }

    private static JsonObject Problem(string status, string notice) => new() { ["status"] = status, ["notice"] = notice };

    private static void Restored(JsonObject result, string[] leftovers, bool marked)
    {
        result["document_restored"] = leftovers.Length == 0;
        if (leftovers.Length > 0) result["changed"] = new JsonArray(leftovers.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
        if (marked) result["marked_modified"] = true;
    }

    private static string? KoreaNotice(SunSite site) =>
        site.IsSet && LocationDialog.CheckKoreanTime(site.Latitude, site.Longitude, site.TimeZone, site.DaylightSaving)
            ? FormattableString.Invariant($"시간대가 UTC{site.UtcOffset:+0.##;-0.##;+0}입니다. 한국 현장이라면 utc_offset 9인지 확인하세요.") : null;

    internal static JsonObject Location(SunSite site) => new()
    {
        ["latitude"] = Math.Round(site.Latitude, 7), ["longitude"] = Math.Round(site.Longitude, 7), ["north"] = Math.Round(SunText.NorthClockwise(site.North), 4),
        ["utc_offset"] = site.UtcOffset, ["daylight_saving"] = site.DaylightSaving,
    };

    private static JsonObject Angle(SunAngle sun) => new()
    {
        ["date"] = Day(sun.When), ["time"] = Clock(sun.When), ["altitude"] = Math.Round(sun.Altitude, 3), ["azimuth"] = Math.Round(sun.Azimuth, 3), ["up"] = sun.IsUp,
        ["light_direction"] = new JsonArray(Math.Round(sun.Direction.X, 6), Math.Round(sun.Direction.Y, 6), Math.Round(sun.Direction.Z, 6)),
    };

    private static string Day(DateTime when) => when.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Clock(DateTime when) => when.ToString("HH:mm", CultureInfo.InvariantCulture);
    private static DateTime When(DateTime date, string clock) => date.Date + TimeSpan.FromMinutes(Timeline.ParseClock(clock));

    private static void Size(JsonObject args, MotionOptions options)
    {
        options.Width = args.Int("width") ?? options.Width;
        if (args.Int("height") is { } height) { options.Height = height; options.ViewportRatio = false; }
        // 뷰를 보기 전에 알 수 있는 것은 먼저 거절한다.
        OutputSize.Calculate(options.Width, options.ViewportRatio ? 720 : options.Height, false, 1, 1, 0);
    }

    private static void Style(JsonObject args, MotionOptions options)
    {
        options.UseCurrentDisplay = Choice(args, "style", "diagram", "current") == 1;
        options.SurfaceColor = Hex(args, "surface_color", options.SurfaceColor);
        options.EdgeColor = Hex(args, "edge_color", options.EdgeColor);
        options.EdgeWidth = Whole(args, "edge_width", options.EdgeWidth, 0, 10);
        options.ShadowStrength = Whole(args, "shadow_strength", options.ShadowStrength, 0, 100);
        options.DarkBrightness = Whole(args, "dark_brightness", options.DarkBrightness, 0, 255);
        options.AmbientShadows = args.Bool("ambient_shadows") ?? options.AmbientShadows;
        options.ShadowResolution = args.Int("shadow_resolution") ?? options.ShadowResolution;
        if (options.ShadowResolution is not (1024 or 2048 or 4096 or 8192 or 16384)) throw new ArgumentException("shadow_resolution: 1024, 2048, 4096, 8192 or 16384.");
    }

    private static int Choice(JsonObject args, string key, params string[] values)
    {
        if (args.Str(key) is not { } value) return 0;
        var index = Array.IndexOf(values, value);
        return index >= 0 ? index : throw new ArgumentException($"{key}: {string.Join(" or ", values)}.");
    }

    private static string Hex(JsonObject args, string key, string fallback)
    {
        if (args.Str(key) is not { } value) return fallback;
        return System.Text.RegularExpressions.Regex.IsMatch(value, "^#[0-9A-Fa-f]{6}$") ? value.ToUpperInvariant() : throw new ArgumentException($"{key}: #RRGGBB.");
    }

    private static int Whole(JsonObject args, string key, int fallback, int least, int most) => (int)Within(args.Int(key) ?? fallback, least, most, key);

    private static double Within(double value, double least, double most, string key) =>
        value >= least && value <= most ? value : throw new ArgumentException(FormattableString.Invariant($"{key}: {least} to {most}."));
}
