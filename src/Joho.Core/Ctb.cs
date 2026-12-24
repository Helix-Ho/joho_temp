using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Joho;

/// <summary>
/// AutoCAD의 색상 종속 플롯 스타일(.ctb) 읽기·쓰기.
/// 파일은 머리말 + 숫자 셋(검사합, 원래 길이, 압축 길이) + zlib으로 압축한 글이다.
/// 다루는 값은 색 번호(ACI 1~255)별 선두께 · 인쇄 색 · 농도. 나머지 항목은 회사 CTB가 모두 같은 값을 쓰므로
/// 쓸 때 그 값으로 적는다(선종류 31, 채움 73, 끝 4, 이음 5).
/// </summary>
public static class CtbFile
{
    private const string Header = "PIAFILEVERSION_2.0,CTBVER1,compress\r\npmzlibcodec";
    private const uint ColorType = 0xC3000000;
    private const uint ObjectColor = 0xFFFFFFFF;
    private const uint ObjectColor2 = 0xC3FFFFFF;
    private const int NamedColor = 4;

    /// <summary>AutoCAD의 선두께표는 27칸이다. 회사 기본 CTB(J_CTB_100)의 값.</summary>
    public static readonly IReadOnlyList<double> DefaultWeights = new[]
    {
        0, 0.01, 0.02, 0.05, 0.08, 0.1, 0.13, 0.15, 0.18, 0.2, 0.28, 0.3, 0.35, 0.4, 0.45, 0.5, 0.53,
        0.6, 0.65, 0.8, 0.9, 1, 1.06, 1.4, 1.58, 2, 2.11,
    };

    /// <summary>CTB 파일의 글(압축을 푼 것). 형식이 아니면 InvalidDataException.</summary>
    public static string Text(byte[] bytes)
    {
        var marker = Encoding.ASCII.GetBytes("pmzlibcodec");
        var at = IndexOf(bytes, marker);
        if (at < 0 || !Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 28)).Contains("CTBVER", StringComparison.Ordinal))
            throw new InvalidDataException("CTB 파일이 아닙니다(머리말이 없음).");
        var start = at + marker.Length + 12;
        if (start >= bytes.Length) throw new InvalidDataException("CTB 파일이 잘렸습니다.");
        try
        {
            using var input = new MemoryStream(bytes, start, bytes.Length - start);
            using var zlib = new ZLibStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            zlib.CopyTo(output);
            // 읽는 값은 모두 숫자다. 한글 설명이 섞여 있어도 줄 구조는 깨지지 않게 1바이트 글로 읽는다.
            return Encoding.Latin1.GetString(output.ToArray());
        }
        catch (InvalidDataException error)
        {
            throw new InvalidDataException("CTB 파일의 압축을 풀 수 없습니다.", error);
        }
    }

    /// <summary>색 번호 1~255의 펜. [0]이 1번.</summary>
    public static Pen[] ReadPens(byte[] bytes)
    {
        var lines = Text(bytes).Split('\n');
        var table = new Dictionary<int, double>();
        var fields = new Dictionary<int, Dictionary<string, string>>();
        var block = "";
        Dictionary<string, string>? style = null;
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd('\r', '\0');
            if (line.Length == 0) continue;
            if (line[0] != ' ' && line[0] != '}')
            {
                block = line.EndsWith('{') ? line[..^1] : "";
                continue;
            }
            if (line[0] == '}') { block = ""; continue; }
            if (block == "custom_lineweight_table")
            {
                // 값 뒤에 설명 글이 붙은 줄도 있다(" 7=0.25000000013 (…)"). 앞의 숫자만 읽는다.
                var m = Regex.Match(line, @"^ (\d+)=([0-9.]+)");
                if (m.Success) table[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)] = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            }
            else if (block == "plot_style")
            {
                var open = Regex.Match(line, @"^ (\d+)\{$");
                if (open.Success)
                {
                    style = new Dictionary<string, string>(StringComparer.Ordinal);
                    fields[int.Parse(open.Groups[1].Value, CultureInfo.InvariantCulture)] = style;
                }
                else if (line == " }") style = null;
                else if (style is not null)
                {
                    var eq = line.IndexOf('=');
                    if (eq > 0) style[line[..eq].Trim()] = line[(eq + 1)..].Trim();
                }
            }
        }

        var pens = new Pen[255];
        for (var aci = 1; aci <= 255; aci++)
        {
            if (!fields.TryGetValue(aci - 1, out var f)) throw new InvalidDataException($"CTB에 색 {aci}번이 없습니다.");
            long Number(string key, long fallback) =>
                f.TryGetValue(key, out var text) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? (long)value : fallback;
            var color = unchecked((uint)Number("color", -1));
            var policy = (int)Number("color_policy", 1);
            var weight = (int)Number("lineweight", 0);
            double? mm = null;
            if (weight > 0)
            {
                if (!table.TryGetValue(weight - 1, out var value)) throw new InvalidDataException($"CTB의 색 {aci}번이 선두께표에 없는 칸({weight})을 가리킵니다.");
                mm = Math.Round(value, 2);
            }
            var byObject = color == ObjectColor || (color == ObjectColor2 && (policy & NamedColor) == 0);
            pens[aci - 1] = new Pen
            {
                Mm = mm,
                Color = byObject ? null : Aci.ToHex((int)(color & 0xFFFFFF)),
                Screen = (int)Math.Clamp(Number("screen", 100), 0, 100),
            };
        }
        return pens;
    }

    /// <summary>CTB를 선두께표로 읽는다. 가장 흔한 펜이 기본값이 되고, 다른 것만 따로 적힌다.</summary>
    public static PenPreset Read(byte[] bytes, string id, string name, string source) =>
        PenPreset.FromPens(ReadPens(bytes), id, name, source);

    /// <summary>선두께표를 CTB 파일로 쓴다. 선두께 종류가 27가지를 넘으면 InvalidOperationException.</summary>
    public static byte[] Write(PenPreset preset)
    {
        var pens = Enumerable.Range(1, 255).Select(preset.PenFor).ToArray();
        var weights = WeightTable(pens);
        var text = new StringBuilder();
        text.Append("description=\"\n");
        text.Append("aci_table_available=TRUE\n");
        text.Append("scale_factor=1.0\n");
        text.Append("apply_factor=FALSE\n");
        text.Append("custom_lineweight_display_units=0\n");
        text.Append("aci_table{\n");
        for (var i = 0; i < 255; i++) text.Append(' ').Append(i).Append("=\"Color_").Append(i + 1).Append('\n');
        text.Append("}\n");
        text.Append("plot_style{\n");
        for (var i = 0; i < 255; i++)
        {
            var pen = pens[i];
            // 개체 색: -1. 지정 색: 0xC3RRGGBB에 "지정 색" 표시(4) + 디더링(1). 회사 CTB와 같은 적기.
            var color = pen.Color is null ? -1 : unchecked((int)(ColorType | (uint)Aci.ParseHex(pen.Color)));
            var weight = pen.Mm is null ? 0 : weights.IndexOf(Math.Round(pen.Mm.Value, 2)) + 1;
            text.Append(' ').Append(i).Append("{\n");
            text.Append("  name=\"Color_").Append(i + 1).Append('\n');
            text.Append("  localized_name=\"Color_").Append(i + 1).Append('\n');
            text.Append("  description=\"\n");
            text.Append("  color=").Append(color).Append('\n');
            text.Append("  mode_color=").Append(color).Append('\n');
            text.Append("  color_policy=").Append(pen.Color is null ? 1 : 1 | NamedColor).Append('\n');
            text.Append("  physical_pen_number=0\n");
            text.Append("  virtual_pen_number=0\n");
            text.Append("  screen=").Append(Math.Clamp(pen.Screen, 0, 100)).Append('\n');
            text.Append("  linepattern_size=0.5\n");
            text.Append("  linetype=31\n");
            text.Append("  adaptive_linetype=TRUE\n");
            text.Append("  lineweight=").Append(weight).Append('\n');
            text.Append("  fill_style=73\n");
            text.Append("  end_style=4\n");
            text.Append("  join_style=5\n");
            text.Append(" }\n");
        }
        text.Append("}\n");
        text.Append("custom_lineweight_table{\n");
        for (var i = 0; i < weights.Count; i++)
            text.Append(' ').Append(i).Append('=').Append(weights[i].ToString("0.0###", CultureInfo.InvariantCulture)).Append('\n');
        text.Append("}\n");
        text.Append('\0');

        var body = Encoding.ASCII.GetBytes(text.ToString());
        byte[] packed;
        using (var buffer = new MemoryStream())
        {
            using (var zlib = new ZLibStream(buffer, CompressionLevel.SmallestSize, leaveOpen: true)) zlib.Write(body, 0, body.Length);
            packed = buffer.ToArray();
        }
        using var file = new MemoryStream();
        using (var writer = new BinaryWriter(file, Encoding.ASCII, leaveOpen: true))
        {
            writer.Write(Encoding.ASCII.GetBytes(Header));
            // 검사합은 압축한 데이터의 adler32 (회사 CTB JOHO(A3)·JOHO_DTL에서 확인).
            writer.Write(Adler32(packed));
            writer.Write((uint)body.Length);
            writer.Write((uint)packed.Length);
            writer.Write(packed);
        }
        return file.ToArray();
    }

    /// <summary>
    /// 이 펜들을 담는 27칸짜리 선두께표(오름차순). 기본 표에 없는 두께는, 쓰지 않는 칸 가운데 가장 가까운 값의 자리를 대신 쓴다
    /// (AutoCAD의 "선가중치 편집"과 같은 방식).
    /// </summary>
    public static List<double> WeightTable(IEnumerable<Pen> pens)
    {
        var needed = pens.Where(p => p.Mm is not null).Select(p => Math.Round(p.Mm!.Value, 2)).Distinct().OrderBy(v => v).ToList();
        if (needed.Count > DefaultWeights.Count)
            throw new InvalidOperationException($"선두께 종류가 {needed.Count}가지입니다. CTB는 {DefaultWeights.Count}가지까지만 담을 수 있습니다.");
        var table = DefaultWeights.ToList();
        foreach (var value in needed.Where(v => !table.Contains(v)))
        {
            var spare = table.Where(t => !needed.Contains(t)).OrderBy(t => Math.Abs(t - value)).First();
            table[table.IndexOf(spare)] = value;
        }
        table.Sort();
        return table;
    }

    public static uint Adler32(byte[] data)
    {
        uint a = 1, b = 0;
        foreach (var value in data)
        {
            a = (a + value) % 65521;
            b = (b + a) % 65521;
        }
        return (b << 16) | a;
    }

    private static int IndexOf(byte[] data, byte[] pattern)
    {
        for (var i = 0; i + pattern.Length <= data.Length; i++)
        {
            var j = 0;
            while (j < pattern.Length && data[i + j] == pattern[j]) j++;
            if (j == pattern.Length) return i;
        }
        return -1;
    }
}

/// <summary>선두께표 고치기. 표준의 사본에 대고 쓴다(저장은 부르는 쪽이 한다).</summary>
public static class PresetEdit
{
    /// <summary>파일 이름이나 표시 이름에서 id를 만든다. 글자·숫자만 남기고 나머지는 '-'.</summary>
    public static string Slug(string name)
    {
        var text = new StringBuilder();
        foreach (var ch in name.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch)) text.Append(ch);
            else if (text.Length > 0 && text[^1] != '-') text.Append('-');
        }
        var slug = text.ToString().Trim('-');
        return slug.Length == 0 ? "ctb" : slug;
    }

    public static string UniqueId(Standard std, string wanted)
    {
        var id = wanted;
        for (var n = 2; std.FindPreset(id) is not null; n++) id = $"{wanted}-{n}";
        return id;
    }

    /// <summary>
    /// CTB 파일을 선두께표로 넣는다. 전에 같은 파일 이름으로 불러온 것이 있으면 그것을 바꾸고(내장 표는 바꾸지 않는다), 없으면 새로 넣는다.
    /// </summary>
    public static PenPreset Import(Standard std, Standard builtIn, byte[] bytes, string fileName, string? name = null)
    {
        var title = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(fileName) : name.Trim();
        var source = Path.GetFileName(fileName);
        var same = std.Presets.FirstOrDefault(p => builtIn.FindPreset(p.Id) is null && p.Source.Equals(source, StringComparison.OrdinalIgnoreCase));
        var preset = CtbFile.Read(bytes, same?.Id ?? UniqueId(std, Slug(title)), title, source);
        if (same is null) std.Presets.Add(preset);
        else std.Presets[std.Presets.IndexOf(same)] = preset;
        return preset;
    }

    public static PenPreset Duplicate(Standard std, string id, string? name = null)
    {
        var from = std.FindPreset(id) ?? throw new ArgumentException($"선두께표 '{id}'가 없습니다.");
        var copy = from.Clone();
        copy.Name = string.IsNullOrWhiteSpace(name) ? from.Name + " 사본" : name.Trim();
        copy.Id = UniqueId(std, Slug(copy.Name));
        copy.Source = string.IsNullOrEmpty(from.Source) ? from.Name : from.Source + " (고침)";
        std.Presets.Add(copy);
        return copy;
    }

    /// <summary>내장 표는 지울 수 없다(원래대로만 된다).</summary>
    public static void Remove(Standard std, Standard builtIn, string id)
    {
        var preset = std.FindPreset(id) ?? throw new ArgumentException($"선두께표 '{id}'가 없습니다.");
        if (builtIn.FindPreset(id) is not null) throw new InvalidOperationException($"'{preset.Name}'은 사내 표준 선두께표라 지울 수 없습니다. 원래대로 되돌릴 수는 있습니다.");
        std.Presets.Remove(preset);
    }

    /// <summary>내장 표를 처음 값으로 되돌린다.</summary>
    public static void Restore(Standard std, Standard builtIn, string id)
    {
        var preset = std.FindPreset(id) ?? throw new ArgumentException($"선두께표 '{id}'가 없습니다.");
        var original = builtIn.FindPreset(id) ?? throw new InvalidOperationException($"'{preset.Name}'은 불러오거나 복제한 표라 되돌릴 원본이 없습니다.");
        std.Presets[std.Presets.IndexOf(preset)] = original.Clone();
    }

    /// <summary>내장 표와 값이 다른가(불러오거나 복제한 표는 false).</summary>
    public static bool IsEdited(Standard builtIn, PenPreset preset)
    {
        var original = builtIn.FindPreset(preset.Id);
        if (original is null) return false;
        if (original.Name != preset.Name) return true;
        for (var aci = 1; aci <= 255; aci++)
            if (!PenPreset.Same(original.PenFor(aci), preset.PenFor(aci))) return true;
        return false;
    }
}
