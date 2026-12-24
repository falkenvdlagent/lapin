using System.Text.Json.Nodes;
using Lapin.Analysis.Design;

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
    static readonly string[] AlongOnly = ["held", "free", "free", "free", "free", "free"];

    static JsonObject Q(Fixture f, string q, JsonObject? a = null) => f.Session.Query($"analysis.{q}", a ?? [])!.AsObject();
    static double Num(JsonObject c, string name) => (double)c["values"]!.AsArray().Single(v => (string?)v!["name"] == name)!["value"]!;
    static JsonObject CalcOf(JsonObject member) => member["checks"]!.AsArray().Select(c => c!.AsObject()).Single(c => (string?)c["key"] == "concrete.deflectionCalc");

    /// <summary>
    /// A 400 × 600 mm concrete beam from x = 0 to <paramref name="length"/> along the storey, with a point support for each of the
    /// <paramref name="supports"/> (its x and its six dofs) and a permanent load (G1): 6 kN/m over its whole length, or with
    /// <paramref name="midspanPoint"/> 12 kN at its middle.
    /// </summary>
    static (Fixture F, string Beam, double Z) Beam(double length, bool midspanPoint, params (double X, string[] Dofs)[] supports)
    {
        var f = LoadCaseTests.F();
        f.Run("analysis.setOptions", new JsonObject { ["shells"] = "none" });
        var concrete = AnalysisRunTests.Concrete;
        var beamType = (string)f.Run("structure.createBeamType", new JsonObject
        {
            ["name"] = "B40x60", ["section"] = new JsonObject { ["kind"] = "rectangle", ["width"] = 0.4, ["depth"] = 0.6 }, ["material"] = concrete,
        })!["id"]!;
        var beam = (string)f.Run("structure.addBeam", new JsonObject { ["storeyId"] = f.Storey, ["x1"] = 0, ["y1"] = 0, ["x2"] = length, ["y2"] = 0, ["typeId"] = beamType })!["id"]!;
        f.Run("analysis.defaultCases", []);
        f.Run("material.setData", new JsonObject
        {
            ["id"] = f.Model.OfClass(Lapin.Model.IfcClass.Material).First(m => m.Name == concrete).Id,
            ["params"] = new JsonArray(new JsonObject { ["pset"] = "Pset_MaterialCommon", ["name"] = "MassDensity", ["value"] = 0 }),
        });
        var z = (double)NodeSupportTests.NodeOf(f, 0, 0)["at"]![2]!;
        foreach (var (x, dofs) in supports)
            f.Run("analysis.placeSupport", new JsonObject { ["at"] = new JsonArray(x, 0, z), ["dofs"] = new JsonArray(dofs.Select(s => (JsonNode)s).ToArray()) });
        if (midspanPoint)
            f.Run("analysis.addPointLoad", new JsonObject { ["storeyId"] = f.Storey, ["at"] = new JsonArray(length / 2, 0), ["z"] = z, ["value"] = 12, ["caseId"] = LoadCaseTests.IdOf(f, "G1") });
        else
            f.Run("analysis.addLineLoad", new JsonObject
            {
                ["storeyId"] = f.Storey, ["a"] = new JsonArray(0, 0), ["b"] = new JsonArray(length, 0), ["z"] = z, ["value"] = 6, ["caseId"] = LoadCaseTests.IdOf(f, "G1"),
            });
        return (f, beam, z);
    }

    /// <summary>The 24 m beam, 400 × 600 mm, without self weight, with its supports at 6 m and 18 m and the zoned variable line load.</summary>
    static (Fixture F, string Beam, string Storey, double Z) CantileverExample()
    {
        var (f, beam, z) = Beam(24, false, (6, Pin), (18, Pin));
        var qa = LoadCaseTests.IdOf(f, "Q-A");
        f.Run("analysis.updateCase", new JsonObject { ["id"] = qa, ["zoneGroup"] = new JsonArray("L", "C", "R") });
        foreach (var (zone, a, b) in new[] { ("L", 0.0, 6.0), ("C", 6.0, 18.0), ("R", 18.0, 24.0) })
            f.Run("analysis.addLineLoad", new JsonObject
            {
                ["storeyId"] = f.Storey, ["a"] = new JsonArray(a, 0), ["b"] = new JsonArray(b, 0), ["z"] = z, ["value"] = 10, ["caseId"] = qa, ["zone"] = zone,
            });
        return (f, beam, f.Storey, z);
    }

    /// <summary>
    /// The 24 m example with a joint at midspan (two 12 m beams, so the solver has a node at 12 m): the supports at 6 m and 18 m, the
    /// permanent 6 kN/m over the whole length, Q-A zoned L, C, R at 10 kN/m with ψ0 0.7, ψ1 0.5, ψ2 0.3, and one 15 kN point load in zone L
    /// at the tip (x = 0) and one in zone C at midspan (x = 12).
    /// </summary>
    static (Fixture F, double Z) ElasticExample()
    {
        var f = LoadCaseTests.F();
        f.Run("analysis.setOptions", new JsonObject { ["shells"] = "none" });
        // HA-30 is C30/37 (Ecm 33 GPa): with C25/30 (31 GPa) every displacement reads 6 % high, so the plan's values are not reached.
        var concrete = "Concrete C30/37";
        var beamType = (string)f.Run("structure.createBeamType", new JsonObject
        {
            ["name"] = "B40x60", ["section"] = new JsonObject { ["kind"] = "rectangle", ["width"] = 0.4, ["depth"] = 0.6 }, ["material"] = concrete,
        })!["id"]!;
        foreach (var (x1, x2) in new[] { (0.0, 12.0), (12.0, 24.0) })
            f.Run("structure.addBeam", new JsonObject { ["storeyId"] = f.Storey, ["x1"] = x1, ["y1"] = 0, ["x2"] = x2, ["y2"] = 0, ["typeId"] = beamType });
        f.Run("analysis.defaultCases", []);
        f.Run("material.setData", new JsonObject
        {
            ["id"] = f.Model.OfClass(Lapin.Model.IfcClass.Material).First(m => m.Name == concrete).Id,
            ["params"] = new JsonArray(new JsonObject { ["pset"] = "Pset_MaterialCommon", ["name"] = "MassDensity", ["value"] = 0 }),
        });
        var z = (double)NodeSupportTests.NodeOf(f, 0, 0)["at"]![2]!;
        foreach (var x in new[] { 6.0, 18.0 })
            f.Run("analysis.placeSupport", new JsonObject { ["at"] = new JsonArray(x, 0, z), ["dofs"] = new JsonArray(Pin.Select(s => (JsonNode)s).ToArray()) });
        f.Run("analysis.addLineLoad", new JsonObject
        {
            ["storeyId"] = f.Storey, ["a"] = new JsonArray(0, 0), ["b"] = new JsonArray(24, 0), ["z"] = z, ["value"] = 6, ["caseId"] = LoadCaseTests.IdOf(f, "G1"),
        });
        var qa = LoadCaseTests.IdOf(f, "Q-A");
        f.Run("analysis.updateCase", new JsonObject
        {
            ["id"] = qa, ["zoneGroup"] = new JsonArray("L", "C", "R"), ["zonePatterns"] = "all", ["psi"] = new JsonObject { ["0"] = 0.7, ["1"] = 0.5, ["2"] = 0.3 },
        });
        foreach (var (zone, a, b) in new[] { ("L", 0.0, 6.0), ("C", 6.0, 18.0), ("R", 18.0, 24.0) })
            f.Run("analysis.addLineLoad", new JsonObject
            {
                ["storeyId"] = f.Storey, ["a"] = new JsonArray(a, 0), ["b"] = new JsonArray(b, 0), ["z"] = z, ["value"] = 10, ["caseId"] = qa, ["zone"] = zone,
            });
        f.Run("analysis.addPointLoad", new JsonObject { ["storeyId"] = f.Storey, ["at"] = new JsonArray(0, 0), ["z"] = z, ["value"] = 15, ["caseId"] = qa, ["zone"] = "L" });
        f.Run("analysis.addPointLoad", new JsonObject { ["storeyId"] = f.Storey, ["at"] = new JsonArray(12, 0), ["z"] = z, ["value"] = 15, ["caseId"] = qa, ["zone"] = "C" });
        return (f, z);
    }

    /// <summary>The vertical displacement in mm of the node at <paramref name="x"/> under one combination.</summary>
    static double NodeDz(Fixture f, string combination, double x)
    {
        var r = f.Session.Query("analysis.results", new JsonObject { ["combination"] = combination })!.AsObject();
        var node = r["nodes"]!.AsArray().Select(n => n!.AsObject()).Single(n => Math.Abs((double)n["at"]![0]! - x) < 1e-6);
        return (double)node["d"]![2]! * 1000;
    }

    /// <summary>
    /// The plan's elastic values (LAPI-97's record: elastic frame displacements, not EN 1992-1-1 7.4.3 outputs): the tip is −21.14 mm and
    /// the midspan −2.73 mm, each under its own quasi-permanent arrangement: the left cantilever loaded with its tip load (slsq/Q-A:L), and
    /// the span loaded with its midspan load (slsq/Q-A:C). Each value is asserted within 0.1 mm of the plan's.
    /// </summary>
    [Fact]
    public void The_plan_elastic_tip_and_midspan_come_from_their_own_quasi_permanent_arrangements()
    {
        var (f, _) = ElasticExample();
        var qa = LoadCaseTests.IdOf(f, "Q-A");
        var tip = NodeDz(f, $"slsq/{qa}:L", 0);
        var mid = NodeDz(f, $"slsq/{qa}:C", 12);
        Assert.True(Math.Abs(tip - -21.14) <= 0.1, $"tip {tip} mm against the plan's −21.14 mm");
        Assert.True(Math.Abs(mid - -2.73) <= 0.1, $"midspan {mid} mm against the plan's −2.73 mm");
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

    /// <summary>
    /// A uniform load: the split bar's deflection is within 1 % of the whole beam's. The solver's sampling (21 points a member) leaves
    /// about 0.3 % here; a split bar that used its first piece's bars instead is about 10 % off (56.5 mm against 51.4 mm), so this case fails if the shared steel breaks.
    /// </summary>
    [Fact]
    public void A_uniformly_loaded_12_m_beam_split_at_joints_it_carries_is_within_one_percent_of_the_whole_beam()
    {
        var (whole, wholeBeam, _) = Beam(12, false, (0, Pin), (12, Pin));
        var wholeW = Num(CalcOf(Q(whole, "check", new JsonObject { ["id"] = wholeBeam })["members"]!.AsArray().Select(m => m!.AsObject()).Single()), "w");
        var (split, splitBeam, _) = Beam(12, false, (0, Pin), (4, AlongOnly), (8, AlongOnly), (12, Pin));
        var calcs = Q(split, "check", new JsonObject { ["id"] = splitBeam })["members"]!.AsArray().Select(m => CalcOf(m!.AsObject())).ToList();
        Assert.Equal(3, calcs.Count);
        foreach (var c in calcs)
        {
            Assert.True((bool)c["done"]!, c.ToJsonString());
            Assert.True(Math.Abs(Num(c, "w") - wholeW) <= 0.01 * wholeW, $"w {Num(c, "w")} mm against the whole beam's {wholeW} mm");
        }
    }

    /// <summary>
    /// The oracle: a 12 m simply supported beam with 12 kN at midspan, whole and split into three pieces at two joints. Those joints are
    /// supports that hold the beam only along its axis, so the vertical line runs through them (a placed support of two members,
    /// <c>JointCarries</c>), and the bar's deflection over its two pins must be the whole beam's to 1e-6 m. The point load is what makes it
    /// exact: its moment is linear on each side of midspan, and the solver samples each member at 21 points (L/20 and its extremes), with the
    /// load point among them in both runs, so both read the same curvature.
    /// </summary>
    [Fact]
    public void A_12_m_beam_split_at_joints_it_carries_has_the_deflection_of_the_whole_beam()
    {
        var (whole, wholeBeam, _) = Beam(12, true, (0, Pin), (12, Pin));
        var wholeCalc = CalcOf(Q(whole, "check", new JsonObject { ["id"] = wholeBeam })["members"]!.AsArray().Select(m => m!.AsObject()).Single());
        Assert.True((bool)wholeCalc["done"]!, wholeCalc.ToJsonString());

        var (split, splitBeam, _) = Beam(12, true, (0, Pin), (4, AlongOnly), (8, AlongOnly), (12, Pin));
        var pieces = Q(split, "check", new JsonObject { ["id"] = splitBeam })["members"]!.AsArray().Select(m => m!.AsObject()).ToList();
        Assert.Equal(3, pieces.Count);
        var calcs = pieces.Select(CalcOf).ToList();
        Assert.All(calcs, c => Assert.True((bool)c["done"]!, c.ToJsonString()));
        Assert.Equal(12, Num(wholeCalc, "L"), 9);
        Assert.Equal(12, Num(calcs[0], "L"), 9);
        // The values are in mm: 1e-6 m is 1e-3 mm.
        foreach (var c in calcs)
        {
            Assert.True(Math.Abs(Num(wholeCalc, "w") - Num(c, "w")) <= 1e-3, $"w {Num(c, "w")} against the whole beam's {Num(wholeCalc, "w")}");
            Assert.True(Math.Abs(-Num(c, "w midspan") - Num(wholeCalc, "w")) <= 1e-3, c.ToJsonString());
        }
    }

    /// <summary>
    /// A constant curvature κ between two supports is the parabola κ (x − s1)(x − s2)/2 (the second integral with both ends at zero), and
    /// a constant curvature over a whole span is κ x (x − l)/2: the integration's own closed form, at a grid point exactly.
    /// </summary>
    [Fact]
    public void Constant_curvature_between_supports_is_the_parabola_through_them()
    {
        const double kappa = 2e-6;
        const int n = 400;
        var span = ConcreteDesign.DeflectionBetweenSupports(_ => kappa, 10, 0, 10, n);
        Assert.Equal(0, span[0], 12);
        Assert.Equal(0, span[n], 12);
        Assert.Equal(-kappa * 10 * 10 / 8, span[n / 2], 12);

        var between = ConcreteDesign.DeflectionBetweenSupports(_ => kappa, 10, 2, 8, n);
        Assert.Equal(0, between[n / 5], 12);
        Assert.Equal(0, between[4 * n / 5], 12);
        Assert.Equal(kappa / 2 * (5 - 2) * (5 - 8), between[n / 2], 12);
    }

    /// <summary>
    /// A 12 m beam pinned at both ends and crossed at 6 m by a member standing across it, which the analysis cuts at that node. The node
    /// is held by nothing along the beam, so the joint carries no line and the split pieces keep their refusal, as before pieces were
    /// integrated over the bar (a column over a middle support takes this form).
    /// </summary>
    [Fact]
    public void A_bar_split_at_a_column_like_joint_stays_not_verified()
    {
        var (f, beam, z) = Beam(12, false, (0, Pin), (12, Pin));
        var crossType = (string)f.Run("structure.createBeamType", new JsonObject
        {
            ["name"] = "Cross", ["section"] = new JsonObject { ["kind"] = "rectangle", ["width"] = 0.3, ["depth"] = 0.3 }, ["material"] = AnalysisRunTests.Concrete,
        })!["id"]!;
        f.Run("structure.addBeam", new JsonObject { ["storeyId"] = f.Storey, ["x1"] = 6, ["y1"] = -2, ["x2"] = 6, ["y2"] = 2, ["typeId"] = crossType });
        var pieces = Q(f, "check", new JsonObject { ["id"] = beam })["members"]!.AsArray().Select(m => m!.AsObject()).ToList();
        Assert.Equal(2, pieces.Count);
        foreach (var c in pieces.Select(CalcOf))
        {
            Assert.False((bool)c["done"]!, c.ToJsonString());
            Assert.Contains("split into pieces", (string)c["note"]!);
        }
    }
}
