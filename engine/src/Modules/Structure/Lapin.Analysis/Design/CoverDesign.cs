using System.Text.Json.Nodes;

namespace Lapin.Analysis.Design;

/// <summary>
/// The nominal cover of EN 1992-1-1 4.4.1 (docs/plan-fem.md §12.14): cnom = cmin + Δcdev (eq. 4.1), with
/// cmin = max(cmin,b; cmin,dur; 10 mm) (eq. 4.2). cmin,b is the bar's diameter (Table 4.2) and 5 mm more over a 32 mm aggregate
/// (4.4.1.2(3)). cmin,dur is Table 4.4N's by the exposure class and the structural class of Table 4.3N, the Código Estructural's
/// by cement and fck (<see cref="CementDurability"/>) where the profile says so, or the value the project gives (BS 8500-1's table
/// of the UK annex is not held). Δcdev is the NDP's 10 mm, less where the execution is controlled (4.4.1.3(3) and (4)). Concrete
/// cast on the ground has a further floor of cmin (4.4.1.3(4)) and Spain's annex one of cnom by the aggregate. Fire resistance is
/// a further minimum (4.4.1.2(1)) and is not read here. Lengths are metres; the profile's NDPs are millimetres.
/// </summary>
public static class CoverDesign
{
    /// <summary>The project's <c>coverFrom</c> choices: its own <c>cover</c> (the default, as before) or the cover this class works out.</summary>
    public static readonly string[] Sources = ["setting", "design"];
    /// <summary>The execution control that sets Δcdev (4.4.1.3): ordinary, in situ under a quality system that measures the cover, precast under accurate measurement that rejects members out of tolerance.</summary>
    public static readonly string[] Controls = ["normal", "inSitu", "precast"];
    /// <summary>Whether the concrete's production has the special quality control that lowers the structural class by one (Table 4.3N).</summary>
    public static readonly string[] Qualities = ["normal", "special"];

    /// <summary>The project's <c>cement</c> as the Código Estructural's cover tables group it; the first, the default, never reads less cover than another.</summary>
    public static readonly string[] Cements = ["other", "cemI", "iiBsBp", "blended"];
    /// <summary>What the footings are cast on (<c>footingCastOn</c>): their own <c>footingCover</c> stands (the default), or 4.4.1.3(4)'s prepared ground or soil.</summary>
    public static readonly string[] CastOns = ["setting", "blinding", "soil"];

    public const string CementKey = "cement";
    public const string CastOnKey = "footingCastOn";
    public const string SourceKey = "coverFrom";
    public const string ControlKey = "coverControl";
    public const string QualityKey = "concreteQuality";

    /// <summary>The step cnom is specified in: the next 5 mm up (the JRC's and the Concrete Centre's practice; EN 1992-1-1 fixes none).</summary>
    public const double Step = 0.005;

    /// <summary>Table 4.4N's columns by exposure class: X0, XC1, XC2 and XC3, XC4, XD1 and XS1, XD2 and XS2, XD3 and XS3. XA has none.</summary>
    static int DurabilityColumn(string exposure) => exposure switch
    {
        "X0" => 0, "XC1" => 1, "XC2" or "XC3" => 2, "XC4" => 3, "XD1" or "XS1" => 4, "XD2" or "XS2" => 5, "XD3" or "XS3" => 6, _ => -1,
    };

    /// <summary>Table 4.3N's columns (X0, XC1, XC2 and XC3, XC4, XD1, XD2 and XS1, XD3 and XS2 and XS3), which group XS1 with XD2, not with XD1.</summary>
    static int ClassColumn(string exposure) => exposure switch
    {
        "X0" => 0, "XC1" => 1, "XC2" or "XC3" => 2, "XC4" => 3, "XD1" => 4, "XD2" or "XS1" => 5, "XD3" or "XS2" or "XS3" => 6, _ => -1,
    };

    /// <summary>Table 4.3N: the strength class (fck, MPa) at and over which the structural class is lowered by one, by <see cref="ClassColumn"/>.</summary>
    static readonly double[] StrengthLowering = [30, 30, 35, 40, 40, 40, 45];

    /// <summary>Table 4.4N: cmin,dur (mm) by structural class S1 to S6 (rows) and <see cref="DurabilityColumn"/>.</summary>
    static readonly int[][] DurabilityMm =
    [
        [10, 10, 10, 15, 20, 25, 30],
        [10, 10, 15, 20, 25, 30, 35],
        [10, 10, 20, 25, 30, 35, 40],
        [10, 15, 25, 30, 35, 40, 45],
        [15, 20, 30, 35, 40, 45, 50],
        [20, 25, 35, 40, 45, 50, 55],
    ];

    /// <summary>
    /// Table 44.2.1.1.b of the Código Estructural (chlorides, reinforced concrete): cmin,dur (mm) by cement group (rows:
    /// <c>blended</c>, <c>iiBsBp</c>, the rest), for 50 and 100 years, in XS1, XS2, XS3 and XD1 to XD3. 0 is the table's asterisk:
    /// a cover so large that it asks for a study of its own instead.
    /// </summary>
    static readonly int[][][] ChlorideMm =
    [
        [[25, 30, 45, 35], [30, 35, 50, 40]],
        [[30, 35, 65, 40], [35, 40, 70, 45]],
        [[40, 45, 0, 0], [65, 0, 0, 0]],
    ];

    /// <summary>
    /// Table 44.2.1.1.a of the Código Estructural (carbonation): cmin,dur (mm) by row (X0; XC1 to XC3 with CEM I; the same with
    /// other cements or additions; XC4 with CEM I; XC4 with others), for 50 and 100 years, each at 25 ≤ fck &lt; 40 and fck ≥ 40.
    /// </summary>
    static readonly int[][][] CarbonationMm =
    [
        [[15, 15], [25, 25]],
        [[15, 10], [25, 20]],
        [[20, 15], [30, 25]],
        [[20, 15], [30, 25]],
        [[25, 20], [35, 30]],
    ];

    /// <summary>
    /// cmin,dur (m) by cement and fck from the Código Estructural: Tables 44.2.1.1.a and b, whose 50-year columns are Tables 4.1.3.a
    /// and b of the Ministry's guide, and Table 44.4 for XA1. A working life over 50 years reads the 100-year column. With a cover,
    /// <c>Text</c> names the row it was read from; with none, it says why.
    /// </summary>
    public static (double? Cover, string Text) CementDurability(string exposureClass, string cement, double fckMpa, double workingLifeYears)
    {
        var exposure = Norm(exposureClass);
        if (workingLifeYears > 100)
            return (null, $"The Código Estructural's tables give working lives of 50 and 100 years, not {workingLifeYears:0.#}: give cmin,dur (coverDurability).");
        var century = workingLifeYears > 50 ? 1 : 0;
        var years = century == 1 ? "100 years" : "50 years";
        var chloride = exposure switch { "XS1" => 0, "XS2" => 1, "XS3" => 2, "XD1" or "XD2" or "XD3" => 3, _ => -1 };
        if (chloride >= 0)
        {
            var (row, group) = cement switch
            {
                "blended" => (0, "CEM III/A or B, CEM IV, CEM II/B-V or A-D, or added silica fume or fly ash"),
                "iiBsBp" => (1, "CEM II/B-S or B-P"),
                _ => (2, "the other cements"),
            };
            var mm = ChlorideMm[row][century][chloride];
            return mm == 0
                ? (null, $"Table 44.2.1.1.b gives no cover for {exposure} at {years} with {group} (it asks for a study of its own): give cmin,dur (coverDurability), or the cement the concrete has (cement).")
                : (mm / 1000.0, $"Código Estructural Table 44.2.1.1.b, the guide's 4.1.3.b: {exposure}, {group}, {years}");
        }
        if (exposure == "XA1")
            return cement is "blended" or "iiBsBp"
                ? ((century == 1 ? 55 : 40) / 1000.0, $"Código Estructural Table 44.4: XA1, CEM III, CEM IV, CEM II/B-S, B-P, B-V or A-D, or added silica fume or fly ash, {years}")
                : (null, "Table 44.4 gives no cover for XA1 with this cement: give cmin,dur (coverDurability), or the cement the concrete has (cement).");
        if (exposure is "XA2" or "XA3")
            return (null, $"Table 44.4 leaves {exposure}'s cover to the designer: give cmin,dur (coverDurability).");
        if (exposure is not ("X0" or "XC1" or "XC2" or "XC3" or "XC4"))
            return (null, $"The Código Estructural's tables have no row for {exposure}: give cmin,dur (coverDurability).");
        if (fckMpa < 25)
            return (null, $"Table 44.2.1.1.a starts at fck 25 MPa, and this concrete has {fckMpa:0.#} MPa: give cmin,dur (coverDurability).");
        var cemI = cement == "cemI";
        var carbonation = exposure switch { "X0" => 0, "XC4" => cemI ? 3 : 4, _ => cemI ? 1 : 2 };
        var strength = exposure == "X0" ? "fck ≥ 25 MPa" : fckMpa >= 40 ? "fck ≥ 40 MPa" : "25 ≤ fck < 40 MPa";
        var kind = exposure == "X0" ? "any cement" : cemI ? "CEM I" : "other cements or additions";
        return (CarbonationMm[carbonation][century][fckMpa >= 40 ? 1 : 0] / 1000.0,
            $"Código Estructural Table 44.2.1.1.a, the guide's 4.1.3.a: {exposure}, {kind}, {strength}, {years}");
    }

    /// <summary>The floor of cmin (m) of concrete cast on what <c>footingCastOn</c> names, 4.4.1.3(4): the profile's k1 or k2; 0 for the footing's own cover.</summary>
    public static double GroundFloor(string castOn, ConcreteNdp ndp) => castOn switch
    {
        "blinding" => ndp.CoverBlinding / 1000,
        "soil" => ndp.CoverSoil / 1000,
        _ => 0,
    };

    /// <summary>
    /// Table 4.3N's structural class, 1 to 6, of a member in an exposure class: S4 for a 50-year working life, two classes more for
    /// 100 years, one fewer for a strength class at or over the table's, one fewer for a slab geometry (the bars' position not
    /// affected by the pour) and one fewer where the production has special quality control; null for a class the table has no
    /// column for (XA).
    /// </summary>
    public static int? StructuralClass(string exposureClass, double fckMpa, double workingLifeYears, bool slabGeometry, bool specialQuality)
    {
        var column = ClassColumn(Norm(exposureClass));
        if (column < 0) return null;
        var s = 4;
        if (workingLifeYears >= 100) s += 2;
        if (fckMpa >= StrengthLowering[column]) s--;
        if (slabGeometry) s--;
        if (specialQuality) s--;
        return Math.Clamp(s, 1, 6);
    }

    /// <summary>Table 4.4N's cmin,dur (m) for a structural class (1 to 6) and an exposure class; null for XA, which the table has no column for.</summary>
    public static double? Durability(int structuralClass, string exposureClass)
    {
        var column = DurabilityColumn(Norm(exposureClass));
        return column < 0 ? null : DurabilityMm[Math.Clamp(structuralClass, 1, 6) - 1][column] / 1000.0;
    }

    /// <summary>
    /// cmin,b (m), 4.4.1.2(3): the cover to the stirrup is the greater of the stirrup's own diameter and the bar's less the stirrup's
    /// that lies between it and the face (a stirrup is itself a bar the cover must bond), and the profile's extra over its aggregate limit.
    /// </summary>
    public static double Bond(double bar, double link, double aggregate, ConcreteNdp ndp) =>
        Math.Max(Math.Max(bar - link, link), 0) + AggregateExtra(aggregate, ndp);

    /// <summary>What cmin,b gains (m) from an aggregate over the profile's limit, 4.4.1.2(3): the profile's extra, else nothing.</summary>
    public static double AggregateExtra(double aggregate, ConcreteNdp ndp) => aggregate > ndp.CoverAggregateLimit / 1000 ? ndp.CoverAggregateExtra / 1000 : 0;

    /// <summary>Δcdev (m) of an execution control, 4.4.1.3: the profile's value for ordinary, in situ controlled or precast controlled work.</summary>
    public static double Deviation(string control, ConcreteNdp ndp) => control switch
    {
        "inSitu" => ndp.CoverDeviationInSitu / 1000,
        "precast" => ndp.CoverDeviationPrecast / 1000,
        _ => ndp.CoverDeviation / 1000,
    };

    /// <summary>
    /// cnom (m) from its parts: cmin = max(cmin,b; cmin,dur; the profile's floor; <paramref name="ground"/>) and cnom = cmin + Δcdev,
    /// not less than the profile's ratio of the aggregate size, with <paramref name="link"/> the stirrup's diameter between the bar and
    /// the face (0 for the cover to the bar itself) and cnom's next 5 mm up as <see cref="CoverResult.Specified"/>.
    /// <paramref name="horizontalBars"/>: the main bars run more than 45° from the vertical, where the ratio is the larger one.
    /// </summary>
    public static CoverResult Nominal(double bar, double link, double durability, double deviation, double aggregate, ConcreteNdp ndp,
        bool horizontalBars = true, double ground = 0)
    {
        var bond = Bond(bar, link, aggregate, ndp);
        var min = Math.Max(Math.Max(Math.Max(bond, durability), ndp.CoverMin / 1000), ground);
        var byAggregate = aggregate * (horizontalBars ? ndp.CoverAggregateRatioHorizontal : ndp.CoverAggregateRatio);
        var nominal = Math.Max(min + deviation, byAggregate);
        return new CoverResult(bond, durability, min, deviation, nominal, Math.Ceiling(nominal / Step - 1e-9) * Step, null, null)
        {
            Ground = ground, ByAggregate = byAggregate,
        };
    }

    /// <summary>The exposure class as the tables read it (trimmed, upper case).</summary>
    static string Norm(string? exposureClass) => (exposureClass ?? "").Trim().ToUpperInvariant();

    /// <summary>
    /// The project's cover design (<c>analysisDesign</c>): where the cover comes from, its exposure class, working life, concrete
    /// quality, execution control, aggregate and cmin,dur given. Null when the project takes its own <c>cover</c>, as every
    /// project has until it asks.
    /// </summary>
    public static CoverBasis? Basis(JsonObject? project, ConcreteNdp ndp, double bar, double stirrup)
    {
        if (DesignSettings.Choice(project, SourceKey, Sources) != "design") return null;
        return new CoverBasis(
            DesignSettings.Exposure(project), DesignSettings.Num(project, "workingLife") ?? 50,
            DesignSettings.Choice(project, QualityKey, Qualities) == "special", DesignSettings.Choice(project, ControlKey, Controls),
            DesignSettings.Num(project, "aggregate") ?? 0, DesignSettings.Num(project, "coverDurability"), bar, stirrup, ndp,
            DesignSettings.Choice(project, CementKey, Cements));
    }

    /// <summary>
    /// The cover to the stirrups for a concrete of strength fck, in a slab or not, or a result with no <see cref="CoverResult.Specified"/>
    /// and the reason when cmin,dur is neither given nor in the profile's table. <paramref name="horizontalBars"/> and
    /// <paramref name="ground"/> are <see cref="Nominal"/>'s.
    /// </summary>
    public static CoverResult Design(CoverBasis b, double fckMpa, bool slab, bool horizontalBars = true, double ground = 0)
    {
        var ndp = b.Ndp;
        var deviation = Deviation(b.Control, ndp);
        int? sclass = null;
        double? durability = b.Durability;
        string? why = null, table = null;
        if (durability is null)
        {
            if (ndp.CoverCementTables >= 0.5)
            {
                var (cover, text) = CementDurability(b.Exposure, b.Cement, fckMpa, b.WorkingLife);
                if (cover is null) why = text;
                else (durability, table) = (cover, text);
            }
            else if (ndp.CoverStructuralClasses < 0.5)
                why = $"{ndp.Label} reads cmin,dur from a table of its own that Lapin does not hold: give cmin,dur (coverDurability).";
            else if (StructuralClass(b.Exposure, fckMpa, b.WorkingLife, slab, b.SpecialQuality) is not { } s)
                why = $"Table 4.4N has no column for {b.Exposure}: give cmin,dur (coverDurability).";
            else
            {
                sclass = s;
                durability = Durability(s, b.Exposure);
            }
        }
        if (durability is not { } d) return new CoverResult(Bond(b.Bar, b.Stirrup, b.Aggregate, ndp), double.NaN, double.NaN, deviation, double.NaN, double.NaN, null, why);
        return Nominal(b.Bar, b.Stirrup, d, deviation, b.Aggregate, ndp, horizontalBars, ground) with { StructuralClass = sclass, Table = table };
    }

    /// <summary>
    /// The note a cover derived by <see cref="Design"/> adds to a run, or why it could not be: the stirrups' cover, or a footing's
    /// cover to its bottom bars.
    /// </summary>
    public static string Describe(CoverBasis b, CoverResult r, double fckMpa, double projectCover, bool footing = false)
    {
        static string Mm(double m) => $"{m * 1000:0.#} mm";
        var head = footing ? "Footing cover (EN 1992-1-1 4.4.1)" : "Cover (EN 1992-1-1 4.4.1)";
        if (r.Why is { } why)
            return $"{head} not derived: {why} The project's {(footing ? "footing cover" : "cover")} {Mm(projectCover)} is taken.";
        var dur = r.StructuralClass is { } s
            ? $"cmin,dur {Mm(r.MinDurability)} (Table 4.4N, {b.Exposure}, structural class S{s} of Table 4.3N: fck {fckMpa:0.#} MPa, {b.WorkingLife:0.#} years)"
            : $"cmin,dur {Mm(r.MinDurability)} ({r.Table ?? "the project's"})";
        var bond = b.Stirrup > 0
            ? $"the greater of the {Mm(b.Bar)} bar less its {Mm(b.Stirrup)} stirrup and the stirrup's own diameter"
            : $"the {Mm(b.Bar)} bar's diameter";
        var extra = AggregateExtra(b.Aggregate, b.Ndp);
        if (extra > 0) bond += $", plus {Mm(extra)} for an aggregate over {Mm(b.Ndp.CoverAggregateLimit / 1000)}";
        var ground = r.Ground > 0 ? $" (at least {Mm(r.Ground)} on this ground, 4.4.1.3(4))" : "";
        var aggregate = r.ByAggregate > r.Min + r.Deviation
            ? $", raised to {Mm(r.Nominal)}, the profile's least of {r.ByAggregate / b.Aggregate:0.##} × the {Mm(b.Aggregate)} aggregate"
            : "";
        return $"{head}: {dur}; cmin,b {Mm(r.MinBond)} ({bond}); cmin {Mm(r.Min)}{ground}; " +
            $"Δcdev {Mm(r.Deviation)}; cnom {Mm(r.Min + r.Deviation)}{aggregate}, taken as {Mm(r.Specified)} " +
            $"{(footing ? "to the bottom bars (the project's footing cover" : "to the stirrups (the project's cover setting")} is not used). Fire resistance is not read.";
    }
}

/// <summary>cnom and its parts (m); NaN where cmin,dur could not be found, with <see cref="Why"/> saying so.</summary>
/// <param name="MinBond">cmin,b.</param>
/// <param name="MinDurability">cmin,dur.</param>
/// <param name="Min">cmin, the greatest of the two, the profile's floor and the ground's.</param>
/// <param name="Deviation">Δcdev.</param>
/// <param name="Nominal">cnom = cmin + Δcdev, or the profile's ratio of the aggregate size where that is more.</param>
/// <param name="Specified">cnom to the next 5 mm up, which the drawings give and the checks take.</param>
/// <param name="StructuralClass">The structural class of Table 4.3N that cmin,dur was read at, null when it was given.</param>
/// <param name="Why">Why there is no cnom, or null.</param>
public sealed record CoverResult(double MinBond, double MinDurability, double Min, double Deviation, double Nominal, double Specified, int? StructuralClass, string? Why)
{
    /// <summary>The row of the Código Estructural's tables that cmin,dur was read at, null otherwise.</summary>
    public string? Table { get; init; }
    /// <summary>The ground's floor of cmin that was applied (4.4.1.3(4)).</summary>
    public double Ground { get; init; }
    /// <summary>The least cnom the profile's ratio of the aggregate size asks for.</summary>
    public double ByAggregate { get; init; }
}

/// <summary>What a project asks of the cover design: see <see cref="CoverDesign.Basis"/>.</summary>
public sealed record CoverBasis(string Exposure, double WorkingLife, bool SpecialQuality, string Control, double Aggregate, double? Durability, double Bar, double Stirrup, ConcreteNdp Ndp, string Cement = "other");
