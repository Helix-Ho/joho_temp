using Rhino;

namespace Joho.Data;

/// <summary>
/// 문서의 위치: 위도·경도(도)와 북쪽(모델 +Y에서 시계 방향으로 잰 도). Rhino가 3dm에 두는 값이다.
/// JOHO의 도구들이 문서에서 만나는 자리 가운데 하나다. 적는 것은 둘이다: 대지 도구(정하지 않은 문서에 대지를 만들 때, Write), 해 도구(사용자가 정할 때, Sun/SunPosition.cs의 SunLocation).
/// </summary>
public sealed record DocLocation(double Latitude, double Longitude, double North)
{
    /// <summary>
    /// Rhino는 위치를 두 자리에 둔다: 지구 기준점(EarthAnchorPoint)과 해 설정. 해 설정을 바꾸면 기준점도 따라 바뀌지만
    /// 기준점만 바꾸면 해 설정은 그대로다. 그래서 기준점을 먼저 보고, 해 설정의 값도 함께 돌려준다.
    /// 새 문서는 둘 다 위도 0, 경도 0이다(기준점의 EarthLocationIsSet도 참). 그 값은 정하지 않은 것으로 본다.
    /// </summary>
    public static (DocLocation? Location, DocLocation? Sun) Read(RhinoDoc doc)
    {
        var anchor = doc.EarthAnchorPoint;
        var fromAnchor = anchor.EarthLocationIsSet()
            ? Of(anchor.EarthBasepointLatitude, anchor.EarthBasepointLongitude, Math.Atan2(anchor.ModelNorth.X, anchor.ModelNorth.Y) * 180 / Math.PI)
            : null;
        // 해 설정의 북쪽은 모델 +X에서 시계 반대 방향으로 잰 값이다(90 = +Y).
        var sun = doc.RenderSettings.Sun;
        var fromSun = Of(sun.Latitude, sun.Longitude, 90 - sun.North);
        return (fromAnchor ?? fromSun, fromSun);
    }

    /// <summary>
    /// 위치를 두 자리에 모두 적는다: 모델의 0,0,0이 그 위도·경도다. 해 설정의 시간대는 UTC+9로 둔다.
    /// Rhino의 되돌리기는 이 값들을 기억하지 않으므로 직접 넣는다.
    /// </summary>
    public static void Write(RhinoDoc doc, DocLocation location)
    {
        var before = Snapshot.Of(doc);
        // 해 설정을 바꾸면 기준점도 바뀐다. 그래서 기준점을 나중에 적는다.
        var angle = location.North * Math.PI / 180;
        using var anchor = new Rhino.DocObjects.EarthAnchorPoint
        {
            EarthBasepointLatitude = location.Latitude,
            EarthBasepointLongitude = location.Longitude,
            EarthBasepointElevation = 0,
            ModelBasePoint = Rhino.Geometry.Point3d.Origin,
            ModelNorth = new(Math.Sin(angle), Math.Cos(angle), 0),
            ModelEast = new(Math.Cos(angle), -Math.Sin(angle), 0),
        };
        new Snapshot(anchor, location.Latitude, location.Longitude, 90 - location.North, KoreaTimeZone).Apply(doc);
        if (doc.UndoRecordingEnabled) doc.AddCustomUndoEvent("JOHO 문서의 위치", Undo, before);
    }

    private const double KoreaTimeZone = 9;

    private sealed record Snapshot(Rhino.DocObjects.EarthAnchorPoint Anchor, double Latitude, double Longitude, double North, double TimeZone)
    {
        public static Snapshot Of(RhinoDoc doc)
        {
            var sun = doc.RenderSettings.Sun;
            return new(doc.EarthAnchorPoint, sun.Latitude, sun.Longitude, sun.North, sun.TimeZone);
        }

        public void Apply(RhinoDoc doc)
        {
            var sun = doc.RenderSettings.Sun;
            sun.Latitude = Latitude;
            sun.Longitude = Longitude;
            sun.North = North;
            sun.TimeZone = TimeZone;
            doc.EarthAnchorPoint = Anchor;
        }
    }

    private static void Undo(object? sender, Rhino.Commands.CustomUndoEventArgs e)
    {
        if (e.Tag is not Snapshot before) return;
        var now = Snapshot.Of(e.Document);
        before.Apply(e.Document);
        e.Document.AddCustomUndoEvent("JOHO 문서의 위치", Undo, now);
    }

    private static DocLocation? Of(double latitude, double longitude, double north)
    {
        if (Math.Abs(latitude) > 90 || Math.Abs(longitude) > 180 || (latitude == 0 && longitude == 0)) return null;
        north = Math.Round((north % 360 + 360) % 360, 4);
        return new(Math.Round(latitude, 7), Math.Round(longitude, 7), north >= 360 ? 0 : north);
    }
}
