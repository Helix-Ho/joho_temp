namespace Joho;

/// <summary>AutoCAD 색상 색인(ACI, 1~255)과 RGB 사이의 변환.</summary>
public static partial class Aci
{
    public static bool IsValid(int aci) => aci is >= 1 and <= 255;

    /// <summary>ACI → 0xRRGGBB.</summary>
    public static int ToRgb(int aci) =>
        IsValid(aci) ? Rgb[aci] : throw new ArgumentOutOfRangeException(nameof(aci), aci, "ACI는 1~255");

    public static (byte R, byte G, byte B) ToBytes(int aci) => Split(ToRgb(aci));

    /// <summary>정확히 같은 RGB를 가진 가장 작은 ACI. 없으면 null.</summary>
    public static int? FromRgb(int rgb)
    {
        for (var i = 1; i <= 255; i++)
            if (Rgb[i] == (rgb & 0xFFFFFF)) return i;
        return null;
    }

    public static (byte R, byte G, byte B) Split(int rgb) =>
        ((byte)(rgb >> 16 & 0xFF), (byte)(rgb >> 8 & 0xFF), (byte)(rgb & 0xFF));

    public static int Join(int r, int g, int b) => (r & 0xFF) << 16 | (g & 0xFF) << 8 | b & 0xFF;

    public static string ToHex(int rgb) => "#" + (rgb & 0xFFFFFF).ToString("x6");

    public static int ParseHex(string hex) => Convert.ToInt32(hex.TrimStart('#'), 16) & 0xFFFFFF;
}
