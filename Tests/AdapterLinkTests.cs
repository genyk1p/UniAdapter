using System;
using System.Globalization;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UniAdapterMod.Core;
using static UniAdapterMod.Tests.ModelSource;

namespace UniAdapterMod.Tests
{
    /// <summary>
    /// The link checkbox "as the stiffest neighbour" (todo/adapter-tz.md А4, ПВ2 Б) against the model's answers:
    /// adapter_r2_out.csv section "галочка" and "предел", adapter_r2_reviewB_calc_out.csv section 3 (a neighbour's
    /// node), adapter_r2_reviewC_calc_out.csv section "кт6" (a neighbouring adapter gives its values without its
    /// checkbox). Rows marked "ПВ2 Б" are the rule in force (link_strength_capped = true in the config); the others are
    /// variant A (no cap), checked with the cap switched off.
    /// </summary>
    public class AdapterLinkTests
    {
        const double Rel = 1e-3;

        static Shape S(double d1, double d2, double length, double k = 1, int offTop = 0, int offBottom = 0) =>
            new Shape
            {
                DTop = d1, DBottom = d2, Length = length, K = k, OffsetTop = offTop, OffsetBottom = offBottom,
                Material = "al", Heat = "h0",
            };

        static readonly Shape E2 = S(3.75, 2.5, 1.5), E3 = S(1.25, 0.625, 0.5);

        static Neighbour N(double kN, int node) => new Neighbour { BreakingForce = kN, BreakingTorque = kN, NodeSize = node };

        static AdapterModel Uncapped
        {
            get
            {
                AdapterModel m = AdapterModel.Parse(ModuleNode);
                m.LinkStrengthCapped = false;
                return m;
            }
        }

        static void Near(double expected, double actual, string what) =>
            Assert.That(actual, Is.EqualTo(expected).Within(Math.Abs(expected) * Rel), what);

        [Test]
        public void ConfigHasTheCap() => Assert.That(Model.LinkStrengthCapped, Is.True, "ПВ2 Б");

        // section "галочка": value — mass kg, median — cost, p25 — k for the mass; note — the gain the window shows
        // before the checkbox is on. Neighbours on the top end with their own node size (stock and KSPIE parts of the
        // rows have node 1, adapter_r2_reviewB_calc_out section 3): below the rule there, so the nodes do not count.
        [TestCase("Е2 с соседом KspieCubicTruss10 (кубическая ферма KSPIE)", "Е2", 10000, 1)]
        [TestCase("Е2 с соседом EnginePlate5 (пластина двигателей Making History EP-12)", "Е2", 2500, 1)]
        [TestCase("Е3 с соседом Decoupler_1 (стоковый разделитель 1,25 м)", "Е3", 150, 1)]
        public void StrengthFromNeighbour(string key, string e, double kN, int node)
        {
            Shape s = e == "Е2" ? E2 : E3;
            var link = Link.From(N(kN, node), null);
            foreach (bool capped in new[] { true, false })
            {
                AdapterModel m = capped ? Model : Uncapped;
                string row = capped ? key + ", ПВ2 Б" : key;
                Result r = AdapterMath.Evaluate(m, s, link);
                Near(Num("галочка", row, "value"), r.MassKg, row + " mass");
                Near(Num("галочка", row, "median"), r.Cost, row + " cost");
                // k is kept with 3 significant digits there (22.2 for 22.22)
                Assert.That(r.K, Is.EqualTo(Num("галочка", row, "p25")).Within(r.K * 2.5e-3), row + " k");
                double gain = r.MassKg - AdapterMath.Evaluate(m, s).MassKg;
                var g = Regex.Match(Row("галочка", row)["note"], @"до включения: ([\d.]+) кг");
                Near(double.Parse(g.Groups[1].Value, CultureInfo.InvariantCulture), gain, row + " gain shown before");
                Assert.That(r.StrengthCapped, Is.EqualTo(capped), row + " capped");
                // p75 — the mass multiplier (3 significant digits); without the cap strength alone is "unusual"
                Assert.That(r.Factor, Is.EqualTo(Num("галочка", row, "p75")).Within(r.Factor * 5e-3), row + " factor");
                Assert.That(r.NeighbourUnusual, Is.EqualTo(!capped), row + " unusual");
                double ordinary = AdapterMath.OrdinaryStrengthKN(m, s.DTop);
                Near(capped ? 2 * ordinary : kN, r.BreakingForceKN, row + " breakingForce");
                Near(capped ? 2 * ordinary : kN, r.BreakingTorqueKN, row + " breakingTorque");
            }
        }

        [Test]
        public void AtTheCapStrengthIsNotUnusual()
        {
            // strength alone gives at most √2 at the cap (ТЗ А4 п. 4): the window then says only "twice the ordinary"
            Result r = AdapterMath.Evaluate(Model, E2, Link.From(N(10000, 1), null));
            Assert.That(r.Factor, Is.EqualTo(Math.Sqrt(2)).Within(1e-9));
            Assert.That(r.NeighbourUnusual, Is.False);
            Assert.That(r.MassBy, Is.EqualTo(MassBy.Strength));
        }

        [Test]
        public void NeighbourIsOurAdapterWithoutItsCheckbox()
        {
            // "Е2 под нашим переходником 6,25 -> 3,75 м без галочки (B2)": its strength by rule 1250 kN (6.25 m), its
            // 3.75 m end node 3 by rule. Variant A — k 2.78; at the cap the same as any strong neighbour.
            Result upper = AdapterMath.Evaluate(Model, S(6.25, 3.75, 2));
            var link = Link.From(new Neighbour
            {
                BreakingForce = upper.BreakingForceKN, BreakingTorque = upper.BreakingTorqueKN, NodeSize = upper.NodeBottom,
            }, null);
            const string key = "Е2 под нашим переходником 6,25 -> 3,75 м без галочки (B2)";
            Result a = AdapterMath.Evaluate(Uncapped, E2, link);
            Near(Num("галочка", key, "value"), a.MassKg, "A mass");
            Near(Num("галочка", key, "p25"), a.K, "A k");
            Near(Num("галочка", "Е2 с соседом KspieCubicTruss10 (кубическая ферма KSPIE), ПВ2 Б", "value"),
                AdapterMath.Evaluate(Model, E2, link).MassKg, "Б mass");
        }

        [Test]
        public void Kt6TakesTheNeighbourAdaptersOwnValues()
        {
            // КТ6: above — our 3.75 -> 3.75 m with the checkbox, bottom node by hand +1 (= 4), own strength 450 kN, a
            // KSPIE cubic truss above it; below — Е2 with the checkbox. Right: Е2 takes 450 kN and node 4 — 309.6 kg.
            Shape upperShape = S(3.75, 3.75, 2, offBottom: 1);
            Result own = AdapterMath.Evaluate(Model, upperShape);
            Assert.That(own.NodeBottom, Is.EqualTo(4));
            Assert.That(own.BreakingForceKN, Is.EqualTo(450).Within(1e-9));
            Result e2 = AdapterMath.Evaluate(Model, E2, Link.From(new Neighbour
            {
                BreakingForce = own.BreakingForceKN, BreakingTorque = own.BreakingTorqueKN, NodeSize = own.NodeBottom,
            }, null));
            Near(ReviewNum("adapter_r2_reviewC_calc_out.csv", "кт6", "сцена-замена: верная ветвь (450 кН, узел 4), кг"),
                e2.MassKg, "КТ6 right branch");
            Assert.That(e2.K, Is.EqualTo(1).Within(1e-9));
            Assert.That(e2.MassBy, Is.EqualTo(MassBy.Nodes));
            Assert.That(e2.NeighbourUnusual, Is.False, "f 1.25 is below √2");

            // What the upper one copied from the truss (capped twice its ordinary) — the wrong branch, 350.2 kg.
            Result copied = AdapterMath.Evaluate(Model, upperShape, Link.From(N(10000, 1), null));
            Result wrong = AdapterMath.Evaluate(Model, E2, Link.From(new Neighbour
            {
                BreakingForce = copied.BreakingForceKN, BreakingTorque = copied.BreakingTorqueKN, NodeSize = 4,
            }, null));
            Near(ReviewNum("adapter_r2_reviewC_calc_out.csv", "кт6", "сцена-замена: неверная ветвь при Б, кг"),
                wrong.MassKg, "КТ6 wrong branch");
        }

        [TestCase(1)]
        [TestCase(2)]
        public void NeighboursNodeWithoutLimit(int node)
        {
            // Е3 under a 0.625 m part with a node larger than the rule (Bluedog ThorAble tank, node 1), ordinary strength.
            Result r = AdapterMath.Evaluate(Model, E3, Link.From(null, N(50, node)));
            string key = $"Е3 с соседом 0,625 м, узел {node}, прочность обычная (ПВ2 A и Б одинаково)";
            Near(ReviewNum("adapter_r2_reviewB_calc_out.csv", "3 галочка узлы", key), r.MassKg, key);
            Assert.That(r.NodeBottom, Is.EqualTo(node));
            Assert.That(r.NodeTop, Is.EqualTo(1), "the free end keeps the rule");
            Assert.That(r.NeighbourUnusual, Is.True, "neighbour unusually strong");
            Assert.That(r.StrengthCapped, Is.False);
            Assert.That(r.MassBy, Is.EqualTo(MassBy.Nodes));
        }

        // adapter_r2_reviewB_calc_out section 3: the small end of a 0.125 -> 10 x 20 m nickel cone at a neighbour with a
        // large node; under the cap the mass is set by the node alone, whatever the neighbour's strength
        [TestCase("ПВ2 Б: 0,125 -> 10 x 20 м никель, малый конец у соседа с узлом 4", 4, 5)]
        [TestCase("ПВ2 Б: 0,125 -> 10 x 20 м никель, малый конец у соседа с узлом 8", 8, 9)]
        [TestCase("ПВ2 Б: 0,125 -> 10 x 20 м никель, малый конец у соседа с узлом 5", 5, 6)]
        public void LargeNeighbourNodeOnTheSmallEnd(string key, int node, double f)
        {
            Shape s = S(0.125, 10, 20);
            s.Material = "ni";
            s.Heat = "h1";
            foreach (double kN in new[] { 50.0, 90000.0 })
            {
                Result r = AdapterMath.Evaluate(Model, s, Link.From(N(kN, node), null));
                Assert.That(r.MassKg / 1000,
                    Is.EqualTo(ReviewNum("adapter_r2_reviewB_calc_out.csv", "3 галочка узлы", key)).Within(0.05), key);
                Assert.That(r.Cost,
                    Is.EqualTo(ReviewNum("adapter_r2_reviewB_calc_out.csv", "3 галочка узлы", key, 1)).Within(1), key);
                Assert.That(r.Factor, Is.EqualTo(f).Within(1e-9));
                Assert.That(r.NodeTop, Is.EqualTo(node));
                Assert.That(r.NodeBottom, Is.EqualTo(8), "the free end by rule");
            }
        }

        [Test]
        public void SmallEndAtOurOwnAdapterWithOffset()
        {
            // "... малый конец у НАШЕГО 10 м с +1 (узел 9)": the neighbour 10 -> 10 m, its bottom node by hand +1
            Result neighbour = AdapterMath.Evaluate(Model, S(10, 10, 20, offBottom: 1));
            Assert.That(neighbour.NodeBottom, Is.EqualTo(9));
            Shape s = S(0.125, 10, 20);
            s.Material = "ni";
            s.Heat = "h1";
            Result r = AdapterMath.Evaluate(Model, s, Link.From(new Neighbour
            {
                BreakingForce = neighbour.BreakingForceKN, BreakingTorque = neighbour.BreakingTorqueKN,
                NodeSize = neighbour.NodeBottom,
            }, null));
            const string key = "ПВ2 Б: 0,125 -> 10 x 20 м никель, малый конец у НАШЕГО 10 м с +1 (узел 9)";
            Assert.That(r.MassKg / 1000,
                Is.EqualTo(ReviewNum("adapter_r2_reviewB_calc_out.csv", "3 галочка узлы", key)).Within(0.05));
            Assert.That(r.Factor, Is.EqualTo(10).Within(1e-9));
        }

        [Test]
        public void NeckBetweenTwoLargeNodes()
        {
            // "шейка 1,25 x 2,5 м между двумя деталями с узлом 8": f takes the larger end (both 9/2), 97 kg without
            const string key = "шейка 1,25 x 2,5 м между двумя деталями с узлом 8 (галочка)";
            Shape s = S(1.25, 1.25, 2.5);
            Assert.That(AdapterMath.Evaluate(Model, s).MassKg, Is.EqualTo(97).Within(0.5), "without the checkbox");
            Result r = AdapterMath.Evaluate(Model, s, Link.From(N(50, 8), N(50, 8)));
            Assert.That(r.MassKg,  // whole kg there
                Is.EqualTo(ReviewNum("adapter_r2_reviewB_calc_out.csv", "3 галочка узлы", key)).Within(0.5), key);
            Assert.That(r.Cost,
                Is.EqualTo(ReviewNum("adapter_r2_reviewB_calc_out.csv", "3 галочка узлы", key, 1)).Within(1));
            Assert.That(r.Factor, Is.EqualTo(4.5).Within(1e-9));
            Assert.That(r.NodeTop + r.NodeBottom, Is.EqualTo(16));
        }

        [TestCase(0.5)]
        [TestCase(2)]
        public void HandKIsReplacedByTheNeighbours(double handK)
        {
            Result e2 = AdapterMath.Evaluate(Model, S(3.75, 2.5, 1.5, k: handK), Link.From(N(10000, 1), null));
            Near(Num("галочка", "Е2 с соседом KspieCubicTruss10 (кубическая ферма KSPIE), ПВ2 Б", "value"), e2.MassKg,
                "Б");
            Assert.That(e2.K, Is.EqualTo(2).Within(1e-9));
            Result e3 = AdapterMath.Evaluate(Uncapped, S(1.25, 0.625, 0.5, k: handK), Link.From(N(150, 1), null));
            Near(Num("галочка", "Е3 с соседом Decoupler_1 (стоковый разделитель 1,25 м)", "value"), e3.MassKg, "A");
            Assert.That(e3.K, Is.EqualTo(3).Within(1e-9));
        }

        [Test]
        public void HandOffsetsWithTheCheckbox()
        {
            // the end with a neighbour takes its node, the hand offset there does not act
            Result withN = AdapterMath.Evaluate(Model, S(1.25, 0.625, 0.5, offBottom: 1), Link.From(null, N(50, 0)));
            Assert.That(withN.NodeBottom, Is.EqualTo(0));
            Near(Num("пример", "Е3", "value"), withN.MassKg, "offset on the neighbour's end ignored");
            // the free end keeps rule + offset (1 + 1 = 2, f 1.5) — and that is the player's, not the neighbour's
            Result free = AdapterMath.Evaluate(Model, S(1.25, 0.625, 0.5, offTop: 1), Link.From(null, N(50, 0)));
            Assert.That(free.NodeTop, Is.EqualTo(2));
            Near(Num("пример", "Е3", "value") * 1.5, free.MassKg, "free end with the hand offset");
            Assert.That(free.NeighbourUnusual, Is.False, "the hand offset is not the neighbour's");
            Assert.That(free.LinkFactor, Is.EqualTo(1).Within(1e-9));
            // nothing attached at all, the 0.625 end +1 by hand: f 2, still not "unusual"
            Result none = AdapterMath.Evaluate(Model, S(1.25, 0.625, 0.5, offBottom: 1), Link.From(null, null));
            Assert.That(none.Factor, Is.EqualTo(2).Within(1e-9));
            Assert.That(none.NeighbourUnusual, Is.False);
        }

        [Test]
        public void LargerEndAtTheBottomAndCapEachSeparately()
        {
            // ordinary by the larger diameter (3.75 m at the bottom: 450 kN); force and torque capped each on its own
            Shape s = S(2.5, 3.75, 1.5);
            var link = Link.From(new Neighbour { BreakingForce = 600, BreakingTorque = 5000, NodeSize = 2 }, null);
            Result b = AdapterMath.Evaluate(Model, s, link);
            Assert.That(b.BreakingForceKN, Is.EqualTo(600).Within(1e-9));
            Assert.That(b.BreakingTorqueKN, Is.EqualTo(900).Within(1e-9));
            Assert.That(b.K, Is.EqualTo(2).Within(1e-9));
            Assert.That(b.StrengthCapped, Is.True);
            Near(Num("галочка", "Е2 с соседом KspieCubicTruss10 (кубическая ферма KSPIE), ПВ2 Б", "value"), b.MassKg,
                "Е2 upside down, at the cap");
            Result a = AdapterMath.Evaluate(Uncapped, s, link);
            Assert.That(a.BreakingTorqueKN, Is.EqualTo(5000).Within(1e-9));
            Assert.That(a.K, Is.EqualTo(5000 / 450.0).Within(1e-9));
            Near(Num("пример", "Е2", "value") * Math.Sqrt(5000 / 450.0), a.MassKg, "A");
        }

        [Test]
        public void ExactlyTwiceTheOrdinaryIsNotCapped()
        {
            Result r = AdapterMath.Evaluate(Model, E3, Link.From(N(100, 1), null));
            Assert.That(r.StrengthCapped, Is.False);
            Assert.That(r.K, Is.EqualTo(2).Within(1e-9));
        }

        [TestCase("цилиндр 2,5 × 1 м, галочка, соседи 22 кН и узлы 0/0", 2.5, 1)]
        [TestCase("цилиндр 5 × 2 м, галочка, соседи 22 кН и узлы 0/0", 5, 2)]
        public void WeakNeighboursFallToTheFloor(string key, double d, double length)
        {
            // k below k_min and nodes below the rule: the mass floor holds (no lower limit on the copied k)
            Result r = AdapterMath.Evaluate(Model, S(d, d, length), Link.From(N(22, 0), N(22, 0)));
            Near(Num("предел", key, "value"), r.MassKg, key);
            Assert.That(r.MassBy, Is.EqualTo(MassBy.Floor));
            Assert.That(r.BreakingForceKN, Is.EqualTo(22).Within(1e-9), "strength is the neighbours'");
            Assert.That(r.NodeTop + r.NodeBottom, Is.EqualTo(0));
        }

        [Test]
        public void GreatestOfEachSeparately()
        {
            var l = Link.From(new Neighbour { BreakingForce = 100, BreakingTorque = 300, NodeSize = 2 },
                new Neighbour { BreakingForce = 200, BreakingTorque = 50, NodeSize = -5 });
            Assert.That(l.BreakingForce, Is.EqualTo(200));
            Assert.That(l.BreakingTorque, Is.EqualTo(300));
            Assert.That(l.NodeTop, Is.EqualTo(2));
            Assert.That(l.NodeBottom, Is.EqualTo(-1), "a nonsense node size is 'unknown'");
            Result r = AdapterMath.Evaluate(Uncapped, E2, l);
            Assert.That(r.BreakingForceKN, Is.EqualTo(200).Within(1e-9));
            Assert.That(r.BreakingTorqueKN, Is.EqualTo(300).Within(1e-9));
            Assert.That(r.K, Is.EqualTo(300 / 450.0).Within(1e-9), "k by the larger of the two");
        }

        [Test]
        public void NoNeighbourKeepsTheHandSetting()
        {
            // the checkbox on, nothing attached: strength by hand k, nodes by rule plus offsets — as without it
            Shape s = S(2.5, 1.25, 1, k: 1.5, offTop: 1);
            Result off = AdapterMath.Evaluate(Model, s);
            Result on = AdapterMath.Evaluate(Model, s, Link.From(null, null));
            Assert.That(on.MassKg, Is.EqualTo(off.MassKg));
            Assert.That(on.BreakingForceKN, Is.EqualTo(off.BreakingForceKN));
            Assert.That(on.NodeTop, Is.EqualTo(off.NodeTop));
            Assert.That(on.NeighbourUnusual, Is.False, "the hand setting is not a neighbour");
        }

        [Test]
        public void OddNeighbourValues()
        {
            // NaN, infinity, 0 or a negative from a broken craft or an odd part never reach the part's strength
            foreach (double bad in new[] { double.NaN, double.PositiveInfinity, 0, -10 })
            {
                Result none = AdapterMath.Evaluate(Model, E2, Link.From(N(bad, 1), null));
                Assert.That(none.BreakingForceKN, Is.EqualTo(450).Within(1e-9), $"{bad}: hand k");
                Result half = AdapterMath.Evaluate(Model, E2,
                    Link.From(new Neighbour { BreakingForce = bad, BreakingTorque = 600, NodeSize = 1 }, null));
                Assert.That(half.BreakingForceKN, Is.EqualTo(600).Within(1e-9), $"{bad}: the other one stands for it");
                Assert.That(half.BreakingTorqueKN, Is.EqualTo(600).Within(1e-9));
            }
        }
    }
}
