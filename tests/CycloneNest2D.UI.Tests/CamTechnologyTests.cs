using CycloneNest2D.UI;
using Xunit;

namespace CycloneNest2D.UI.Tests;

public sealed class CamTechnologyTests
{
    private static readonly CamPath Square = new("cut", 0, "A", CamPathKind.Outer,
        [(20, 20), (40, 20), (40, 40), (20, 40)], true);
    private static readonly CamLead Straight = new(CamLeadKind.Straight, 5, 90, 0);
    private static readonly CamLead Arc = new(CamLeadKind.Arc, 0, 90, 2);
    private static readonly CamPathEdit Edit = new("cut", .125, false, LeadIn: Straight);

    [Fact]
    public void DistributeKeepsEqualArcLengthOnLongAndShortEdges()
    {
        var path = new CamPath("rect", 0, "R", CamPathKind.Outer,
            [(0, 0), (30, 0), (30, 10), (0, 10)], true);
        var joints = CamTechnology.Distribute(path, .75, 4, 1);
        Assert.Equal(4, joints.Count);
        Assert.Null(CamTechnology.CheckJoints(path, .75, joints));
        for (int i = 0; i < joints.Count; i++)
        {
            var joint = joints[i];
            Assert.Equal(1, joint.Width);
            double center = joint.Fraction * path.Length;
            Assert.Equal(5 + 20 * i, center, 8);
            Assert.True(Math.Abs(center - 60) >= 5);
        }
    }

    [Fact]
    public void DistributeRejectsInvalidDataAndImpossibleSpacing()
    {
        foreach (var (count, width) in new[] { (0, 1d), (1001, 1d), (4, double.NaN),
            (4, double.PositiveInfinity), (2, 0d), (4, 20d), (2, 21d) })
            Assert.Throws<InvalidDataException>(() => CamTechnology.Distribute(Square, 0, count, width));
        Assert.Throws<InvalidDataException>(() => CamTechnology.Distribute(Square, double.NaN, 1, 1));
        Assert.Throws<InvalidDataException>(() => CamTechnology.Distribute(Square with { Kind = CamPathKind.Mark }, 0, 1, 1));
        Assert.NotNull(CamTechnology.CheckJoints(Square, 0, [new CamJoint(1, .1)]));
        Assert.NotNull(CamTechnology.CheckJoints(Square, 0, [new CamJoint(.5, double.NaN)]));
    }

    [Fact]
    public void ManualGapsMustClearStartEachOtherAndCornersIncludingAcrossSeam()
    {
        Assert.Contains("điểm đầu", CamTechnology.CheckJoints(Square, .125, [new(.15, 4)]));
        Assert.Contains("góc", CamTechnology.CheckJoints(Square, .125, [new(.24, 2)]));
        Assert.Contains("chồng", CamTechnology.CheckJoints(Square, 0, [new(.15, 3), new(.125, 1)]));
        Assert.Null(CamTechnology.CheckJoints(Square, 0, [new(.15, 2.9), new(.125, 1)]));

        // Put the original seam on a straight edge and start elsewhere.
        var path = new CamPath("p", 0, "P", CamPathKind.Hole,
            [(30, 20), (40, 20), (40, 40), (20, 40), (20, 20)], true);
        Assert.Null(CamTechnology.CheckJoints(path, .5, [new(.99, 3)]));
        Assert.Contains("điểm đầu", CamTechnology.CheckJoints(path, .001, [new(.99, 3)]));
        Assert.Contains("chồng", CamTechnology.CheckJoints(path, .5, [new(.99, 3), new(.01, 1)]));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public void LeadsFollowTraversalAndKeepScrapSideIndependentOfWinding(bool hole, bool clockwise, bool reversed)
    {
        var kind = hole ? CamPathKind.Hole : CamPathKind.Outer;
        var path = clockwise ? new CamPath("cut", 0, "A", kind,
            [(20, 20), (20, 40), (40, 40), (40, 20)], true) : Square with { Kind = kind };
        var edit = Edit with { Start = clockwise ? .875 : .125, Reversed = reversed,
            LeadIn = Straight with { Length = Math.Sqrt(8), Angle = 45 }, LeadOut = Arc };
        var leadIn = CamTechnology.LeadPoints(path, edit, true);
        var leadOut = CamTechnology.LeadPoints(path, edit, false);
        Assert.Null(CamTechnology.CheckLeads(path, edit, [path], 100, 100));
        Assert.Equal(2, leadIn.Count);
        Assert.Equal((30, 20), leadIn[^1]);
        Assert.Equal(leadIn[^1], leadOut[0]);
        Assert.Equal(clockwise == reversed ? 28 : 32, leadIn[0].X, 8);
        Assert.Equal(hole ? 22 : 18, leadIn[0].Y, 8);
        Assert.True(leadOut.Count > 2);
        Assert.Equal(clockwise == reversed ? 32 : 28, leadOut[^1].X, 8);
        Assert.Equal(hole ? 22 : 18, leadOut[^1].Y, 8);
        Assert.All(leadOut, p => Assert.Equal(2, double.Hypot(p.X - 30, p.Y - (hole ? 22 : 18)), 8));
        var reverse = edit with { LeadIn = Arc, Reversed = !edit.Reversed };
        Assert.Equal(leadOut.Reverse(), CamTechnology.LeadPoints(path, reverse, true));
    }

    [Fact]
    public void ArcAtCircularHoleVertexFitsAndSideIsCheckedAtSharpCorners()
    {
        var points = Enumerable.Range(0, 32)
            .Select(i => (30 + 8 * Math.Cos(i * Math.Tau / 32), 30 + 8 * Math.Sin(i * Math.Tau / 32))).ToArray();
        var hole = new CamPath("h", 0, "A", CamPathKind.Hole, points, true);
        var edit = new CamPathEdit("h", 0, false, LeadIn: Arc, LeadOut: Arc);
        Assert.Null(CamTechnology.CheckLeads(hole, edit, [Square, hole], 100, 100));
        Assert.All(CamTechnology.LeadPoints(hole, edit, true), p =>
            Assert.True(double.Hypot(p.X - 30, p.Y - 30) <= 8 + 1e-7));
        var acute = new CamPath("h", 0, "A", CamPathKind.Hole, [(25, 25), (35, 25), (35, 27)], true);
        Assert.NotNull(CamTechnology.CheckLeads(acute, edit with { LeadIn = Straight, LeadOut = null }, [acute], 100, 100));
        Assert.NotNull(CamTechnology.CheckLeads(Square, Edit with { LeadIn = Straight with { Angle = 180 } }, [Square], 100, 100));
        Assert.Null(CamTechnology.CheckLeads(Square, Edit with { Start = 1 }, [Square], 100, 100));
    }

    [Fact]
    public void ArcExtremumCrossingTheSheetAndTangentMarkBetweenPreviewChordsAreRejected()
    {
        var atEdge = new CamPath("cut", 0, "A", CamPathKind.Outer,
            [(1.99, 20), (20, 20), (20, 40), (1.99, 40)], true);
        var edit = Edit with { Start = 0, LeadIn = Arc with { Angle = 170 } };
        // The true leftmost point is at x = -0.01 even though both ends are on the sheet.
        Assert.Contains("mép tấm", CamTechnology.CheckLeads(atEdge, edit, [atEdge], 100, 100));

        var (sin, cos) = Math.SinCos(34 * Math.PI / 180);
        double x = 30 - 2 * sin, y = 18 + 2 * cos;
        CamPath Tangent(double gap) => new("m", 0, "A", CamPathKind.Mark,
            [(x - gap * sin - cos, y + gap * cos - sin), (x - gap * sin + cos, y + gap * cos + sin)], false);
        var incoming = Edit with { LeadIn = Arc };
        Assert.Contains("khắc", CamTechnology.CheckLeads(Square, incoming, [Square, Tangent(0)], 100, 100));
        Assert.Null(CamTechnology.CheckLeads(Square, incoming, [Square, Tangent(.001)], 100, 100));
    }

    [Fact]
    public void LeadsRejectSheetOverrunAndSelfIntersectionEvenWhenTipEndsOnScrapSide()
    {
        Assert.Contains("mép tấm", CamTechnology.CheckLeads(Square,
            Edit with { LeadIn = Straight with { Length = 20.01 } }, [Square], 100, 100));
        var concave = new CamPath("cut", 0, "A", CamPathKind.Outer,
            [(10, 10), (40, 10), (40, 40), (30, 40), (30, 20), (20, 20), (20, 40), (10, 40)], true);
        var edit = Edit with { Start = CamGeometry.Project(concave, 20, 30).Fraction,
            LeadIn = Straight with { Length = 25 } };
        Assert.Equal(45, CamTechnology.LeadPoints(concave, edit, true)[0].X, 8);
        Assert.Contains("chạm lại", CamTechnology.CheckLeads(concave, edit, [concave], 100, 100));
    }

    [Theory]
    [InlineData(29, 17, 31, 17)]
    [InlineData(29, 15, 30, 15)]
    [InlineData(30, 17, 30, 18)]
    [InlineData(30, 20, 31, 24)]
    public void OpenMarksBlockCrossingsTouchesAndOverlap(double x1, double y1, double x2, double y2)
    {
        var mark = new CamPath("m", 0, "A", CamPathKind.Mark, [(x1, y1), (x2, y2)], false);
        Assert.Contains("khắc", CamTechnology.CheckLeads(Square, Edit, [Square, mark], 100, 100));
    }

    [Fact]
    public void LeadChecksActualContoursIncludingNestedMaterialAndOpenMarkEnds()
    {
        var open = new CamPath("m", 0, "A", CamPathKind.Mark, [(29, 17), (31, 12), (31, 17)], false);
        var enclosing = new CamPath("outer", 1, "B", CamPathKind.Outer, [(1, 1), (60, 1), (60, 60), (1, 60)], true);
        var hole = new CamPath("h", 1, "B", CamPathKind.Hole, [(5, 5), (55, 5), (55, 55), (5, 55)], true);
        Assert.Contains("vật liệu", CamTechnology.CheckLeads(Square, Edit, [Square, enclosing], 100, 100));
        Assert.Equal((30, 15), CamTechnology.LeadPoints(Square, Edit, true)[0]);
        Assert.Null(CamTechnology.CheckLeads(Square, Edit, [Square, enclosing, hole, open], 100, 100));
        var other = new CamPath("cut2", 2, "C", CamPathKind.Outer, [(25, 16), (35, 16), (35, 18), (25, 18)], true);
        Assert.Contains("biên cắt", CamTechnology.CheckLeads(Square, Edit, [Square, other], 100, 100));
    }

    [Fact]
    public void NoLeadGivesEmptyRouteAndInvalidLeadsFailBeforePreview()
    {
        Assert.Empty(CamTechnology.LeadPoints(Square, Edit, false));
        foreach (var bad in new[] { Straight with { Angle = double.NaN }, Arc with { Angle = 0 },
            Arc with { Radius = -2 }, Straight with { Length = double.PositiveInfinity },
            Arc with { Kind = (CamLeadKind)99 }, Straight with { Angle = 181 } })
        {
            var edit = Edit with { LeadIn = bad };
            Assert.NotNull(CamTechnology.CheckLeads(Square, edit, [Square], 100, 100));
            Assert.Throws<InvalidDataException>(() => CamTechnology.LeadPoints(Square, edit, true));
        }
        var mark = Square with { Kind = CamPathKind.Mark };
        Assert.NotNull(CamTechnology.CheckLeads(mark, Edit, [mark], 100, 100));
    }
}
