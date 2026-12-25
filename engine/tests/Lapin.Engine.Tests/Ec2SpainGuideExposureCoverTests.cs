using System.Text.Json.Nodes;
using Lapin.Analysis;
using Lapin.Analysis.Design;
using Lapin.Analysis.Solver;
using Lapin.Architecture;
using Lapin.Platform;

namespace Lapin.Engine.Tests;

/// <summary>
/// Spain's guide to its Código Estructural (<i>Guía de aplicación del Código Estructural a la edificación — Hormigón Armado</i>,
/// Ministerio de Vivienda y Agenda Urbana, March 2025, revised October 2025), its §1.2 on durability (the exposure classes of
/// Table 1.2.1.a, printed pages 2-5), §1.3 on the cover of the reinforcement (printed pages 6-7) and §4.1.3's Tables 4.1.3.a and b
/// of cmin,dur (page 44), with the Código Estructural's Articles 27.1, 43.4.1, 44.2.1.1 and 44.4 the guide cites or summarises.
/// The guide works no element in these pages, so the numbers below are typed from its tables or worked by hand from its rules.
/// What the engine has is the project's one exposure class and cement, the cover it derives from the guide's rules when asked (cnom
/// = cmin + Δcdev with the guide's three deviations, cmin,b the bar's diameter and 5 mm more over a 32 mm aggregate, cmin,dur by
/// the tables or as the project gives it, cnom at least 0.8 or 1.25 times the aggregate size, 70 mm of cmin against the soil) and
/// the cover the user gives with the depth it makes; those are tested. What it does not have, so no test names them: the fire cover
/// (page 6), the temporary cover of a staged pour (eq. 1.3), several classes at once for an element, a class per element or group
/// (page 4), XS1 against XS3 by the distance to the sea, the rainfall that stands for a humid site, and the MR, SR or SRC cement
/// of XS2 and XS3. Lapin has one class and one cement for the whole project and no staged pour, so each of those is a piece of
/// work of its own, not a number a test can read today.
/// </summary>
public class Ec2SpainGuideExposureCoverTests
{
    /// <summary>The classes the guide works with: the Código Estructural's 21 (Table 27.1.a) without ice (XF1-XF4), abrasion (XM1-XM3) and XA3.</summary>
    static readonly string[] GuideClasses = ["X0", "XC1", "XC2", "XC3", "XC4", "XD1", "XD2", "XD3", "XS1", "XS2", "XS3", "XA1", "XA2"];

    static ForceSet Moments(double l, double mz) =>
        new("uls/test", "test", Enumerable.Range(0, 21).Select(i => new Section(l * i / 20, 0, 0, 0, 0, 0, mz)).ToList(), l);

    static Check Get(List<Check> cs, string key) => cs.Single(c => c.Key == key);
    static double V(Check c, string name) => c.Values.Single(v => v.Name == name).Value;

    [Fact]
    public void Table_1_2_1_a_the_thirteen_classes_of_the_guide_are_named_by_a_project_and_the_ice_and_abrasion_classes_it_leaves_out_are_refused()
    {
        // §1.2.1, Table 1.2.1.a (pages 2-3) [CodE, Art. 27.1, Tabla 27.1.a]: the guide works with X0, XC1 to XC4, XD1 to XD3, XS1
        // to XS3 and XA1 and XA2, and says on page 2 that it has no strategy for chemical attack XA3, for ice (XF) or for abrasion
        // (XM). The Código itself lists 21 classes (those 13, XA3, XF1-XF4, XM1-XM3). Lapin's list is the guide's 13 and XA3, which
        // EN 1992-1-1's Table 4.1 has and the guide leaves out: 14, with no XF or XM, so a project cannot name one and have it
        // read as another class. The wmax each class reads is the es profile's own and Ec2SpainGuideTests owns it.
        Assert.Equal(13, GuideClasses.Length);
        Assert.Empty(GuideClasses.Except(DesignSettings.ExposureClasses));
        Assert.Equal(14, DesignSettings.ExposureClasses.Length);
        Assert.Equal("XA3", Assert.Single(DesignSettings.ExposureClasses.Except(GuideClasses)));
        var f = new Fixture(new ArchitectureModule(), new Lapin.Structure.StructureModule(), new AnalysisModule());
        JsonNode? Named() => f.Session.Query("analysis.designOptions", [])!["project"]!["exposureClass"];
        foreach (var cls in GuideClasses)
        {
            f.Run("analysis.setDesign", new JsonObject { ["exposureClass"] = cls });
            Assert.Equal(cls, (string?)Named());
        }
        // The last class named stays when a class the guide leaves out is refused: ice and abrasion, each of their grades.
        foreach (var left in new[] { "XF1", "XF2", "XF3", "XF4", "XM1", "XM2", "XM3" })
        {
            Assert.DoesNotContain(left, DesignSettings.ExposureClasses);
            Assert.Throws<CommandException>(() => f.Run("analysis.setDesign", new JsonObject { ["exposureClass"] = left }));
        }
        Assert.Equal("XA2", (string?)Named());
    }

    static readonly ConcreteNdp Es = ConcreteNdp.Of(ConcreteNdpAnnexes.SpainName);

    [Fact]
    public void Equation_1_1_the_nominal_cover_is_the_minimum_plus_the_tolerance_margin_and_the_depth_of_a_beam_follows_it()
    {
        // §1.3, equation 1.1 (page 6) [CodE, Art. 43.4.1, Tabla 43.4.1]: cnom = cmin + Δcdev, the nominal cover the drawings give,
        // with Δcdev 10 mm, 5 mm for a member cast in situ under intense execution control and 0 for a precast member under intense
        // control at the plant. The guide measures cover to the nearest bar, stirrups included (page 6), so Lapin's cover, which
        // is to the stirrups, is cnom, and the main bars' axis lies cnom + φt + φ/2 from the face (φt = 8 mm, φ = 16 mm: 12 mm more).
        // cmin is 20 mm: a cmin,dur the project gives (in place of Tables 4.1.3.a and b), over the bond cover of
        // 16 − 8 = 8 mm and the 10 mm floor. A 300 × 500 mm HA-25 beam over 6 m under a uniform design moment of 150 kN·m, simply
        // supported:
        //   cnom 30 mm: d = 500 − 30 − 8 − 8 = 454 mm, K = 150/(0.3 × 0.454² × 25 000) = 0.097033, z = d (0.5 + √(0.25 − K/1.33333))
        //   = 418.13 mm and As = 150/(434 783 × 0.41813) = 825.11 mm², L/d = 6000/454 = 13.2159;
        //   cnom 25 mm: d = 459 mm, K = 0.094930, z = 423.59 mm, As = 814.47 mm², L/d = 13.0719;
        //   cnom 20 mm: d = 464 mm, K = 0.092895, z = 429.04 mm, As = 804.12 mm², L/d = 12.9310.
        // The tolerance margin only moves d: 1.3 % and 2.5 % less bottom steel for the 5 mm and 10 mm saved.
        var cases = new (string Control, double Nominal, double D, double As)[]
        {
            ("normal", 0.030, 0.454, 825.11), // other cases
            ("inSitu", 0.025, 0.459, 814.47), // in situ, intense control
            ("precast", 0.020, 0.464, 804.12), // precast, intense control
        };
        foreach (var (control, nominal, d, asRequired) in cases)
        {
            var cover = CoverDesign.Nominal(0.016, 0.008, 0.020, CoverDesign.Deviation(control, Es), 0, Es);
            Assert.Equal(nominal, cover.Nominal, 9);
            var beam = new ConcreteMember(0.3, 0.5, 6.0, false, new ConcreteValues(25e6, Cover: cover.Nominal), 6.0, 6.0);
            var (checks, need) = ConcreteMembers.Check(beam, [Moments(6.0, 150)]);
            Assert.Equal(6.0 / d, V(Get(checks, "concrete.deflection"), "L/d"), 6);
            Assert.Equal(asRequired, need.Bottom * 1e6, 2);
        }
    }

    [Fact]
    public void Section_1_3_2_page_7_the_bond_cover_is_the_bar_and_5_mm_more_over_a_32_mm_aggregate_and_a_given_cmin_dur_stands_for_the_tables()
    {
        // §1.3.2, page 7: cmin,b is not under the bar's diameter, and 5 mm more where the nominal aggregate size is over 32 mm
        // (not at 32 mm). A 25 mm bar with no stirrup in between: 25 mm; with a 40 mm aggregate, 30 mm.
        Assert.Equal(0.025, CoverDesign.Bond(0.025, 0, 0.032, Es), 9);
        Assert.Equal(0.030, CoverDesign.Bond(0.025, 0, 0.040, Es), 9);
        // XC2 in HA-25 reads the tables' cmin,dur, 20 mm for a cement that is not named CEM I; a cmin,dur the project gives stands for
        // it: 15 mm, so cnom = 15 + 10 = 25 mm to the stirrups, the 10 mm floor and the bond cover of 16 − 8 = 8 mm under it.
        var basis = new CoverBasis("XC2", 50, false, "normal", 0, null, 0.016, 0.008, Es);
        var read = CoverDesign.Design(basis, 25, slab: false);
        Assert.Null(read.Why);
        Assert.Null(read.StructuralClass);
        Assert.Equal(0.020, read.MinDurability, 9);
        Assert.Contains("Table 44.2.1.1.a", read.Table);
        var given = CoverDesign.Design(basis with { Durability = 0.015 }, 25, slab: false);
        Assert.Null(given.Table);
        Assert.Equal(0.015, given.Min, 9);
        Assert.Equal(0.025, given.Nominal, 9);
        // The recommended profile, asked the same, reads Table 4.4N: XC2 at S4 is 25 mm, not the guide's 20 mm.
        var recommended = CoverDesign.Design(basis with { Ndp = ConcreteNdp.RecommendedProfile }, 25, slab: false);
        Assert.Equal(4, recommended.StructuralClass);
        Assert.Equal(0.035, recommended.Nominal, 9);
    }

    // The cements of the project's `cement`: "other" (the default), "cemI", "iiBsBp" (CEM II/B-S, B-P) and "blended" (CEM III/A,
    // III/B, IV, II/B-V, II/A-D, or over 6 % silica fume or 20 % fly ash).
    static double? Table(string exposure, string cement, double fck, double years = 50) =>
        CoverDesign.CementDurability(exposure, cement, fck, years).Cover * 1000;

    [Fact]
    public void Table_4_1_3_a_carbonation_cmin_dur_by_the_cement_and_the_strength()
    {
        // Table 4.1.3.a (page 44), every row: X0 with any cement from fck 25; XC1, XC2 and XC3 with CEM I 15 mm under fck 40 and
        // 10 mm from it, with other cements or additions 20 and 15; XC4 with CEM I 20 and 15, with the others 25 and 20.
        foreach (var cement in CoverDesign.Cements)
        {
            Assert.Equal(15, Table("X0", cement, 25));
            Assert.Equal(15, Table("X0", cement, 50));
        }
        foreach (var cls in new[] { "XC1", "XC2", "XC3" })
        {
            Assert.Equal(15, Table(cls, "cemI", 25));
            Assert.Equal(15, Table(cls, "cemI", 39));
            Assert.Equal(10, Table(cls, "cemI", 40));
            foreach (var cement in new[] { "other", "iiBsBp", "blended" })
            {
                Assert.Equal(20, Table(cls, cement, 25));
                Assert.Equal(15, Table(cls, cement, 40));
            }
        }
        Assert.Equal(20, Table("XC4", "cemI", 30));
        Assert.Equal(15, Table("XC4", "cemI", 40));
        foreach (var cement in new[] { "other", "iiBsBp", "blended" })
        {
            Assert.Equal(25, Table("XC4", cement, 30));
            Assert.Equal(20, Table("XC4", cement, 45));
        }
    }

    [Fact]
    public void Table_4_1_3_b_chloride_cmin_dur_by_the_cement_and_none_where_the_table_prints_an_asterisk()
    {
        // Table 4.1.3.b (page 44): XS1, XS2, XS3 and XD1 to XD3 by three groups of cement, whatever the strength. The rest of the
        // usable cements, CEM I among them, have an asterisk in XS3 and XD.
        (string Cement, double? Xs1, double? Xs2, double? Xs3, double? Xd)[] rows =
        [
            ("blended", 25, 30, 45, 35),
            ("iiBsBp", 30, 35, 65, 40),
            ("other", 40, 45, null, null),
            ("cemI", 40, 45, null, null),
        ];
        foreach (var (cement, xs1, xs2, xs3, xd) in rows)
        {
            Assert.Equal(xs1, Table("XS1", cement, 30));
            Assert.Equal(xs2, Table("XS2", cement, 30));
            Assert.Equal(xs3, Table("XS3", cement, 50));
            foreach (var cls in new[] { "XD1", "XD2", "XD3" }) Assert.Equal(xd, Table(cls, cement, 30));
        }
    }

    [Fact]
    public void Article_44_a_100_year_life_and_the_class_XA1_read_the_Codigos_own_columns()
    {
        // The guide prints the 50-year columns only. Código Estructural Tables 44.2.1.1.a and b add 100 years, and Table 44.4 gives
        // XA1 (40 and 55 mm with CEM III, CEM IV, CEM II/B-S, B-P, B-V, A-D or added silica fume or fly ash).
        Assert.Equal(25, Table("X0", "cemI", 30, 100));
        Assert.Equal(25, Table("XC2", "cemI", 30, 100));
        Assert.Equal(20, Table("XC2", "cemI", 40, 100));
        Assert.Equal(30, Table("XC3", "other", 30, 100));
        Assert.Equal(25, Table("XC1", "other", 40, 100));
        Assert.Equal(30, Table("XC4", "cemI", 30, 100));
        Assert.Equal(25, Table("XC4", "cemI", 40, 100));
        Assert.Equal(35, Table("XC4", "other", 30, 100));
        Assert.Equal(30, Table("XC4", "other", 40, 100));
        Assert.Equal([30.0, 35, 50, 40], new[] { "XS1", "XS2", "XS3", "XD2" }.Select(c => Table(c, "blended", 35, 100)!.Value));
        Assert.Equal([35.0, 40, 70, 45], new[] { "XS1", "XS2", "XS3", "XD2" }.Select(c => Table(c, "iiBsBp", 35, 100)!.Value));
        Assert.Equal(65, Table("XS1", "other", 35, 100));
        Assert.Null(Table("XS2", "other", 35, 100));
        foreach (var cement in new[] { "blended", "iiBsBp" })
        {
            Assert.Equal(40, Table("XA1", cement, 30));
            Assert.Equal(55, Table("XA1", cement, 30, 100));
        }
        // A life under 50 years reads the 50-year column, one over it the 100-year column.
        Assert.Equal(15, Table("XC2", "cemI", 30, 10));
        Assert.Equal(25, Table("XC2", "cemI", 30, 75));
    }

    [Fact]
    public void Where_the_tables_give_no_cover_the_reason_says_which_and_asks_for_cmin_dur()
    {
        static string Why(string exposure, string cement, double fck, double years = 50)
        {
            var r = CoverDesign.Design(new CoverBasis(exposure, years, false, "normal", 0, null, 0.016, 0.008, Es, cement), fck, slab: false);
            Assert.True(double.IsNaN(r.Specified));
            Assert.Contains("cmin,dur", r.Why);
            return r.Why!;
        }
        Assert.Contains("no cover for XS3", Why("XS3", "cemI", 35));
        Assert.Contains("no cover for XA1", Why("XA1", "other", 35));
        Assert.Contains("XA2's cover to the designer", Why("XA2", "blended", 35));
        Assert.Contains("XA3's cover to the designer", Why("XA3", "blended", 35));
        Assert.Contains("starts at fck 25", Why("XC2", "cemI", 20));
        Assert.Contains("not 120", Why("XC2", "cemI", 30, 120));
    }

    [Fact]
    public void Equation_1_2_the_nominal_cover_is_at_least_0_8_or_1_25_times_the_aggregate_size()
    {
        // §1.3, equation 1.2 (page 6): cnom ≥ 0.80 Tmax, and 1.25 Tmax where the bars make more than 45° with the vertical. A 16 mm bar
        // over an 8 mm stirrup with cmin,dur 20 mm, ordinary control: a 40 mm aggregate asks for 50 mm in a beam or a slab and 32 mm,
        // under cmin + Δcdev = 30 mm, in a column or a wall: 32 mm, specified 35 mm.
        var flat = CoverDesign.Nominal(0.016, 0.008, 0.020, 0.010, 0.040, Es);
        Assert.Equal(0.050, flat.Nominal, 9);
        Assert.Equal(0.050, flat.Specified, 9);
        var upright = CoverDesign.Nominal(0.016, 0.008, 0.020, 0.010, 0.040, Es, horizontalBars: false);
        Assert.Equal(0.032, upright.Nominal, 9);
        Assert.Equal(0.035, upright.Specified, 9);
        // Precast, no deviation, 20 mm aggregate: 25 mm in the horizontal bars; 16 mm in the upright ones, so cmin's 20 mm stands.
        Assert.Equal(0.025, CoverDesign.Nominal(0.016, 0.008, 0.020, 0, 0.020, Es).Nominal, 9);
        Assert.Equal(0.020, CoverDesign.Nominal(0.016, 0.008, 0.020, 0, 0.020, Es, horizontalBars: false).Nominal, 9);
        // EN 1992-1-1 has no such rule on cnom: with the 40 mm aggregate the recommended profile keeps cmin + Δcdev = 30 mm.
        Assert.Equal(0.030, CoverDesign.Nominal(0.016, 0.008, 0.020, 0.010, 0.040, ConcreteNdp.RecommendedProfile).Nominal, 9);
    }
}
