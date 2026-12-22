using System.Text.Json.Nodes;

namespace Lapin.Engine.Tests;

/// <summary>
/// A split bar's calculated deflection (EN 1992-1-1 7.4.3, 7.4.1; docs/plan-fem.md §12.3): the 24 m cantilever example of LAPI-104 (its
/// beam cut at supports 6 m and 18 m from its left end, so a 6 m cantilever each side and a 12 m span), a 400 × 600 mm concrete beam
/// under a permanent line load and the zoned variable line load of <see cref="SupportAlongBeamTests"/>. Its pieces are the three
/// members the analysis cuts; the row each carries is the whole bar's, integrated over the bar with the supports as the reference line.
/// </summary>
public class SplitBeamDeflectionTests
{
    static readonly string[] Pin = ["held", "held", "held", "held", "free", "free"];

    static JsonObject Q(Fixture f, string q, JsonObject? a = null) => f.Session.Query($"analysis.{q}", a ?? [])!.AsObject();
    static double Num(JsonObject c, string name) => (double)c["values"]!.AsArray().Single(v => (string?)v!["name"] == name)!["value"]!;
    static JsonObject CalcOf(JsonObject member) => member["checks"]!.AsArray().Select(c => c!.AsObject()).Single(c => (string?)c["key"] == "concrete.deflectionCalc");

    /// <summary>The 24 m beam, 400 × 600 mm, without self weight, with its supports at 6 m and 18 m and the zoned variable line load.</summary>
    static (Fixture F, string Beam, string Storey, double Z) CantileverExample()
    {
        var f = LoadCaseTests.F();
        f.Run("analysis.setOptions", new JsonObject { ["shells"] = "none" });
        var concrete = AnalysisRunTests.Concrete;
        var beamType = (string)f.Run("structure.createBeamType", new JsonObject
        {
            ["name"] = "B40x60", ["section"] = new JsonObject { ["kind"] = "rectangle", ["width"] = 0.4, ["depth"] = 0.6 }, ["material"] = concrete,
        })!["id"]!;
        var beam = (string)f.Run("structure.addBeam", new JsonObject { ["storeyId"] = f.Storey, ["x1"] = 0, ["y1"] = 0, ["x2"] = 24, ["y2"] = 0, ["typeId"] = beamType })!["id"]!;
        f.Run("analysis.defaultCases", []);
        f.Run("material.setData", new JsonObject
        {
            ["id"] = f.Model.OfClass(Lapin.Model.IfcClass.Material).First(m => m.Name == concrete).Id,
            ["params"] = new JsonArray(new JsonObject { ["pset"] = "Pset_MaterialCommon", ["name"] = "MassDensity", ["value"] = 0 }),
        });
        var z = (double)NodeSupportTests.NodeOf(f, 0, 0)["at"]![2]!;
        foreach (var x in new[] { 6.0, 18.0 })
            f.Run("analysis.placeSupport", new JsonObject { ["at"] = new JsonArray(x, 0, z), ["dofs"] = new JsonArray(Pin.Select(s => (JsonNode)s).ToArray()) });
        var qa = LoadCaseTests.IdOf(f, "Q-A");
        f.Run("analysis.updateCase", new JsonObject { ["id"] = qa, ["zoneGroup"] = new JsonArray("L", "C", "R") });
        foreach (var (zone, a, b) in new[] { ("L", 0.0, 6.0), ("C", 6.0, 18.0), ("R", 18.0, 24.0) })
            f.Run("analysis.addLineLoad", new JsonObject
            {
                ["storeyId"] = f.Storey, ["a"] = new JsonArray(a, 0), ["b"] = new JsonArray(b, 0), ["z"] = z, ["value"] = 10, ["caseId"] = qa, ["zone"] = zone,
            });
        f.Run("analysis.addLineLoad", new JsonObject
        {
            ["storeyId"] = f.Storey, ["a"] = new JsonArray(0, 0), ["b"] = new JsonArray(24, 0), ["z"] = z, ["value"] = 6, ["caseId"] = LoadCaseTests.IdOf(f, "G1"),
        });
        return (f, beam, f.Storey, z);
    }

    [Fact]
    public void Cantilever_example_split_into_three_pieces_completes_its_deflection_over_the_whole_bar()
    {
        var (f, beam, _, _) = CantileverExample();
        var pieces = Q(f, "check", new JsonObject { ["id"] = beam })["members"]!.AsArray().Select(m => m!.AsObject()).ToList();
        Assert.Equal(3, pieces.Count);
        var calcs = pieces.Select(CalcOf).ToList();
        Assert.All(calcs, c => Assert.True((bool)c["done"]!, c.ToJsonString()));
    }
}
