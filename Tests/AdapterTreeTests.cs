using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NUnit.Framework;
using UniAdapterMod.Core;
using static UniAdapterMod.Tests.ModelSource;

namespace UniAdapterMod.Tests
{
    /// <summary>
    /// Material by the tech tree (todo/adapter-tz.md, А5; КТ7). Answers: adapter_r2_out.csv, section "дерево" — the
    /// material rows (p25 — k, extra — tech node, median — tier), the smallest tree states per material (value — k of
    /// the best ordinary, median — k of the best heat-resistant or "нет", extra — open material nodes), the margin of
    /// "a heat-resistant material is never lighter than the ordinary one", and the tree nodes (median — tier).
    /// </summary>
    public class AdapterTreeTests
    {
        static readonly string[] MaterialIds = { "al", "alli", "cfrp", "cfrp2", "ni", "cmc" };

        static string NodeOf(string material) => Row("дерево", "материал " + material)["extra"];

        static double D(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

        static Func<string, bool> Open(IEnumerable<string> nodes)
        {
            var set = new HashSet<string>(nodes);
            return set.Contains;
        }

        static Shape Kt4(MaterialChoice c) => new Shape
        {
            DTop = 5.0, DBottom = 1.875, Length = 4.0, K = 1, Heat = c.Heat, Material = c.Material, Floor = c.Floor,
        };

        [Test]
        public void ModelMaterialsMatchTheTreeRows()
        {
            foreach (string id in MaterialIds)
            {
                Material m = Model.MaterialById(id);
                Assert.That(m, Is.Not.Null, id);
                Assert.That(m.TechNode, Is.EqualTo(NodeOf(id)), id + " node");
                Assert.That(m.K, Is.EqualTo(Num("дерево", "материал " + id, "p25")).Within(1e-9), id + " k");
            }
        }

        [TestCase("al")]
        [TestCase("alli")]
        [TestCase("cfrp")]
        [TestCase("cfrp2")]
        [TestCase("ni")]
        [TestCase("cmc")]
        public void SmallestTreeState(string material)
        {
            string key = "наименьшее состояние с " + material;
            var row = Row("дерево", key);
            string list = row["extra"].Substring(row["extra"].IndexOf(':') + 1);
            var open = Open(list.Split(',').Select(x => NodeOf(x.Trim())));

            MaterialChoice h0 = AdapterMath.ChooseMaterial(Model, "h0", open);
            Assert.That(h0.Heat, Is.EqualTo("h0"), key);
            Assert.That(h0.HeatReset, Is.False, key);
            Assert.That(h0.Floor, Is.Empty, key + " no floor on the ordinary step");
            Assert.That(Model.MaterialById(h0.Material).K, Is.EqualTo(D(row["value"])).Within(1e-9), key + " ordinary");

            MaterialChoice h1 = AdapterMath.ChooseMaterial(Model, "h1", open);
            if (row["median"] == "нет")
            {
                Assert.That(h1.HeatReset, Is.True, key + " heat-resistant step not open");
                Assert.That(h1.Heat, Is.EqualTo("h0"), key);
                Assert.That(h1.Material, Is.EqualTo(h0.Material), key + " reset gives the ordinary choice");
                Assert.That(h1.Floor, Is.Empty, key);
                return;
            }
            Assert.That(h1.HeatReset, Is.False, key);
            Assert.That(h1.Heat, Is.EqualTo("h1"), key);
            Assert.That(Model.MaterialById(h1.Material).K, Is.EqualTo(D(row["median"])).Within(1e-9),
                key + " heat-resistant");
            Assert.That(h1.Floor, Is.EqualTo(h0.Material), key + " floor = the best ordinary");
            // the model's states never hit the floor (margin > 0): km is the heat-resistant material's own
            Result r = AdapterMath.Evaluate(Model, Kt4(h1));
            Assert.That(r.Km, Is.EqualTo(D(row["median"])).Within(1e-9), key + " km");
            Assert.That(r.MaxTemp, Is.EqualTo(Model.HeatTemp("h1")), key + " heat");
        }

        [Test]
        public void FloorMarginAsTheModel()
        {
            // the margin computed by our choice over the model's smallest states equals the model's own number
            double margin = MaterialIds
                .Select(id => Row("дерево", "наименьшее состояние с " + id)["extra"])
                .Select(extra => Open(extra.Substring(extra.IndexOf(':') + 1).Split(',')
                    .Select(x => NodeOf(x.Trim()))))
                .Select(open => AdapterMath.ChooseMaterial(Model, "h1", open))
                .Where(c => !c.HeatReset)
                .Min(c => Model.MaterialById(c.Material).K - Model.MaterialById(c.Floor).K);
            Assert.That(margin, Is.EqualTo(Num("дерево", "защита «жаропрочный не легче обычного»", "value"))
                .Within(5e-4));
        }

        /// <summary>Open nodes up to a tier: the tree node rows and the material rows (both: median — tier).</summary>
        static List<string> NodesUpToTier(double maxTier) => Rows("дерево")
            .Where(r => (!r["key"].Contains(" ") || r["key"].StartsWith("материал ")) &&
                        double.TryParse(r["median"], NumberStyles.Float, CultureInfo.InvariantCulture,
                            out double tier) && tier <= maxTier)
            .Select(r => r["key"].StartsWith("материал ") ? r["extra"] : r["key"])
            .Distinct().ToList();

        [Test]
        public void TierStepsAsTheModel()
        {
            // material tiers of the model: al 1, alli and cfrp 6, ni 7, cfrp2 8, cmc 9
            Assert.That(AdapterMath.ChooseMaterial(Model, "h0", Open(NodesUpToTier(6))).Material, Is.EqualTo("cfrp"));
            MaterialChoice c7 = AdapterMath.ChooseMaterial(Model, "h1", Open(NodesUpToTier(7)));
            Assert.That((c7.Material, c7.Floor, c7.HeatReset), Is.EqualTo(("ni", "cfrp", false)));
            Assert.That(AdapterMath.ChooseMaterial(Model, "h0", Open(NodesUpToTier(8))).Material, Is.EqualTo("cfrp2"));
            MaterialChoice c9 = AdapterMath.ChooseMaterial(Model, "h1", Open(NodesUpToTier(9)));
            Assert.That((c9.Material, c9.Floor), Is.EqualTo(("cmc", "cfrp2")));
        }

        [Test]
        public void Tier1NewPartIsAluminium()
        {
            // КТ7: a new part from the list on tier 1 — aluminium (not 0.62); the heat-resistant step is not open there
            var tier1 = NodesUpToTier(1);
            CollectionAssert.Contains(tier1, "engineering101");
            CollectionAssert.DoesNotContain(tier1, NodeOf("cfrp"));
            CollectionAssert.Contains(NodesUpToTier(6), NodeOf("cfrp"), "the filter sees material nodes");
            MaterialChoice c = AdapterMath.ChooseMaterial(Model, "h0", Open(tier1));
            Assert.That(c.Material, Is.EqualTo("al"));
            // a sandbox blueprint with the heat-resistant step, loaded on tier 1: reset to the ordinary one
            c = AdapterMath.ChooseMaterial(Model, "h1", Open(tier1));
            Assert.That(c.HeatReset, Is.True);
            Assert.That(c.Heat, Is.EqualTo("h0"));
            Assert.That(c.Material, Is.EqualTo("al"));
            Assert.That(AdapterMath.Evaluate(Model, Kt4(c)).MaxTemp, Is.EqualTo(Model.HeatTemp("h0")));
        }

        [Test]
        public void SandboxEverythingOpen()
        {
            // КТ4 "in the sandbox — ceramic 0.376 t"
            MaterialChoice c = AdapterMath.ChooseMaterial(Model, "h1", _ => true);
            Assert.That(c.Material, Is.EqualTo("cmc"));
            Assert.That(c.Floor, Is.EqualTo("cfrp2"));
            Result r = AdapterMath.Evaluate(Model, Kt4(c));
            Assert.That(r.MassT, Is.EqualTo(Num("кт", "КТ4 то же, керамика", "value")).Within(0.376 * 1e-3));
            Assert.That(AdapterMath.ChooseMaterial(Model, "h0", _ => true).Material, Is.EqualTo("cfrp2"));
        }

        [Test]
        public void HeatResistantNeverLighterThanTheOrdinary()
        {
            // ceramic open, the composites not: km = aluminium's 1, not ceramic's 0.667; the heat stays 2 500 K
            MaterialChoice c = AdapterMath.ChooseMaterial(Model, "h1", Open(new[] { NodeOf("al"), NodeOf("cmc") }));
            Assert.That(c.Material, Is.EqualTo("cmc"));
            Assert.That(c.Floor, Is.EqualTo("al"));
            Result r = AdapterMath.Evaluate(Model, Kt4(c));
            Result al = AdapterMath.Evaluate(Model, Kt4(new MaterialChoice { Heat = "h0", Material = "al", Floor = "" }));
            Assert.That(r.Km, Is.EqualTo(1.0));
            Assert.That(r.MassKg, Is.EqualTo(al.MassKg).Within(1e-9));
            Assert.That(r.MaxTemp, Is.EqualTo(Model.HeatTemp("h1")));
        }

        [Test]
        public void NothingOpenAndUnknownStep()
        {
            MaterialChoice c = AdapterMath.ChooseMaterial(Model, "h0", _ => false);
            Assert.That(c.Material, Is.EqualTo("al"));
            c = AdapterMath.ChooseMaterial(Model, "h1", _ => false);
            Assert.That(c.HeatReset, Is.True);
            Assert.That(c.Material, Is.EqualTo("al"));
            // an unknown step id is a broken craft, not a closed step: the first step, no warning of the window
            c = AdapterMath.ChooseMaterial(Model, "h9", _ => true);
            Assert.That(c.Heat, Is.EqualTo("h0"));
            Assert.That(c.HeatReset, Is.False);
            Assert.That(c.Material, Is.EqualTo("cfrp2"));
        }

        [TestCase("h0", "al", "al", "")]        // the ordinary step has no floor
        [TestCase("h1", "cmc", "cfrp2", "cfrp2")]
        [TestCase("h1", "cmc", "ni", "")]       // a floor of the heat-resistant step is not a floor
        [TestCase("h1", "cmc", "xx", "")]       // unknown
        [TestCase("h1", "ni", "", "")]          // a setting from before А5
        [TestCase("h9", "cfrp2", "al", "")]     // unknown step -> ordinary: the floor goes too (else km 1, not 0.62)
        public void NormalizeKeepsOnlyAnOrdinaryFloor(string heat, string material, string floor, string expected)
        {
            var s = new Shape
            {
                DTop = 3.75, DBottom = 2.5, Length = 1.5, K = 1, Heat = heat, Material = material, Floor = floor,
            };
            Shape n = AdapterMath.Normalize(Model, s, out _);
            Assert.That(n.Floor, Is.EqualTo(expected));
            if (expected == "")
                Assert.That(AdapterMath.Evaluate(Model, n).Km, Is.EqualTo(Model.MaterialById(n.Material).K));
        }

        [Test]
        public void LightestNotLastInModelOrder()
        {
            // the model lists each step heaviest first, so "last open" would pass the other tests: reverse the order
            AdapterModel m = AdapterModel.Parse(ModuleNode);
            m.Materials.Reverse();
            Assert.That(AdapterMath.ChooseMaterial(m, "h0", _ => true).Material, Is.EqualTo("cfrp2"));
            Assert.That(AdapterMath.ChooseMaterial(m, "h1", _ => true).Material, Is.EqualTo("cmc"));
            // nothing open: the step's first in model order (now the lightest)
            Assert.That(AdapterMath.ChooseMaterial(m, "h0", _ => false).Material, Is.EqualTo("cfrp2"));
            // equal k: model order
            m.MaterialById("alli").K = 0.62;
            Assert.That(AdapterMath.ChooseMaterial(m, "h0", _ => true).Material, Is.EqualTo("cfrp2"));
            m.Materials.Reverse();
            Assert.That(AdapterMath.ChooseMaterial(m, "h0", _ => true).Material, Is.EqualTo("alli"));
        }

        [Test]
        public void NormalizeOfANullFloor()
        {
            var s = new Shape { DTop = 3.75, DBottom = 2.5, Length = 1.5, K = 1, Heat = "h1", Material = "ni" };
            Assert.That(AdapterMath.Normalize(Model, s, out _).Floor, Is.EqualTo(""));
        }
    }
}
