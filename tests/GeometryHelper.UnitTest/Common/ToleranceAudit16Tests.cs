using System;
using GeometryHelper;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Common
{
    /// <summary>
    /// Regression tests for Tolerance findings from audit16 (rows 1 and 38).
    /// </summary>
    public class ToleranceAudit16Tests
    {
        [Fact]
        public void Row1_EqualAngleRadAtOrAboveHalfTurn_StillAcceptsPerpendicularLines()
        {
            var piTolerance = new Tolerance(1E-3, 1E-5, Math.PI);
            var lineX = new GeoLine2(0, 0, 10, 0);
            var nearlyY = new GeoLine2(0, 0, 0.01, 10);

            Assert.True(lineX.IsPerpendicularTo(nearlyY, piTolerance));

            var threeHalvesPi = new Tolerance(1E-3, 1E-5, 1.5 * Math.PI);
            var exactY = new GeoLine2(0, 0, 0, 10);

            Assert.True(lineX.IsPerpendicularTo(exactY, threeHalvesPi));
        }

        [Fact]
        public void Row38_OutOfOrderScopeDispose_RestoresPreviousToleranceWithoutLeaking()
        {
            Tolerance baseline = Tolerance.Global;
            var outerTolerance = new Tolerance(0.2, 0.02);
            var innerTolerance = new Tolerance(0.5, 0.05);

            // An enclosing guard scope guarantees this thread is restored even if an older build leaks inner/outer.
            using (Tolerance.Use(baseline))
            {
                IDisposable outer = Tolerance.Use(outerTolerance);
                IDisposable inner = Tolerance.Use(innerTolerance);

                try
                {
                    outer.Dispose();
                    Assert.Equal(innerTolerance, Tolerance.Global);
                }
                finally
                {
                    inner.Dispose();
                    outer.Dispose();
                }

                Assert.Equal(baseline, Tolerance.Global);
            }

            Assert.Equal(baseline, Tolerance.Global);
        }
    }
}
