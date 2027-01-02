using OpenPlane.Core.Physics;
using Xunit;

namespace OpenPlane.Core.Tests
{
    public class PieceLinksTests
    {
        private static int[] Steady(int[] parent, double[] area, bool[]? panel = null, bool[]? hinged = null)
            => PieceLinks.Steady(parent, area, panel ?? Filled(parent.Length, true), hinged ?? Filled(parent.Length, false));

        private static bool[] Filled(int n, bool with) { var a = new bool[n]; for (int i = 0; i < n; i++) a[i] = with; return a; }

        [Fact]
        public void AnOuterWingDoesNotHangOnTheStripOfAStepInTheFrontEdge()
            // The Kite's wing: 5.24 m2 inside, a 9 cm strip of 0.09 m2, 2.01 m2 outside.
            => Assert.Equal(new[] { -1, 0, 0 }, Steady(new[] { -1, 0, 1 }, new[] { 5.24, 0.09, 2.01 }));

        [Fact]
        public void ALightPieceAtTheRootRidesOnTheWing()
            => Assert.Equal(new[] { 1, -1, 1 }, Steady(new[] { -1, 0, 1 }, new[] { 0.09, 5.24, 2.01 }));

        [Fact]
        public void TwoStripsInARowBothStepAside()
            => Assert.Equal(new[] { -1, 0, 0, 0 }, Steady(new[] { -1, 0, 1, 2 }, new[] { 5.0, 0.1, 0.1, 2.0 }));

        [Fact]
        public void AnOrdinaryWingKeepsItsRow()
            => Assert.Equal(new[] { -1, 0, 1, 2 }, Steady(new[] { -1, 0, 1, 2 }, new[] { 5.0, 3.0, 2.0, 0.5 }));

        [Fact]
        public void ControlSurfacesStayOnTheirPiece()
            // An aileron's sliver on the strip, a whole aileron on the outer wing.
            => Assert.Equal(new[] { -1, 0, 0, 1, 2 },
                Steady(new[] { -1, 0, 1, 1, 2 }, new[] { 5.24, 0.09, 2.01, 0.03, 0.66 }, new[] { true, true, true, false, false }));

        [Fact]
        public void WhatHangsOnAHingeKeepsTurningWithIt()
        {
            // A light first piece of a folding outer wing carries the hinge.
            Assert.Equal(new[] { -1, 0, 1 }, Steady(new[] { -1, 0, 1 }, new[] { 5.0, 0.1, 2.0 }, null, new[] { false, true, false }));
            // A swing wing behind a light root piece.
            Assert.Equal(new[] { -1, 0 }, Steady(new[] { -1, 0 }, new[] { 0.1, 5.0 }, null, new[] { false, true }));
        }
    }
}
