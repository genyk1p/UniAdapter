using NUnit.Framework;
using UniAdapterMod.Core;
using static UniAdapterMod.Tests.ModelSource;

namespace UniAdapterMod.Tests
{
    /// <summary>
    /// The window's button "diameters by the neighbours" (todo/adapter-tz.md, А6 п. 2). The model has no answers for
    /// it (a convenience of the window, not a number of the economy): the cases follow the rule's text and the
    /// profile table [bulkhead_m] of the generated config; KSPIE ports — their bulkheadProfiles in the game's
    /// ConfigCache (orbitalAssemblyDockingPort750: size1, size2, size4, size5; 1000: size1, size2, siz4, size5, size6).
    /// </summary>
    public class AdapterWindowTests
    {
        static readonly double[] KspiePort = { 1.25, 2.5, 5.0, 6.25 };

        static double? By(double[] profiles, double? gabarit) =>
            AdapterMath.DiameterByNeighbour(Model, profiles, gabarit);

        [Test]
        public void ProfileTableIsTheModels()
        {
            // the cases below lean on these steps of the table
            Assert.That(Model.Bulkheads.Count, Is.EqualTo(16));
            Assert.That(Model.DMin, Is.EqualTo(0.125));
            Assert.That(Model.DMax, Is.EqualTo(10.0));
            Assert.That(Model.DStep, Is.EqualTo(0.0625));
        }

        [Test]
        public void OneProfileNearTheGabarit() => Assert.That(By(new[] { 2.5 }, 2.52), Is.EqualTo(2.5));

        [Test]
        public void SeveralProfilesTheNearest()
        {
            Assert.That(By(new[] { 1.25, 2.5 }, 2.4), Is.EqualTo(2.5));
            // the nearest, not the largest
            Assert.That(By(new[] { 1.25, 2.5 }, 1.3), Is.EqualTo(1.25));
            Assert.That(By(KspiePort, 5.1), Is.EqualTo(5.0));
        }

        [Test]
        public void TheProfileOfTheFacingNode()
        {
            // a stock 2.5 -> 1.25 adapter on its small end (node size 1), drag cube 2.5 m wide
            Assert.That(AdapterMath.DiameterByNeighbour(Model, new[] { 2.5, 1.25 }, 2.5, 1), Is.EqualTo(1.25));
            // the same on its wide end
            Assert.That(AdapterMath.DiameterByNeighbour(Model, new[] { 2.5, 1.25 }, 2.5, 2), Is.EqualTo(2.5));
            // an engine with a 1.25 m mount and a 1.6 m bell
            Assert.That(AdapterMath.DiameterByNeighbour(Model, new[] { 1.25 }, 1.6, 1), Is.EqualTo(1.25));
            Assert.That(By(new[] { 1.25 }, 1.6), Is.EqualTo(1.625).Within(1e-9));
            // no profile of that node size (the KSPIE 750 port, node 3): the rule as written — the gabarit
            Assert.That(AdapterMath.DiameterByNeighbour(Model, KspiePort, 7.5, 3), Is.EqualTo(7.5));
            // s(1.875) = s(2.5) = 2: both are this end, the nearer to the gabarit
            Assert.That(AdapterMath.DiameterByNeighbour(Model, new[] { 1.875, 2.5, 3.75 }, 1.9, 2), Is.EqualTo(1.875));
            Assert.That(AdapterMath.DiameterByNeighbour(Model, new[] { 1.875, 2.5 }, null, 2), Is.EqualTo(2.5));
        }

        [Test]
        public void TheStepIsTheTablesNotBetweenTheListedProfiles()
        {
            // nearest 2.5 is 0.6 away; half the table step down (2.5 -> 1.875) is 0.3125 — the gabarit is taken. Half
            // the step to the next listed profile (1.25) would be 0.625 and give 2.5.
            Assert.That(By(new[] { 1.25, 2.5 }, 1.9), Is.EqualTo(1.875));
        }

        [Test]
        public void ExactlyHalfTheStepKeepsTheProfile() =>
            // "farther than half the step" — exactly half is not farther
            Assert.That(By(new[] { 2.5 }, 2.8125), Is.EqualTo(2.5));

        [Test]
        public void EquallyNearTheLargerWhateverTheOrder()
        {
            Assert.That(By(new[] { 2.5, 3.125 }, 2.8125), Is.EqualTo(3.125));
            Assert.That(By(new[] { 3.125, 2.5 }, 2.8125), Is.EqualTo(3.125));
        }

        [TestCase(7.5, 7.5)]    // ТЗ: by "the nearest profile" it would be 6.25
        [TestCase(7.47, 7.5)]   // the gabarit goes on the diameter step
        [TestCase(6.5, 6.25)]   // within half the step 6.25 -> 7.5 of the nearest profile
        public void KspiePort750TakesTheGabarit(double gabarit, double expected) =>
            Assert.That(By(KspiePort, gabarit), Is.EqualTo(expected).Within(1e-9));

        [Test]
        public void KspiePort1000TakesTheGabarit()
        {
            // size1, size2, "siz4" (a typo of the mod: unknown, left out), size5, size6; ТЗ: 7.5 by the nearest profile
            Assert.That(By(new[] { 1.25, 2.5, 6.25, 7.5 }, 10.0), Is.EqualTo(10.0));
        }

        // 2.5 m: the step up is 3.125 (half 0.3125), the step down is 1.875 (half 0.3125)
        [TestCase(2.8, 2.5)]
        [TestCase(2.85, 2.875)]
        [TestCase(2.2, 2.5)]
        [TestCase(2.15, 2.125)]
        public void HalfTheStepTowardsTheGabarit(double gabarit, double expected) =>
            Assert.That(By(new[] { 2.5 }, gabarit), Is.EqualTo(expected).Within(1e-9));

        [Test]
        public void UnevenStepsCountOnTheGabaritsSide()
        {
            // 1.25 m: up to 1.5 (half 0.125), down to 0.9375 (half 0.15625). 1.4 is 0.15 above — beyond the half step
            // up, though within the half step down: the gabarit is taken.
            Assert.That(By(new[] { 1.25 }, 1.4), Is.EqualTo(1.375).Within(1e-9));
            Assert.That(By(new[] { 1.25 }, 1.1), Is.EqualTo(1.25).Within(1e-9));
        }

        [Test]
        public void TheEndsOfTheTable()
        {
            // above 10 m there is no next nominal: the step below (8.75 -> 10) stands for it; the limit holds
            Assert.That(By(new[] { 10.0 }, 10.5), Is.EqualTo(10.0));
            Assert.That(By(new[] { 10.0 }, 12.0), Is.EqualTo(10.0));
            Assert.That(By(new[] { 0.125 }, 0.1), Is.EqualTo(0.125));
        }

        [Test]
        public void NoProfileTheGabaritOnTheStep()
        {
            Assert.That(By(new double[0], 3.3), Is.EqualTo(3.3125).Within(1e-9));
            Assert.That(By(null, 0.05), Is.EqualTo(0.125));
            Assert.That(By(new double[0], 14.0), Is.EqualTo(10.0));
        }

        [Test]
        public void NothingToTakeKeepsTheEnd()
        {
            Assert.That(By(new double[0], null), Is.Null);
            Assert.That(By(new double[0], double.NaN), Is.Null);
            Assert.That(By(new double[0], 0), Is.Null);
            // several profiles and nothing to choose by
            Assert.That(By(new[] { 1.25, 2.5 }, null), Is.Null);
        }

        [Test]
        public void OneProfileWithoutAGabarit()
        {
            // a part with one profile and no drag cube (a neighbouring adapter does not come here: the module takes the
            // diameter of its end directly)
            Assert.That(By(new[] { 3.75 }, null), Is.EqualTo(3.75));
            Assert.That(By(new[] { 2.5, 2.5 }, null), Is.EqualTo(2.5));
            Assert.That(By(new[] { 3.75, double.NaN, -1 }, double.PositiveInfinity), Is.EqualTo(3.75));
        }
    }
}
