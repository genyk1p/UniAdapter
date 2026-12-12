using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UniAdapterMod.Core;
using static UniAdapterMod.Tests.ModelSource;

namespace UniAdapterMod.Tests
{
    /// <summary>
    /// Formulas against the economy model's own answers (tools/wolf_economy/economy/adapter_r2_out.csv; the CSV keeps
    /// 4 significant digits, hence the relative tolerance). Shapes of the examples — todo/adapter-tz.md and the CSV text.
    /// </summary>
    public class AdapterMathTests
    {
        const double Rel = 1e-3;

        static Shape S(double d1, double d2, double length, double k = 1, int offTop = 0, int offBottom = 0,
            string material = "al", string heat = "h0") =>
            new Shape
            {
                DTop = d1, DBottom = d2, Length = length, K = k, OffsetTop = offTop, OffsetBottom = offBottom,
                Material = material, Heat = heat,
            };

        static void Near(double expected, double actual, string what) =>
            Assert.That(actual, Is.EqualTo(expected).Within(Math.Abs(expected) * Rel), what);

        // section "пример": value — mass kg, median — cost (mastered), funds
        [TestCase("Е1", 2.5, 1.25, 1.0)]
        [TestCase("Е2", 3.75, 2.5, 1.5)]
        [TestCase("Е3", 1.25, 0.625, 0.5)]
        [TestCase("Е4", 6.25, 4.25, 3.5)]
        [TestCase("Е5", 6.25, 6.25, 3.578)]
        [TestCase("Е6", 6.25, 5.0, 4.506)]
        [TestCase("Е7", 5.0, 4.25, 3.904)]
        [TestCase("Е8", 1.875, 1.25, 1.0)]
        [TestCase("Е9", 2.5, 0.625, 1.0)]
        public void Example(string key, double d1, double d2, double length)
        {
            var r = AdapterMath.Evaluate(Model, S(d1, d2, length));
            Near(Num("пример", key, "value"), r.MassKg, key + " mass");
            Near(Num("пример", key, "median"), r.Cost, key + " cost");
            StringAssert.Contains($"узлы {r.NodeTop}/{r.NodeBottom}", Row("пример", key)["extra"], key + " nodes");
        }

        [TestCase("Е1", 2.5, 1.25, 1.0)]
        [TestCase("Е2", 3.75, 2.5, 1.5)]
        [TestCase("Е4", 6.25, 4.25, 3.5)]
        public void Variants(string e, double d1, double d2, double length)
        {
            void Check(string variant, Shape s)
            {
                var r = AdapterMath.Evaluate(Model, s);
                string key = e + " " + variant;
                Near(Num("пример", key, "value"), r.MassKg, key + " mass");
                Near(Num("пример", key, "median"), r.Cost, key + " cost");
                StringAssert.Contains($"узлы {r.NodeTop}/{r.NodeBottom}", Row("пример", key)["extra"], key + " nodes");
                string extra = Row("пример", key)["extra"];
                StringAssert.Contains($"нагрев {r.MaxTemp:0} K", extra, key + " heat");
                var bf = Regex.Match(extra, @"прочность ([\d.]+) кН");
                Near(double.Parse(bf.Groups[1].Value, CultureInfo.InvariantCulture), r.BreakingForceKN, key + " strength");
                // the model marks a mass set by the floor: "упёрлось в нижний предел"
                Assert.That(r.MassBy == MassBy.Floor, Is.EqualTo(extra.Contains("нижний предел")), key + " floor");
            }
            // max(√k, f nodes), not a product: k below 1 with nodes −1 (f < 1) falls to the floor; k 2 with nodes +1
            Check("прочность ×0,5", S(d1, d2, length, k: 0.5));
            Check("прочность ×0,5 и узлы −1", S(d1, d2, length, k: 0.5, offTop: -1, offBottom: -1));
            Check("углепластик-2, прочность ×2, узлы +1", S(d1, d2, length, k: 2, offTop: 1, offBottom: 1,
                material: "cfrp2"));
            Check("Al-Li", S(d1, d2, length, material: "alli"));
            Check("углепластик", S(d1, d2, length, material: "cfrp"));
            Check("углепластик-2", S(d1, d2, length, material: "cfrp2"));
            Check("жаропрочный никель", S(d1, d2, length, material: "ni", heat: "h1"));
            Check("жаропрочный керамика", S(d1, d2, length, material: "cmc", heat: "h1"));
            Check("прочность ×2", S(d1, d2, length, k: 2));
            Check("узлы +1", S(d1, d2, length, offTop: 1, offBottom: 1));
            Check("узлы −1", S(d1, d2, length, offTop: -1, offBottom: -1));
        }

        // section "кт": value — mass t, median — cost; extra — nodes, strength, temperature
        [TestCase("КТ1 Е1", 2.5, 1.25, 1.0, 0, 0, "al", "h0")]
        [TestCase("КТ1 Е2", 3.75, 2.5, 1.5, 0, 0, "al", "h0")]
        [TestCase("КТ1 Е3", 1.25, 0.625, 0.5, 0, 0, "al", "h0")]
        [TestCase("КТ2 Е4", 6.25, 4.25, 3.5, 0, 0, "al", "h0")]
        [TestCase("КТ2 Е8 узлы 2/1", 1.875, 1.25, 1.0, 0, 0, "al", "h0")]
        [TestCase("КТ2 Е8 верх −1 (1/1)", 1.875, 1.25, 1.0, -1, 0, "al", "h0")]
        [TestCase("КТ2 Е8 оба −1 (1/0)", 1.875, 1.25, 1.0, -1, -1, "al", "h0")]
        [TestCase("КТ2 Е8 оба +1 (3/2)", 1.875, 1.25, 1.0, 1, 1, "al", "h0")]
        [TestCase("КТ4 5 -> 1,875 × 4 м, никель, без галочки", 5.0, 1.875, 4.0, 0, 0, "ni", "h1")]
        [TestCase("КТ4 то же, керамика", 5.0, 1.875, 4.0, 0, 0, "cmc", "h1")]
        [TestCase("КТ5 кольцо 10 × 0,1 м", 10.0, 10.0, 0.1, 0, 0, "al", "h0")]
        [TestCase("КТ5 отсек вокруг двигателя 2,5 × 2 м", 2.5, 2.5, 2.0, 0, 0, "al", "h0")]
        [TestCase("КТ1 Е1", 1.25, 2.5, 1.0, 0, 0, "al", "h0", true)]   // the larger end at the bottom
        public void ControlPoint(string key, double d1, double d2, double length, int offTop, int offBottom,
            string material, string heat, bool flipped = false)
        {
            var r = AdapterMath.Evaluate(Model, S(d1, d2, length, 1, offTop, offBottom, material, heat));
            string extra = Row("кт", key)["extra"];
            Near(Num("кт", key, "value"), r.MassT, key + " mass");
            Near(Num("кт", key, "median"), r.Cost, key + " cost");
            string nodes = flipped ? $"{r.NodeBottom}/{r.NodeTop}" : $"{r.NodeTop}/{r.NodeBottom}";
            StringAssert.Contains($"узлы {nodes};", extra, key + " nodes");
            var bf = Regex.Match(extra, @"breakingTorque ([\d.]+) кН");
            Near(double.Parse(bf.Groups[1].Value, CultureInfo.InvariantCulture), r.BreakingForceKN, key + " strength");
            var t = Regex.Match(extra, @"skinMaxTemp ([\d.]+) K");
            Near(double.Parse(t.Groups[1].Value, CultureInfo.InvariantCulture), r.MaxTemp, key + " heat");
        }

        [Test]
        public void FloorAtLowStrength()
        {
            // предел: cylinder 0.625 x 0.5 m, k 0.5 — value: mass with the floor, kg (here equal to the mass without
            // it: σ is at its minimum). The floor that really bites — Variants, "Е1 прочность ×0,5 и узлы −1".
            var r = AdapterMath.Evaluate(Model, S(0.625, 0.625, 0.5, k: 0.5));
            Near(Num("предел", "цилиндр 0,625 × 0,5 м, k 0,5", "value"), r.MassKg, "mass");
        }

        // sections "прочность" and "узлы": key — diameter, value — the rule ПП5 (kN) / ПП4 (node size). The model writes a
        // row for each diameter the build's visible parts have, so the list follows the build (the 0.125 m row left with
        // the hidden Bluedog parts, model run 2026-12-10): every row there is checked, not a fixed list.
        static IEnumerable<string> RuleDiameters() =>
            ModelSource.Rows("прочность").Select(r => r["key"]).OrderBy(k => double.Parse(k, CultureInfo.InvariantCulture));

        [Test]
        public void RuleRowsCoverTheSizes()
        {
            var strength = RuleDiameters().ToList();
            var nodes = ModelSource.Rows("узлы").Select(r => r["key"]).ToList();
            Assert.That(nodes, Is.EquivalentTo(strength), "«узлы» and «прочность» have the same diameters");
            // no row count: the rarer sizes (0.3125, 0.9375, 1.5, 3.125, 4.25) come from Bluedog parts only and may go
            // with a cull; the common sizes stay and keep RulesByDiameter from running empty
            foreach (string d in new[] { "0.625", "1.25", "2.5", "3.75", "5" })
                Assert.That(strength, Does.Contain(d), "the common sizes are among the rows");
        }

        [TestCaseSource(nameof(RuleDiameters))]
        public void RulesByDiameter(string d)
        {
            double dm = double.Parse(d, CultureInfo.InvariantCulture);
            Near(Num("прочность", d, "value"), AdapterMath.OrdinaryStrengthKN(Model, dm), "ordinary strength " + d);
            Assert.That(AdapterMath.NodeSizeByRule(Model, dm), Is.EqualTo((int)Num("узлы", d, "value")), "s(D) " + d);
        }

        [Test]
        public void StrengthBelowTheSmallestRow()
        {
            // 0.125 m, the smallest diameter the adapter offers (ТЗ А2 п. 2): no row since the build has no such parts.
            // ПП5 50 × max(1, (D / 1.25)²) kN — the floor of 1 holds here (without it 0.5 kN). The node size at 0.125 is
            // NodeSizeRule's case.
            Near(50, AdapterMath.OrdinaryStrengthKN(Model, 0.125), "ordinary strength 0.125");
        }

        // section "узел0": value — rule, median — smallest available (offset −1, not below 0), p25 — largest (+1)
        [TestCase("0.1875")] [TestCase("0.625")] [TestCase("0.875")] [TestCase("0.9375")] [TestCase("1.25")]
        public void NodeSizeRange(string d)
        {
            double dm = double.Parse(d, CultureInfo.InvariantCulture);
            Assert.That(AdapterMath.NodeSize(Model, dm, -1), Is.EqualTo((int)Num("узел0", d, "median")));
            Assert.That(AdapterMath.NodeSize(Model, dm, 1), Is.EqualTo((int)Num("узел0", d, "p25")));
        }

        [Test]
        public void LargerEndAtTheBottom()
        {
            // strength and the length limit take the larger diameter, wherever it is
            var r = AdapterMath.Evaluate(Model, S(1.25, 2.5, 1));
            Assert.That(r.BreakingForceKN, Is.EqualTo(200).Within(1e-9));
            var s = AdapterMath.Normalize(Model, S(1.25, 2.5, 6.0), out bool pulled);
            Assert.That(s.Length, Is.EqualTo(5.0).Within(1e-9));
            Assert.That(pulled, Is.True);
        }

        [TestCase("никель, k 2, узлы +1", "ni", "h1")]
        [TestCase("керамика, k 2, узлы +1", "cmc", "h1")]
        public void Largest(string key, string material, string heat)
        {
            var r = AdapterMath.Evaluate(Model, S(10, 10, 20, k: 2, offTop: 1, offBottom: 1, material, heat));
            Near(Num("наибольшая", key, "value"), r.MassT, key + " mass");
            Near(Num("наибольшая", key, "median"), r.Cost, key + " cost");
        }

        [Test]
        public void RefCostIsTheFormula()
        {
            // ТЗ А7 п. 2: ref_cost of the config = cost of 10 -> 10 m x 20 m, aluminium, ordinary, k 1, nodes by rule
            var r = AdapterMath.Evaluate(Model, S(10, 10, 20));
            Assert.That(Model.RefCost, Is.EqualTo(r.Cost).Within(0.5), "ref_cost in the config (whole funds)");
            Near(Num("наибольшая", "алюминий, обычный (исходная конфигурация)", "value"), r.MassT, "mass");
            Near(Num("опыт", "исходная конфигурация (ref_cost)", "median"), r.Cost, "cost");
            Assert.That(r.NodeTop, Is.EqualTo(8));
        }

        // кт3: value — shortest length on the 0.05 m step at slope <= 75°, median — mass kg
        [TestCase("кольцо 2,5 × 0,1 м, обычный (r1)", 2.5, 2.5, "al", "h0")]
        [TestCase("кольцо 2,5 × 0,1 м, никель (r1)", 2.5, 2.5, "ni", "h1")]
        [TestCase("тупой конус 0.125 -> 2,5 м, никель (КТ3)", 0.125, 2.5, "ni", "h1")]
        [TestCase("тупой конус 0.125 -> 2,5 м, керамика (КТ3)", 0.125, 2.5, "cmc", "h1")]
        [TestCase("тупой конус 0.125 -> 2,5 м, алюминий", 0.125, 2.5, "al", "h0")]
        public void ShortestAndBlunt(string key, double d1, double d2, string material, string heat)
        {
            var s = AdapterMath.Normalize(Model, S(d1, d2, 0.05, material: material, heat: heat), out bool pulled);
            Near(Num("кт3", key, "value"), s.Length, key + " shortest length");
            Assert.That(pulled, Is.True, "0.05 m is below every limit");
            var r = AdapterMath.Evaluate(Model, s);
            Near(Num("кт3", key, "median"), r.MassKg, key + " mass");
            Assert.That(AdapterMath.HalfAngleDeg(d1, d2, s.Length), Is.LessThanOrEqualTo(Model.HalfAngleMaxDeg));
        }

        [TestCase(0.125, 0)]
        [TestCase(0.625, 0)]
        [TestCase(0.9375, 1)]  // 0.75 -> 1
        [TestCase(1.25, 1)]
        [TestCase(1.875, 2)]   // 1.5 -> 2, half up
        [TestCase(3.125, 3)]   // 2.5 -> 3
        [TestCase(4.25, 3)]    // 3.4 -> 3
        [TestCase(6.25, 5)]
        [TestCase(10.0, 8)]
        public void NodeSizeRule(double d, int size) => Assert.That(AdapterMath.NodeSizeByRule(Model, d), Is.EqualTo(size));

        [Test]
        public void NodeSizeNeverBelowZero()
        {
            // КТ8: Е3 — at the 0.625 m end the offset −1 gives nothing (size stays 0); at 1.25 m sizes 0…2
            Assert.That(AdapterMath.NodeSize(Model, 0.625, -1), Is.EqualTo(0));
            Assert.That(AdapterMath.NodeSize(Model, 1.25, -1), Is.EqualTo(0));
            Assert.That(AdapterMath.NodeSize(Model, 1.25, 1), Is.EqualTo(2));
            Assert.That(AdapterMath.NodeSize(Model, 1.25, 5), Is.EqualTo(2), "offset clamped to +1");
        }

        [Test]
        public void NormalizeLimits()
        {
            var s = AdapterMath.Normalize(Model, S(12, 0.1, 1.0, k: 3.1), out bool pulled);
            Assert.That(s.DTop, Is.EqualTo(10.0));
            Assert.That(s.DBottom, Is.EqualTo(0.125));
            Assert.That(s.K, Is.EqualTo(2.0));
            // 9.875 / 2 / tan 75° = 1.323 -> 1.35 on the 0.05 m step
            Assert.That(s.Length, Is.EqualTo(1.35).Within(1e-9), "pulled up to the slope limit");
            Assert.That(pulled, Is.True);

            s = AdapterMath.Normalize(Model, S(2.53, 1.25, 6.0), out pulled);
            Assert.That(s.DTop, Is.EqualTo(2.5), "diameter on the 1/16 m grid");
            Assert.That(s.Length, Is.EqualTo(5.0).Within(1e-9), "not longer than 2 x larger diameter");
            Assert.That(pulled, Is.True);

            s = AdapterMath.Normalize(Model, S(2.5, 1.25, 1.02, k: 1.1), out pulled);
            Assert.That(s.Length, Is.EqualTo(1.0).Within(1e-9), "rounding to the step is not a pull");
            Assert.That(s.K, Is.EqualTo(1.0));
            Assert.That(pulled, Is.False);

            s = AdapterMath.Normalize(Model, S(2.5, 1.25, 1.0, material: "unobtainium", heat: "h9"), out _);
            Assert.That(s.Material, Is.EqualTo("al"));
            Assert.That(s.Heat, Is.EqualTo("h0"));

            // the material belongs to the heat step: 2500 K at aluminium's mass would be a 43 % discount (review A2)
            s = AdapterMath.Normalize(Model, S(3.75, 2.5, 1.5, material: "al", heat: "h1"), out _);
            Assert.That(s.Material, Is.EqualTo("ni"));
            Near(Num("пример", "Е2 жаропрочный никель", "value"), AdapterMath.Evaluate(Model, s).MassKg, "h1 mass");
            s = AdapterMath.Normalize(Model, S(3.75, 2.5, 1.5, material: "ni", heat: "h0"), out _);
            Assert.That(s.Material, Is.EqualTo("al"));
            s = AdapterMath.Normalize(Model, S(3.75, 2.5, 1.5, material: "cmc", heat: "h1"), out _);
            Assert.That(s.Material, Is.EqualTo("cmc"), "a material of the chosen step is kept");

            s = AdapterMath.Normalize(Model, S(2.5, 1.25, 1.0, k: 0.2), out _);
            Assert.That(s.K, Is.EqualTo(0.5), "k not below k_min");
            s = AdapterMath.Normalize(Model, S(2.5, 1.25, 1.0, k: 0), out _);
            Assert.That(s.K, Is.EqualTo(0.5), "k 0 would make a 0 kN joint");
            s = AdapterMath.Normalize(Model, S(2.5, 1.25, 1.0, offTop: 3, offBottom: -3), out _);
            Assert.That((s.OffsetTop, s.OffsetBottom), Is.EqualTo((1, -1)));

            // ТЗ А2 п. 3: at an end with s = 0 the offset −1 is not offered — a stored −1 there becomes 0, or it would
            // act unseen once the diameter grows past 0.9 m
            s = AdapterMath.Normalize(Model, S(1.25, 0.625, 0.5, offTop: -1, offBottom: -1), out _);
            Assert.That((s.OffsetTop, s.OffsetBottom), Is.EqualTo((-1, 0)));
        }

        [Test]
        public void NaNNeverReachesTheResult()
        {
            var s = AdapterMath.Normalize(Model, S(double.NaN, 1.25, double.NaN, k: double.PositiveInfinity), out _);
            var r = AdapterMath.Evaluate(Model, s);
            Assert.That(AdapterMath.IsFinite(r.MassT) && r.MassT > 0, Is.True, "mass " + r.MassT);
            Assert.That(AdapterMath.IsFinite(r.BreakingForceKN) && r.BreakingForceKN > 0, Is.True);
            Assert.That(s.DTop, Is.EqualTo(Model.DMin));
            Assert.That(s.K, Is.EqualTo(1));
        }

        [Test]
        public void SenselessModelDoesNotLoad()
        {
            var node = ModuleNode;
            node.Values.RemoveAll(v => v.Key == "l_step_m");
            node.Values.Add(new System.Collections.Generic.KeyValuePair<string, string>("l_step_m", "0"));
            var ex = Assert.Throws<FormatException>(() => AdapterModel.Parse(node));
            StringAssert.Contains("l_step_m", ex.Message);
        }

        [Test]
        public void MassDrivenBy()
        {
            Assert.That(AdapterMath.Evaluate(Model, S(2.5, 1.25, 1)).MassBy, Is.EqualTo(MassBy.Base));
            Assert.That(AdapterMath.Evaluate(Model, S(2.5, 1.25, 1, k: 2)).MassBy, Is.EqualTo(MassBy.Strength));
            Assert.That(AdapterMath.Evaluate(Model, S(2.5, 1.25, 1, offTop: 1)).MassBy, Is.EqualTo(MassBy.Nodes));
            Assert.That(AdapterMath.Evaluate(Model, S(0.625, 0.625, 0.5, k: 0.5)).MassBy, Is.Not.EqualTo(MassBy.Strength));
        }

        [Test]
        public void ModelWithoutANumberDoesNotLoad()
        {
            var node = ModuleNode;
            node.Values.RemoveAll(v => v.Key == "c_sqrt");
            var ex = Assert.Throws<FormatException>(() => AdapterModel.Parse(node));
            StringAssert.Contains("c_sqrt", ex.Message);
        }

        [Test]
        public void PrefabConfigMatchesItsShape()
        {
            // The PART's mass, cost, nodes, strength and heat must be what the module computes for the prefab's own
            // persistent values (written by the generator into the same MODULE).
            var part = PartNode;
            var mod = ModuleNode;
            double D(string k) => double.Parse(mod.Get(k), CultureInfo.InvariantCulture);
            var s = S(D("diameterTop"), D("diameterBottom"), D("length"), D("strengthK"),
                int.Parse(mod.Get("nodeOffsetTop")), int.Parse(mod.Get("nodeOffsetBottom")), mod.Get("material"),
                mod.Get("heatStep"));
            var r = AdapterMath.Evaluate(Model, s);
            double P(string k) => double.Parse(part.Get(k), CultureInfo.InvariantCulture);
            Assert.That(P("mass"), Is.EqualTo(r.MassT).Within(0.00005));
            Assert.That(P("cost"), Is.EqualTo(r.Cost).Within(0.5));
            Assert.That(P("breakingForce"), Is.EqualTo(r.BreakingForceKN));
            Assert.That(P("maxTemp"), Is.EqualTo(r.MaxTemp));
            StringAssert.EndsWith($", {r.NodeTop}", part.Get("node_stack_top"));
            StringAssert.EndsWith($", {r.NodeBottom}", part.Get("node_stack_bottom"));
            StringAssert.StartsWith("0, " + (s.Length / 2).ToString(CultureInfo.InvariantCulture) + ", 0",
                part.Get("node_stack_top"));
        }
    }
}
