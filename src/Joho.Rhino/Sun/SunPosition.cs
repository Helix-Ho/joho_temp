using Rhino;
using Rhino.Geometry;
using Joho.Data;

namespace Joho.Sun;

/// <summary>
/// 해를 계산하는 데 드는 문서의 값: 위도·경도(도), 북쪽(Rhino의 표기: 모델 +X에서 시계 반대 방향, 90 = +Y), 시간대와 서머타임.
/// 문서의 해 설정에 있고 3dm에 저장된다.
/// </summary>
public sealed record SunSite(double Latitude, double Longitude, double North, double TimeZone, bool DaylightSaving = false, int DaylightMinutes = 60)
{
    public static SunSite Read(RhinoDoc doc)
    {
        var sun = doc.RenderSettings.Sun;
        return new(sun.Latitude, sun.Longitude, sun.North, sun.TimeZone, sun.DaylightSavingOn, sun.DaylightSavingMinutes);
    }

    /// <summary>새 문서의 위치는 위도 0, 경도 0이다. 그 값은 정하지 않은 것으로 본다(DocLocation과 같다).</summary>
    public bool IsSet => Latitude != 0 || Longitude != 0;

    /// <summary>현지 시각에서 UTC를 뺀 시간. 서머타임을 더한 값이다.</summary>
    public double UtcOffset => TimeZone + (DaylightSaving ? DaylightMinutes / 60.0 : 0);
}

/// <summary>한 시각의 해.</summary>
/// <param name="Altitude">고도(도). 0보다 크면 지평선 위.</param>
/// <param name="Azimuth">방위(도). 북에서 시계 방향.</param>
/// <param name="Direction">햇빛이 나아가는 방향(모델 좌표, 길이 1). 점에서 해를 보려면 부호를 뒤집는다.</param>
public sealed record SunAngle(DateTime When, double Altitude, double Azimuth, Vector3d Direction)
{
    public bool IsUp => Altitude > 0;
}

/// <summary>해의 위치 계산. 문서를 읽지도 바꾸지도 않는다: 따로 만든 해 하나로 계산한다. 그림과 영상이 쓰는 문서의 해와 같은 답이다.</summary>
public static class SunPosition
{
    public static SunAngle At(SunSite site, DateTime localTime) => At(site, new[] { localTime })[0];

    /// <summary>여러 시각. 시각은 문서 현지의 시각이고 DateTimeKind는 보지 않는다.</summary>
    public static IReadOnlyList<SunAngle> At(SunSite site, IEnumerable<DateTime> localTimes)
    {
        using var sun = new Rhino.Render.Sun();
        // 따로 만든 해는 Minimum으로 시작하고 문서의 해는 Maximum이다(고도 0.4°, 방위 3°까지 다르다). 다른 값보다 먼저 정해야 듣는다.
        sun.Accuracy = Rhino.Render.Sun.Accuracies.Maximum;
        sun.TimeZone = site.TimeZone;
        sun.DaylightSavingOn = site.DaylightSaving;
        sun.DaylightSavingMinutes = site.DaylightMinutes;
        sun.Latitude = site.Latitude;
        sun.Longitude = site.Longitude;
        sun.North = site.North;
        sun.ManualControlOn = false;
        var angles = new List<SunAngle>();
        foreach (var time in localTimes)
        {
            sun.SetDateTime(DateTime.SpecifyKind(time, DateTimeKind.Local), DateTimeKind.Local);
            var direction = sun.Vector;
            direction.Unitize();
            angles.Add(new(DateTime.SpecifyKind(time, DateTimeKind.Unspecified), sun.Altitude, sun.Azimuth, direction));
        }
        return angles;
    }
}

/// <summary>문서의 위치를 정한다. 패널의 '위치 · 북쪽 설정'과 joho_sun_set이 함께 쓴다.</summary>
public static class SunLocation
{
    /// <summary>해 설정에 적는다. 해의 날짜와 시각은 그대로 두고, 손으로 정한 방향은 끈다(원본과 같다). 지구 기준점의 위도·경도·북쪽도 같게 맞춘다.</summary>
    public static void Write(RhinoDoc doc, SunSite site)
    {
        var record = doc.BeginUndoRecord("JOHO 해의 위치");
        try
        {
            var before = Snapshot.Of(doc);
            Apply(doc, site);
            if (doc.UndoRecordingEnabled) doc.AddCustomUndoEvent("JOHO 해의 위치", Undo, before);
        }
        finally { if (record > 0) doc.EndUndoRecord(record); }
        doc.Views.Redraw();
    }

    private static void Apply(RhinoDoc doc, SunSite site)
    {
        var sun = doc.RenderSettings.Sun;
        var clock = sun.GetDateTime(DateTimeKind.Local);
        sun.North = (site.North % 360 + 360) % 360;
        sun.TimeZone = site.TimeZone;
        sun.DaylightSavingOn = site.DaylightSaving;
        sun.DaylightSavingMinutes = site.DaylightMinutes;
        sun.Latitude = site.Latitude;
        sun.Longitude = site.Longitude;
        sun.SetDateTime(DateTime.SpecifyKind(clock, DateTimeKind.Local), DateTimeKind.Local);
        sun.ManualControlOn = false;
        // Rhino는 해 설정을 바꿀 때 기준점을 따라 바꾼다. 바뀐 값이 없으면 그러지 않으므로, 다르면 직접 맞춘다.
        var (anchor, own) = DocLocation.Read(doc);
        if (own is not null && anchor != own)
        {
            using var point = doc.EarthAnchorPoint;
            var angle = own.North * Math.PI / 180;
            point.EarthBasepointLatitude = own.Latitude;
            point.EarthBasepointLongitude = own.Longitude;
            point.ModelNorth = new(Math.Sin(angle), Math.Cos(angle), 0);
            point.ModelEast = new(Math.Cos(angle), -Math.Sin(angle), 0);
            doc.EarthAnchorPoint = point;
        }
    }

    private sealed record Snapshot(SunSite Site, bool Manual, double Azimuth, double Altitude, Rhino.DocObjects.EarthAnchorPoint Anchor)
    {
        public static Snapshot Of(RhinoDoc doc)
        {
            var sun = doc.RenderSettings.Sun;
            return new(SunSite.Read(doc), sun.ManualControlOn, sun.Azimuth, sun.Altitude, doc.EarthAnchorPoint);
        }

        public void Apply(RhinoDoc doc)
        {
            SunLocation.Apply(doc, Site);
            var sun = doc.RenderSettings.Sun;
            if (Manual) { sun.ManualControlOn = true; sun.Azimuth = Azimuth; sun.Altitude = Altitude; }
            doc.EarthAnchorPoint = Anchor;
        }
    }

    // Rhino의 되돌리기는 해 설정을 기억하지 않는다. 되돌릴 때 다시 하기(반대 방향)를 적는다.
    private static void Undo(object? sender, Rhino.Commands.CustomUndoEventArgs e)
    {
        if (e.Tag is not Snapshot before) return;
        var now = Snapshot.Of(e.Document);
        before.Apply(e.Document);
        e.Document.AddCustomUndoEvent("JOHO 해의 위치", Undo, now);
    }
}
