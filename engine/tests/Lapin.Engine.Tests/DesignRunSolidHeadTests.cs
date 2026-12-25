using System.Text.Json.Nodes;

namespace Lapin.Engine.Tests;

/// <summary>
/// A waffle floor drawn as its parts, as a CYPE-style IFC brings it: a 5 cm topping over the whole floor, a 25 cm solid head at
/// each column as its own slab under it, ribs ending on the heads and a beam round the edge. The punching check at a column
/// reads the head with its topping, not the topping alone (GitHub #120: the waffle floor of its reference house).
/// </summary>
public class DesignRunSolidHeadTests
{
    const double Topping = 0.05, Head = 0.25, Column = 0.2, Q = 5, Length = 12, Width = 10;

    sealed record Floor(Fixture F, string Topping, Dictionary<string, string> Heads);

    /// <summary>12 × 10 m on nine 20 × 20 columns at x 0.1, 6, 11.9 and y 0.1, 5, 9.9; P5 is the middle one, its head <paramref name="interior"/> on a side.</summary>
    static Floor Waffle(double interior = 2.0)
    {
        var f = LoadCaseTests.F(rebar: true);
        var ground = f.Storey;
        var first = (string)f.Run("storey.create", new JsonObject { ["name"] = "First floor", ["elevation"] = 3.0, ["height"] = 3.0 })!["id"]!;
        string Id(string command, JsonObject args) => (string)f.Run(command, args)!["id"]!;
        JsonObject Rectangle(double width, double depth) => new() { ["kind"] = "rectangle", ["width"] = width, ["depth"] = depth };
        var column = Id("structure.createColumnType", new JsonObject { ["name"] = "C20x20", ["section"] = Rectangle(Column, Column), ["material"] = AnalysisRunTests.Concrete });
        var edge = Id("structure.createBeamType", new JsonObject { ["name"] = "Edge 20x25", ["section"] = Rectangle(0.2, Head), ["material"] = AnalysisRunTests.Concrete });
        var rib = Id("structure.createBeamType", new JsonObject { ["name"] = "Rib 12x25", ["section"] = Rectangle(0.12, Head), ["material"] = AnalysisRunTests.Concrete });
        string SlabType(string name, double thickness) => Id("architecture.createSlabType", new JsonObject
        {
            ["name"] = name, ["layers"] = new JsonArray(new JsonObject { ["material"] = AnalysisRunTests.Concrete, ["thickness"] = thickness, ["core"] = true }),
        });
        var toppingType = SlabType("Topping 5", Topping);
        var headType = SlabType("Solid head 25", Head);

        var topping = Id("architecture.addSlab", new JsonObject { ["storeyId"] = first, ["points"] = AnalysisRunTests.Rect(0, 0, Length, Width), ["typeId"] = toppingType });
        var heads = new Dictionary<string, string>();
        double[] xs = [0.1, 6, 11.9], ys = [0.1, 5, 9.9];
        for (var j = 0; j < 3; j++)
            for (var i = 0; i < 3; i++)
            {
                var (x, y, n) = (xs[i], ys[j], j * 3 + i + 1);
                var reach = n == 5 ? interior / 2 : 1.0;
                // A head stops at the edge beam's inner face, 0.2 m in from the floor's edge.
                var (x0, x1) = (Math.Max(0.2, x - reach), Math.Min(Length - 0.2, x + reach));
                var (y0, y1) = (Math.Max(0.2, y - reach), Math.Min(Width - 0.2, y + reach));
                heads[$"P{n}"] = Id("architecture.addSlab", new JsonObject { ["storeyId"] = first, ["points"] = AnalysisRunTests.Rect(x0, y0, x1, y1), ["typeId"] = headType, ["offset"] = -Topping });
                f.Run("structure.addColumn", new JsonObject { ["storeyId"] = ground, ["x"] = x, ["y"] = y, ["typeId"] = column, ["height"] = 3.0 - Topping - Head });
                f.Run("structure.addColumn", new JsonObject { ["storeyId"] = first, ["x"] = x, ["y"] = y, ["typeId"] = column });
                f.Run("structure.addPadFooting", new JsonObject { ["storeyId"] = ground, ["x"] = x, ["y"] = y });
            }
        void Beam(string type, double x1, double y1, double x2, double y2) => f.Run("structure.addBeam",
            new JsonObject { ["storeyId"] = ground, ["x1"] = x1, ["y1"] = y1, ["x2"] = x2, ["y2"] = y2, ["typeId"] = type, ["topOffset"] = -Topping });
        foreach (var y in new[] { 0.1, 9.9 }) Beam(edge, 0.1, y, 11.9, y);
        foreach (var x in new[] { 0.1, 11.9 }) Beam(edge, x, 0.1, x, 9.9);
        // Ribs from head to head, the two lines each way that meet P5's.
        var half = interior / 2;
        foreach (var y in new[] { 4.8, 5.2 })
        {
            Beam(rib, 1.1, y, 6 - half, y);
            Beam(rib, 6 + half, y, 10.9, y);
        }
        foreach (var x in new[] { 5.8, 6.2 })
        {
            Beam(rib, x, 1.0, x, 5 - half);
            Beam(rib, x, 5 + half, x, 9.0);
        }
        f.Run("analysis.defaultCases", []);
        f.Run("analysis.addAreaLoad", new JsonObject { ["storeyId"] = first, ["points"] = AnalysisRunTests.Rect(0, 0, Length, Width), ["value"] = Q });
        var run = AnalysisRunTests.Run(f);
        Assert.True((bool)run["ok"]!, run["mechanism"]?.ToJsonString());
        return new Floor(f, topping, heads);
    }

    static JsonObject Surface(Floor floor, string slab) =>
        floor.F.Session.Query("analysis.check", new JsonObject { ["id"] = slab })!["surfaces"]!.AsArray()[0]!.AsObject();

    /// <summary>The punching rows a slab's surface lists. A head holds one column, and the topping none that is not in a head.</summary>
    static List<JsonObject> Punching(Floor floor, string slab) => Surface(floor, slab)["checks"]!.AsArray().Select(c => c!.AsObject())
        .Where(c => ((string)c["key"]!).StartsWith("concrete.punching", StringComparison.Ordinal)).ToList();

    static double Val(JsonObject check, string name) => (double)check["values"]!.AsArray().First(v => (string?)v!["name"] == name)!["value"]!;

    /// <summary>T1 and T2 of Ø16 at 150 mm on a head, at the project's 25 mm cover.</summary>
    static void TopBars(Floor floor, string head)
    {
        floor.F.Run("rebar.addSet", new JsonObject { ["host"] = head, ["layer"] = "T1", ["angle"] = 0, ["diameter"] = 0.016, ["step"] = 0.15 });
        floor.F.Run("rebar.addSet", new JsonObject { ["host"] = head, ["layer"] = "T2", ["angle"] = 90, ["diameter"] = 0.016, ["step"] = 0.15 });
    }

    [Fact]
    public void The_punching_check_at_a_waffle_column_reads_the_solid_head_with_its_topping()
    {
        var floor = Waffle();
        var p5 = floor.Heads["P5"];
        TopBars(floor, p5);
        Assert.Empty(Punching(floor, floor.Topping));
        var check = Assert.Single(Punching(floor, p5));
        // The head's Ø16 bars lie 25 mm under its own top face, which the 50 mm topping covers: x 50 + 25 + 8 = 83 mm and y, on
        // T1's bars, 99 mm below the floor's top, so d = 300 − 91 = 209 mm.
        Assert.Equal(0.209, Val(check, "d"), 4);
        Assert.Equal(4 * Column + 4 * Math.PI * 0.209, Val(check, "u1"), 4);
        // The middle column of two spans each way takes more than a quarter of the imposed load alone, which it only does when
        // the floor, the columns under it and the columns over it are one structure.
        Assert.True(Val(check, "VEd") > 1.5 * Q * Length * Width / 4, $"VEd {Val(check, "VEd")} kN");
    }

    [Fact]
    public void The_floor_under_the_heads_is_meshed_once_and_weighs_what_its_parts_weigh()
    {
        var floor = Waffle();
        var contours = floor.F.Session.Query("analysis.contours", new JsonObject { ["case"] = LoadCaseTests.IdOf(floor.F, "Q-A"), ["quantity"] = "w" })!;
        var volume = 0.0;
        foreach (var s in contours["surfaces"]!.AsArray())
        {
            var (at, faces) = (s!["positions"]!.AsArray(), s["faces"]!.AsArray());
            double X(int face, int corner) => (double)at[3 * (int)faces[4 * face + corner % 4]!]!;
            double Y(int face, int corner) => (double)at[3 * (int)faces[4 * face + corner % 4]! + 1]!;
            for (var face = 0; face < faces.Count / 4; face++)
                volume += (double)s["thickness"]! * Math.Abs(Enumerable.Range(0, 4).Sum(c => X(face, c) * Y(face, c + 1) - X(face, c + 1) * Y(face, c))) / 2;
        }
        // As analysed the floor runs to its corner columns' axes, 11.8 × 9.8 m, and so do the heads at its edges: 4 m² at P5,
        // 2 × 1 at each edge column and 1 × 1 at each corner make 16 m². A head's 0.30 m has the topping over it, so the
        // parts weigh the floor's 50 mm once over all of it and the heads' 0.25 m.
        Assert.Equal(Topping * (Length - Column) * (Width - Column) + Head * 16, volume, 2);
    }

    [Theory]
    [InlineData("wall")]
    [InlineData("beam")]
    public void A_head_drawn_up_to_the_face_of_a_wall_or_a_beam_runs_to_its_axis(string support)
    {
        // P5's head ends at y = 6; a 200 mm wall or beam under the floor has its face there and its axis 0.1 m beyond, as
        // beside the stair of #120's reference house.
        var floor = Waffle();
        JsonObject Concrete200() => new() { ["material"] = AnalysisRunTests.Concrete, ["thickness"] = 0.2, ["core"] = true };
        string Id(string command, JsonObject args) => (string)floor.F.Run(command, args)!["id"]!;
        if (support == "wall")
            floor.F.Wall(5, 6.1, 7, 6.1, Id("architecture.createWallType", new JsonObject { ["name"] = "Wall 200", ["layers"] = new JsonArray(Concrete200()) }));
        else
        {
            var type = Id("structure.createBeamType", new JsonObject { ["name"] = "Stair 20x25", ["section"] = new JsonObject { ["kind"] = "rectangle", ["width"] = 0.2, ["depth"] = Head }, ["material"] = AnalysisRunTests.Concrete });
            floor.F.Run("structure.addBeam", new JsonObject { ["storeyId"] = floor.F.Storey, ["x1"] = 5, ["y1"] = 6.1, ["x2"] = 7, ["y2"] = 6.1, ["typeId"] = type, ["topOffset"] = -Topping });
        }
        var contours = floor.F.Session.Query("analysis.contours", new JsonObject { ["case"] = LoadCaseTests.IdOf(floor.F, "Q-A"), ["quantity"] = "w" })!;
        var at = contours["surfaces"]!.AsArray().Single(s => (string?)s!["sourceId"] == floor.Heads["P5"])!["positions"]!.AsArray();
        var side = Enumerable.Range(0, at.Count / 3).Where(i => Math.Abs((double)at[3 * i + 1]! - 6.1) < 1e-3).Select(i => (double)at[3 * i]!).ToList();
        // The head's whole 2 m side stands on the support's axis.
        Assert.NotEmpty(side);
        Assert.Equal(2.0, side.Max() - side.Min(), 3);
    }

    [Fact]
    public void A_column_at_the_floors_edge_is_checked_once_in_its_head_as_an_edge_column()
    {
        var floor = Waffle();
        var p2 = floor.Heads["P2"];
        TopBars(floor, p2);
        Assert.Empty(Punching(floor, floor.Topping));
        var check = Assert.Single(Punching(floor, p2));
        // The head stops at the edge beam's face, but the floor ends flush with the column: c1 = c2 = 0.2 m, u0 = c2 + 2c1
        // and u1 = c2 + 2c1 + 2πd (6.4.2(4), Figure 6.15).
        Assert.Equal(0.209, Val(check, "d"), 4);
        Assert.Equal(3 * Column, Val(check, "u0"), 4);
        Assert.Equal(3 * Column + 2 * Math.PI * 0.209, Val(check, "u1"), 4);
    }

    [Fact]
    public void A_head_that_ends_within_2d_of_its_column_is_named_and_gets_no_passing_row()
    {
        // 0.6 m square: it reaches 0.2 m past the column's face, under 2d = 0.42 m, so the control perimeter runs into the
        // topping (6.4.2(8)-(11)).
        var floor = Waffle(interior: 0.6);
        var p5 = floor.Heads["P5"];
        TopBars(floor, p5);
        Assert.Empty(Punching(floor, floor.Topping));
        Assert.Empty(Punching(floor, p5));
        Assert.Contains(Surface(floor, p5)["notes"]!.AsArray(), n => ((string)n!).Contains("the solid head ends within 2d of it", StringComparison.Ordinal));
    }
}
