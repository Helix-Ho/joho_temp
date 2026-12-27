namespace Joho.Site.Checks;

/// <summary>꾸민 도형(AHA 0.1.1의 topo/checks/fixtures 가운데 쓰는 것).</summary>
internal static class FixtureData
{
    internal static string PathFor(string name) => Path.Combine(AppContext.BaseDirectory, "Site", "Engine", "fixtures", name);

    internal static System.Text.Json.JsonElement Witness(string name)
    {
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(PathFor("witnesses.json")));
        return document.RootElement.GetProperty(name).Clone();
    }
}
