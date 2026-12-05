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

        /// <summary>The same profiles on a part that also lists a profile the model does not know (mk3, a mod's size):
        /// one known profile is then not the whole part, and the half-step rule holds both ways.</summary>
        static double? ByAmongOthers(double[] profiles, double? gabarit) =>
            AdapterMath.DiameterByNeighbour(Model, profiles, gabarit, otherProfiles: true);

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
            // an engine with a 1.25 m mount and a 1.6 m bell; without the node its one profile holds too (2026-12-05)
            Assert.That(AdapterMath.DiameterByNeighbour(Model, new[] { 1.25 }, 1.6, 1), Is.EqualTo(1.25));
            Assert.That(By(new[] { 1.25 }, 1.6), Is.EqualTo(1.25));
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
        public void ExactlyHalfTheStepKeepsTheProfile()
        {
            // "farther than half the step" — exactly half is not farther
            Assert.That(ByAmongOthers(new[] { 2.5 }, 2.8125), Is.EqualTo(2.5));
            Assert.That(By(new[] { 2.5 }, 2.1875), Is.EqualTo(2.5));
        }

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
            Assert.That(ByAmongOthers(new[] { 2.5 }, gabarit), Is.EqualTo(expected).Within(1e-9));

        [Test]
        public void UnevenStepsCountOnTheGabaritsSide()
        {
            // 1.25 m: up to 1.5 (half 0.125), down to 0.9375 (half 0.15625). 1.4 is 0.15 above — beyond the half step
            // up, though within the half step down: the gabarit is taken.
            Assert.That(ByAmongOthers(new[] { 1.25 }, 1.4), Is.EqualTo(1.375).Within(1e-9));
            Assert.That(ByAmongOthers(new[] { 1.25 }, 1.1), Is.EqualTo(1.25).Within(1e-9));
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

        // ---- one profile and a wider drag cube (todo/adapter-neighbours-fairing-tz.md, 2026-12-05). Parts and numbers
        // from the game's ConfigCache and PartDatabase.cfg (the cube's larger size across the stack axis).

        [Test]
        public void TheFairingBaseOfTheBugIsItsProfile()
        {
            // bluedog.FairingBase.6p25m.SAF: size5, its node to us size 2; the built fairing's cube 8.879 m gave 8.875 m.
            // The module does not ask a fairing's cube (null): the same answer before and after the fairing is built.
            Assert.That(AdapterMath.DiameterByNeighbour(Model, new[] { 6.25 }, 8.879, 2), Is.EqualTo(6.25));
            Assert.That(AdapterMath.DiameterByNeighbour(Model, new[] { 6.25 }, null, 2), Is.EqualTo(6.25));
            // the prefab cube of the same base (7.565 m) — no longer 7.5625
            Assert.That(AdapterMath.DiameterByNeighbour(Model, new[] { 6.25 }, 7.565, 2), Is.EqualTo(6.25));
        }

        [TestCase(new[] { 1.25 }, 5.648, 2, 1.25)]   // Saturn J-2 (bluedog): size1, cube with its thrust structure
        [TestCase(new[] { 2.5 }, 5.762, 1, 2.5)]     // kspiSphericalTank140: a sphere on a 2.5 m ring
        [TestCase(new[] { 2.5 }, 12.96, 1, 2.5)]     // InflatableHeatShield, inflated (was 10 m, the limit)
        [TestCase(new[] { 1.25 }, 7.344, 2, 1.25)]   // KspiInlinePhasedArray
        [TestCase(new[] { 2.5 }, 2.85, -1, 2.5)]     // beyond half the step up, node unknown
        public void OneProfileAWiderGabaritDoesNotOverride(double[] profiles, double gabarit, int node,
            double expected) =>
            Assert.That(AdapterMath.DiameterByNeighbour(Model, profiles, gabarit, node), Is.EqualTo(expected));

        [Test]
        public void OneProfileTooSmallTheNodeAgreesWithTheGabarit()
        {
            // TPtankCube125 (Fuel Tanks Plus): a 1.25 m tank listing size0, nodes size 1, cube 1.28 m: s(1.25) = 1 is our
            // node, s(0.625) = 0 is not — the rule as written, the gabarit (as in 0.6.1)
            Assert.That(AdapterMath.DiameterByNeighbour(Model, new[] { 0.625 }, 1.28, 1), Is.EqualTo(1.25));
            // bluedog.LR87.LH2.Single on its interstage node (size 2, for the 1.875 m Titan stage): cube 1.875 m
            Assert.That(AdapterMath.DiameterByNeighbour(Model, new[] { 1.25 }, 1.875, 2), Is.EqualTo(1.875));
            // bluedog.SOLTAN.SRB (size1p2, node 2, cube 2.202 m — probably its fins): the gabarit, as in 0.6.1; kept
            // deliberately, the node says 2.5 m class
            Assert.That(AdapterMath.DiameterByNeighbour(Model, new[] { 1.5 }, 2.202, 2), Is.EqualTo(2.1875));
        }

        [Test]
        public void OneProfileANarrowerGabaritAsWritten()
        {
            // EC2501-125: a 1.25 m battery (node 1) listing size2 — the cube is right, the profile is not
            Assert.That(AdapterMath.DiameterByNeighbour(Model, new[] { 2.5 }, 1.25, 1), Is.EqualTo(1.25));
            Assert.That(By(new[] { 2.5 }, 2.15), Is.EqualTo(2.125).Within(1e-9));
            // the same part shape with a node of the profile's size: the facing rule comes first, the profile
            Assert.That(AdapterMath.DiameterByNeighbour(Model, new[] { 2.5 }, 1.25, 2), Is.EqualTo(2.5));
        }

        [Test]
        public void SeveralProfilesNoneOfOurNodeAFairingBaseChooses()
        {
            // bluedog.MOL.Adapter.15.125 on its bottom node (size 2): size1, size1p2, size0p5, size0 — s = 1, 1, 1, 0.
            // A fairing's cube is not asked (null): nothing to take; the module then asks again with the stock fairing's
            // base diameter (2 × baseRadius 0.75)
            var mol = new[] { 1.25, 1.5, 0.9375, 0.625 };
            Assert.That(AdapterMath.DiameterByNeighbour(Model, mol, null, 2), Is.Null);
            Assert.That(AdapterMath.DiameterByNeighbour(Model, mol, 1.5, 2), Is.EqualTo(1.5));
            // its top node (size 0): s(0.625) = 0 — the facing rule, the base does not matter
            Assert.That(AdapterMath.DiameterByNeighbour(Model, mol, null, 0), Is.EqualTo(0.625));
        }

        [Test]
        public void OneKnownProfileBesideAnUnknownOneAsWritten()
        {
            // adapterMk3-Size2 (size2, srf, mk3) on its Mk3 end, node 3: the cube's 3.75 m, not the 2.5 m end
            Assert.That(AdapterMath.DiameterByNeighbour(Model, new[] { 2.5 }, 3.75, 3, otherProfiles: true),
                Is.EqualTo(3.75));
            // mk4tail-1 (mk4, size1) on its Mk4 end, node 4
            Assert.That(AdapterMath.DiameterByNeighbour(Model, new[] { 1.25 }, 7.873, 4, otherProfiles: true),
                Is.EqualTo(7.875));
            // their other ends, where our node is the known profile's size: the facing rule
            Assert.That(AdapterMath.DiameterByNeighbour(Model, new[] { 2.5 }, 3.75, 2, otherProfiles: true),
                Is.EqualTo(2.5));
            Assert.That(AdapterMath.DiameterByNeighbour(Model, new[] { 1.25 }, 7.873, 1, otherProfiles: true),
                Is.EqualTo(1.25));
        }

        [Test]
        public void TheProfilesLine()
        {
            bool others;
            Assert.That(AdapterMath.Profiles(Model, "size5", out others), Is.EqualTo(new[] { 6.25 }));
            Assert.That(others, Is.False);
            // "srf" is surface attachment, not a size: the part still has one profile
            Assert.That(AdapterMath.Profiles(Model, " size3 ,srf", out others), Is.EqualTo(new[] { 3.75 }));
            Assert.That(others, Is.False);
            Assert.That(AdapterMath.Profiles(Model, "size2, srf, mk3", out others), Is.EqualTo(new[] { 2.5 }));
            Assert.That(others, Is.True);
            // KSPIE's typo "siz4" is a name the table does not know
            Assert.That(AdapterMath.Profiles(Model, "size1, size2, siz4, size5, size6", out others),
                Is.EqualTo(new[] { 1.25, 2.5, 6.25, 7.5 }));
            Assert.That(others, Is.True);
            Assert.That(AdapterMath.Profiles(Model, null, out others), Is.Empty);
            Assert.That(others, Is.False);
            Assert.That(AdapterMath.Profiles(Model, "srf", out others), Is.Empty);
            Assert.That(others, Is.False);
        }
    }
}
