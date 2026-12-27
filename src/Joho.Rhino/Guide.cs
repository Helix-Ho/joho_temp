namespace Joho;

/// <summary>
/// 플러그인에 넣어 둔 안내문(저장소의 guide/*.md). JOHO의 도구를 쓰는 방법을 사람과 AI에게 설명한다.
/// 파일의 첫 줄 '# 제목', 둘째 문단이 한 줄 요약이다. 파일 이름 앞의 숫자는 순서다(주제 id에서는 뺀다).
/// 어느 도구의 주제인지는 숫자를 뺀 이름의 앞머리가 정한다(McpRegistry.SetOf).
/// </summary>
public static class Guide
{
    public sealed record Topic(string Id, string Title, string About, string Resource);

    private const string Prefix = "Joho.Guide.";

    public static IReadOnlyList<Topic> Topics()
    {
        var assembly = typeof(Guide).Assembly;
        var topics = new List<Topic>();
        foreach (var resource in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)).OrderBy(n => n, StringComparer.Ordinal))
        {
            var name = resource[Prefix.Length..^".md".Length];
            var id = name.Contains('-') && char.IsDigit(name[0]) ? name[(name.IndexOf('-') + 1)..] : name;
            var lines = Text(resource).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            var title = lines.FirstOrDefault(l => l.StartsWith("# ", StringComparison.Ordinal))?[2..] ?? id;
            var about = lines.FirstOrDefault(l => !l.StartsWith('#')) ?? "";
            topics.Add(new Topic(id, title, about, resource));
        }
        return topics;
    }

    public static string Read(string topic)
    {
        var topics = Topics();
        var found = topics.FirstOrDefault(t => t.Id.Equals(topic.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"없는 주제 '{topic}'. 있는 주제: {string.Join(", ", topics.Select(t => t.Id))}");
        return Text(found.Resource);
    }

    private static string Text(string resource)
    {
        using var stream = typeof(Guide).Assembly.GetManifestResourceStream(resource) ?? throw new InvalidOperationException("안내문이 없습니다: " + resource);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
