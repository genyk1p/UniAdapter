using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UniAdapterMod.Core;

namespace UniAdapterMod.Tests
{
    /// <summary>The look of todo/adapter-look-tz.md: Looks.cfg (Ц1–Ц3, Т5–Т6) and the shell's tiling for a texture (Т4).</summary>
    public class AdapterLooksTests
    {
        static string ModDir => Path.Combine(ModelSource.Root, "KSPMods", "UniAdapter", "GameData", "UniAdapter");

        static AdapterLooks Shipped(out List<string> errors)
        {
            RawNode file = ModelSource.ParseCfg(File.ReadAllText(Path.Combine(ModDir, "Looks.cfg")));
            errors = new List<string>();
            return AdapterLooks.Parse(file.All("UNIADAPTER_COLOR"), file.All("UNIADAPTER_TEXTURE"),
                file.All("UNIADAPTER_END"), file.All("UNIADAPTER_INSIDE"), errors);
        }

        [Test]
        public void TheShippedFileHasTheSetOfTheTz()
        {
            AdapterLooks l = Shipped(out List<string> errors);
            Assert.That(errors, Is.Empty);
            // Ц2: the default first — the light grey of 0.6, a texture as drawn
            LookColor d = l.DefaultColor;
            Assert.That(d.Id, Is.EqualTo("none"));
            Assert.That(new[] { d.R, d.G, d.B }, Is.EqualTo(new[] { 0.78, 0.78, 0.80 }));
            Assert.That(new[] { d.TintR, d.TintG, d.TintB }, Is.EqualTo(new[] { 1.0, 1.0, 1.0 }));
            // the highlight of 0.6's material too: old crafts must not turn shinier
            Assert.That((d.Specular, d.Shininess, d.Metal), Is.EqualTo((0.3, 0.3, false)));
            LookColor b = AdapterLooks.BuiltInDefault();
            Assert.That((b.R, b.G, b.B, b.Specular, b.Shininess, b.Metal), Is.EqualTo((d.R, d.G, d.B, d.Specular, d.Shininess, d.Metal)),
                "the built-in fallback is the same light grey");
            Assert.That(l.Colors.Select(c => c.Id),
                Is.EqualTo(new[] { "none", "white", "darkgrey", "black", "orange", "gold", "silver", "olive" }));
            Assert.That(l.Color("gold").Metal && l.Color("silver").Metal, "foil and metal shine in their colour");
            Assert.That(l.Color("white").TintR, Is.EqualTo(l.Color("white").R), "without onTexture the colour tints");
            // Т6: the seven of the set and the relief
            Assert.That(l.Textures.Select(t => t.Id), Is.EqualTo(new[]
                { "smooth", "corrugated", "dark", "foam", "saturn", "saturn_flat", "metallic", "ridged" }));
            Assert.That(l.Texture("saturn").Tile.Around, Is.EqualTo(4), "a paint scheme: four bands around");
            Assert.That(l.Texture("ridged").Main, Is.Null, "relief only");
            Assert.That(l.End?.Main, Is.EqualTo("UniAdapter/Textures/TopDefault"));
            Assert.That(l.Inside?.Main, Is.EqualTo("UniAdapter/Textures/InTex"));
        }

        [Test]
        public void EveryTextureOfTheFileIsInTheModAndNoOtherIs()
        {
            AdapterLooks l = Shipped(out _);
            var used = new HashSet<string>();
            foreach (LookTexture t in l.Textures.Concat(new[] { l.End, l.Inside }))
                foreach (string url in new[] { t.Main, t.Bump }.Where(u => u != null))
                {
                    Assert.That(url, Does.StartWith("UniAdapter/Textures/"), $"{t.Id}: our own copy, not Decoupler Shroud's");
                    string file = Path.Combine(ModelSource.Root, "KSPMods", "UniAdapter", "GameData", url + ".dds");
                    Assert.That(File.Exists(file), $"{t.Id}: {file}");
                    used.Add(Path.GetFileNameWithoutExtension(file));
                }
            string[] shipped = Directory.GetFiles(Path.Combine(ModDir, "Textures"), "*.dds")
                .Select(Path.GetFileNameWithoutExtension).ToArray();
            Assert.That(shipped, Is.EquivalentTo(used), "no texture shipped that no look uses");
            Assert.That(File.Exists(Path.Combine(ModDir, "Textures", "LICENSE-DecouplerShroud.txt")), "Т3: their license");
        }

        [TestCase("en-us.cfg")]
        [TestCase("ru.cfg")]
        public void EveryLookHasANameInBothLanguages(string file)
        {
            AdapterLooks l = Shipped(out _);
            RawNode loc = ModelSource.ParseCfg(File.ReadAllText(Path.Combine(ModDir, "Localization", file)))
                .All("Localization").Single().Nodes.Single().Value;
            var keys = new HashSet<string>(loc.Values.Select(v => v.Key));
            var wanted = l.Colors.Select(c => "#UniAdapter_color_" + c.Id)
                .Concat(l.Textures.Select(t => "#UniAdapter_texture_" + t.Id))
                .Concat(new[] { "#UniAdapter_texture_none", "#UniAdapter_color", "#UniAdapter_texture" });
            foreach (string key in wanted) Assert.That(keys, Does.Contain(key), file);
        }

        static RawNode Node(params string[] kv)
        {
            var n = new RawNode();
            for (int i = 0; i < kv.Length; i += 2) n.Values.Add(new KeyValuePair<string, string>(kv[i], kv[i + 1]));
            return n;
        }

        [Test]
        public void ABadNodeIsSkippedTheOthersStay()
        {
            var errors = new List<string>();
            AdapterLooks l = AdapterLooks.Parse(
                new[]
                {
                    Node("id", "grey", "r", "0.5", "g", "0.5", "b", "0.5"),
                    Node("r", "1", "g", "1", "b", "1"),                                     // no id
                    Node("id", "red", "r", "1.5", "g", "0", "b", "0"),                       // r above 1
                    Node("id", "grey", "r", "0", "g", "0", "b", "0"),                        // second grey
                    Node("id", "blue", "r", "0", "g", "0", "b", "1", "onTexture", "1, 1"),   // two numbers
                    Node("id", "green", "r", "0", "g", "1", "b", "0", "metal", "yes"),       // not a bool
                    Node("id", "teal", "r", "0", "g", "0.5", "b", "0.5", "shininess", "0"),  // below 0.03
                    Node("id", "comma", "r", "0,78", "g", "0", "b", "0"),                    // comma decimal
                    Node("id", "empty", "r", "", "g", "0", "b", "0"),                        // empty value
                    Node("id", "late", "r", "0.1", "g", "0.2", "b", "0.3"),                  // good, after the bad ones
                },
                new[]
                {
                    Node("id", "a", "main", "X/a"),
                    Node("id", "b"),                                       // neither main nor bump
                    Node("id", "c", "main", "X/c", "around", "2.5"),         // not whole
                    Node("id", "d", "main", "X/d", "tile_height", "-1"),     // negative
                    Node("id", "none", "main", "X/n"),                     // the built-in id
                    Node("id", "a", "main", "X/a2"),                       // second a
                    Node("id", "e", "bump", "X/e"),                        // relief only: fine
                    Node("id", "f", "main", "X/f", "aspect", "1.6x"),        // trailing letters
                    Node("id", "g", "main", "X/g", "tile_height", "abc"),    // not a number
                },
                new[] { Node("bump", "X/endnor") },                        // an end without main: plain
                new[] { Node("main", "X/in"), Node("main", "X/in2") },     // two: the first
                errors);
            Assert.That(l.Colors.Select(c => c.Id), Is.EqualTo(new[] { "grey", "late" }), "a bad node never stops the list");
            Assert.That(l.Color("grey").R, Is.EqualTo(0.5), "the first grey wins");
            Assert.That(l.Textures.Select(t => t.Id), Is.EqualTo(new[] { "a", "e" }));
            Assert.That(l.Texture("a").Main, Is.EqualTo("X/a"));
            Assert.That(l.Texture("a").Tile.Height, Is.EqualTo(1.25), "the default tile");
            Assert.That(l.End, Is.Null);
            Assert.That(l.Inside.Main, Is.EqualTo("X/in"));
            Assert.That(errors.Count, Is.EqualTo(17), string.Join("\n", errors));
        }

        [Test]
        public void AMisspeltOrRepeatedKeyIsReportedTheNodeStays()
        {
            var errors = new List<string>();
            AdapterLooks l = AdapterLooks.Parse(
                new[] { Node("id", "grey", "r", "0.5", "g", "0.5", "b", "0.5", "onTexure", "1, 1, 1", "r", "0.9") },
                new[] { Node("id", "a", "mian", "X/a", "bump", "X/an", "spec", "X/as") },
                null, null, errors);
            Assert.That(l.Color("grey").R, Is.EqualTo(0.5), "the first r");
            Assert.That(l.Color("grey").TintR, Is.EqualTo(0.5), "onTexure is not onTexture: the colour tints");
            Assert.That(l.Texture("a").Main, Is.Null, "mian is not main: relief only, but said");
            Assert.That(errors.Count(e => e.Contains("unknown key")), Is.EqualTo(3), string.Join("\n", errors));
            Assert.That(errors.Count(e => e.Contains("twice")), Is.EqualTo(1), string.Join("\n", errors));
        }

        [Test]
        public void NoColourAtAllGivesTheBuiltInGrey()
        {
            var errors = new List<string>();
            AdapterLooks l = AdapterLooks.Parse(null, null, null, null, errors);
            Assert.That(l.Colors.Count, Is.EqualTo(1));
            Assert.That(l.DefaultColor.Id, Is.EqualTo("none"));
            Assert.That(l.DefaultColor.R, Is.EqualTo(0.78));
            Assert.That(l.Texture("none"), Is.Null);
            Assert.That(l.End, Is.Null);
            Assert.That(errors.Count, Is.EqualTo(1));
        }

        // ------------------------------------------------------------------ tiling (Т4)

        static readonly object[] Shapes =
        {
            new object[] { 2.5, 1.25, 1.0 }, new object[] { 10.0, 10.0, 20.0 }, new object[] { 0.125, 0.125, 0.1 },
            new object[] { 0.125, 10.0, 1.35 }, new object[] { 10.0, 10.0, 0.1 }, new object[] { 1.25, 3.75, 1.0 },
            new object[] { 2.5, 2.5, 2.0 },
        };

        // each surface its own aspect, so a surface tiled with another's tile shows
        static readonly Tiling Textured = new Tiling
        {
            Outer = new Tile { Height = 1.25, Aspect = 1.6 },
            End = new Tile { Height = 0, Aspect = 2.5 },
            Inner = new Tile { Height = 1, Aspect = 0.8 },
        };

        [Test]
        public void TileCountsAreWholeAndKeepTheDensity()
        {
            // a 20 m wall: 16 tiles of 1.25 m exactly; around 10 m: 31.4 m / (1.25 × 1.6) = 15.7 -> 16
            AdapterGeometry.TileCounts(new Tile { Height = 1.25, Aspect = 1.6 }, 20, 5, out int around, out int along);
            Assert.That((along, around), Is.EqualTo((16, 16)));
            // Е1's 1 m wall: one tile, 1 m high; around the mean 1.875 m: 5.89 m / 1.6 m = 3.7 -> 4
            AdapterGeometry.TileCounts(new Tile { Height = 1.25, Aspect = 1.6 }, 1, 0.9375, out around, out along);
            Assert.That((along, around), Is.EqualTo((1, 4)));
            // shorter than a tile: still one tile, its width follows the actual height
            AdapterGeometry.TileCounts(new Tile { Height = 1.25, Aspect = 1.6 }, 0.1, 0.0625, out around, out along);
            Assert.That((along, around), Is.EqualTo((1, 2)));
            // a paint scheme: four around whatever the size, one tile over the wall
            AdapterGeometry.TileCounts(new Tile { Height = 0, Around = 4 }, 20, 5, out around, out along);
            Assert.That((along, around), Is.EqualTo((1, 4)));
            // nothing to tile: one, never 0 or a huge number
            AdapterGeometry.TileCounts(new Tile { Height = 1, Aspect = 1 }, 1, 0, out around, out along);
            Assert.That((along, around), Is.EqualTo((1, 1)));
            AdapterGeometry.TileCounts(new Tile { Height = 0.001, Aspect = 0.05 }, 20, 5, out around, out along);
            Assert.That((along, around), Is.EqualTo((1000, 1000)));
        }

        [TestCaseSource(nameof(Shapes))]
        public void NoSeamAroundAndWholeTilesAlong(double dTop, double dBottom, double length)
        {
            MeshData m = AdapterGeometry.Shell(dTop, dBottom, length, Textured);
            int bandVertices = 2 * (AdapterGeometry.Segments + 1);
            Assert.That(m.VertexCount % bandVertices, Is.EqualTo(0));
            for (int band = 0; band < m.VertexCount / bandVertices; band++)
            {
                int first = band * bandVertices, last = first + bandVertices - 2;
                double u0 = m.Uvs[2 * first], u1 = m.Uvs[2 * last];
                Assert.That(u0, Is.EqualTo(0), $"band {band}: the seam starts at 0");
                Assert.That(u1, Is.GreaterThanOrEqualTo(1).And.EqualTo(Math.Round(u1)).Within(1e-4),
                    $"band {band}: a whole number of tiles around, so the seam meets a tile edge");
                // the seam's two vertices are at the same place with the same v
                for (int k = 0; k < 2; k++)
                {
                    int a = first + k, b = last + k;
                    for (int c = 0; c < 3; c++)
                        Assert.That(m.Positions[3 * a + c], Is.EqualTo(m.Positions[3 * b + c]).Within(1e-5));
                    Assert.That(m.Uvs[2 * a + 1], Is.EqualTo(m.Uvs[2 * b + 1]).Within(1e-6));
                }
            }

            // the outer wall (band 0): v from 0 at the bottom up to a whole number of tiles at the top
            double vBottom = m.Uvs[1], vTop = m.Uvs[3];
            double slant = Math.Sqrt(length * length + Math.Pow((dTop - dBottom) / 2, 2));
            Assert.That(vBottom, Is.EqualTo(0));
            Assert.That(vTop, Is.EqualTo(Math.Max(1, Math.Round(slant / 1.25))).Within(1e-5));
        }

        [TestCaseSource(nameof(Shapes))]
        public void TangentsRunAlongUAndBinormalsAlongV(double dTop, double dBottom, double length)
        {
            MeshData m = AdapterGeometry.Shell(dTop, dBottom, length, Textured);
            Assert.That(m.Tangents.Count, Is.EqualTo(4 * m.VertexCount));
            for (int i = 0; i < m.VertexCount; i++)
            {
                // vertices go in pairs across a band: an even one at the edge's start, the odd one after it at its end
                int start = i - i % 2, end = start + 1;
                double[] n = Vec(m.Normals, 3, i), t = Vec(m.Tangents, 4, i);
                double w = m.Tangents[4 * i + 3];
                Assert.That(Math.Abs(w), Is.EqualTo(1));
                Assert.That(Dot(t, t), Is.EqualTo(1).Within(1e-5), "unit tangent");
                Assert.That(Dot(n, t), Is.EqualTo(0).Within(1e-5), "tangent in the surface");
                // +u goes the way the angle grows: to the next vertex around (or from the previous one at the seam)
                int next = (i / 2) % (AdapterGeometry.Segments + 1) == AdapterGeometry.Segments ? i - 2 : i + 2;
                double[] step = Sub(Vec(m.Positions, 3, next), Vec(m.Positions, 3, i));
                double du = m.Uvs[2 * next] - m.Uvs[2 * i];
                if (Dot(step, step) > 1e-12)
                    Assert.That(Math.Sign(Dot(t, step)), Is.EqualTo(Math.Sign(du)), $"vertex {i}: tangent along +u");
                // binormal = cross(normal, tangent) × w goes the way v grows across the band
                double[] across = Sub(Vec(m.Positions, 3, end), Vec(m.Positions, 3, start));
                double dv = m.Uvs[2 * end + 1] - m.Uvs[2 * start + 1];
                double[] b = Cross(n, t);
                Assert.That(Math.Sign(w * Dot(b, across)), Is.EqualTo(Math.Sign(dv)), $"vertex {i}: binormal along +v");
            }
        }

        [TestCaseSource(nameof(Shapes))]
        public void TheSurfacesSplitTheShell(double dTop, double dBottom, double length)
        {
            MeshData m = AdapterGeometry.Shell(dTop, dBottom, length, Textured);
            Assert.That(m.BySurface.Sum(s => s.Count), Is.EqualTo(m.Triangles.Count));
            Assert.That(m.BySurface.All(s => s.Count > 0), "outer wall, ends, inner wall: none empty");
            // what Unity draws are the submeshes: the very triangles of the whole, each once, winding included
            var whole = Triples(m.Triangles);
            var split = m.BySurface.SelectMany(Triples).ToList();
            Assert.That(split, Is.EquivalentTo(whole), "the submeshes are the mesh's triangles, same winding");
            double rt = dTop / 2, rb = dBottom / 2, h = length / 2;
            double Wall(double y) => rb + (rt - rb) * (y + h) / length;
            // the ends are within a flange height of the end planes; the inner wall runs (nearly) the whole length
            double flange = Math.Min(1.5 * AdapterGeometry.WallThickness(Math.Max(dTop, dBottom)), length / 4);
            foreach (int i in m.BySurface[(int)Surface.End])
                Assert.That(Math.Abs(m.Positions[3 * i + 1]), Is.GreaterThanOrEqualTo(h - flange - 1e-6), "an end vertex near an end");
            var innerY = m.BySurface[(int)Surface.Inner].Select(i => (double)m.Positions[3 * i + 1]).ToList();
            Assert.That(innerY.Max() - innerY.Min(), Is.GreaterThanOrEqualTo(length - 2 * flange - 1e-6),
                "the inner wall spans the length between the flanges");
            foreach (int i in m.BySurface[(int)Surface.Outer])
            {
                double x = m.Positions[3 * i], y = m.Positions[3 * i + 1], z = m.Positions[3 * i + 2];
                Assert.That(Math.Sqrt(x * x + z * z), Is.EqualTo(Wall(y)).Within(1e-5), "the outer wall on the generatrix");
            }
            foreach (int i in m.BySurface[(int)Surface.Inner])
            {
                double x = m.Positions[3 * i], y = m.Positions[3 * i + 1], z = m.Positions[3 * i + 2];
                Assert.That(Math.Sqrt(x * x + z * z), Is.LessThan(Wall(y)), "the inner wall inside the outer one");
            }
            // the same mesh as the plain one but for the UV: the look never moves the shell
            MeshData plain = AdapterGeometry.Shell(dTop, dBottom, length);
            Assert.That(plain.Positions, Is.EqualTo(m.Positions));
            Assert.That(plain.Triangles, Is.EqualTo(m.Triangles));
        }

        /// <summary>
        /// Every ring of every surface: u = (tiles around of that surface) × i / segments, the tiles around by
        /// TileCounts from that surface's own tile, length and mean radius; v from 0 to the tiles along — on the walls
        /// from the bottom up, on the ends from the outer edge in. Rebuilt here from the profile, not from Lathe's code.
        /// </summary>
        [TestCaseSource(nameof(Shapes))]
        public void EverySurfaceIsTiledByItsOwnTile(double dTop, double dBottom, double length)
        {
            MeshData m = AdapterGeometry.Shell(dTop, dBottom, length, Textured);
            List<P2> p = AdapterGeometry.Profile(dTop, dBottom, length, out int inner);
            int n = p.Count;
            double Len(int e) => Math.Sqrt(Math.Pow(p[(e + 1) % n].R - p[e].R, 2) + Math.Pow(p[(e + 1) % n].Y - p[e].Y, 2));
            var runs = new[]
            {
                (edges: new[] { 0 }, tile: Textured.Outer, fromStart: true),
                (edges: Enumerable.Range(1, inner - 1).ToArray(), tile: Textured.End, fromStart: true),
                (edges: new[] { inner }, tile: Textured.Inner, fromStart: false),
                (edges: Enumerable.Range(inner + 1, n - inner - 1).ToArray(), tile: Textured.End, fromStart: false),
            };
            int vertex = 0, seg = AdapterGeometry.Segments;
            foreach (var run in runs)
            {
                double total = run.edges.Sum(Len);
                double meanR = run.edges.Sum(e => Len(e) * (p[e].R + p[(e + 1) % n].R) / 2) / total;
                AdapterGeometry.TileCounts(run.tile, total, meanR, out int around, out int along);
                double s = 0;
                foreach (int e in run.edges)
                {
                    double len = Len(e);
                    if (len < 1e-6) continue;
                    double va = along * (run.fromStart ? s : total - s) / total;
                    double vb = along * (run.fromStart ? s + len : total - s - len) / total;
                    for (int i = 0; i <= seg; i++, vertex += 2)
                    {
                        double u = (double)around * i / seg;
                        Assert.That(m.Uvs[2 * vertex], Is.EqualTo(u).Within(1e-4), $"edge {e} ring {i}: u");
                        Assert.That(m.Uvs[2 * vertex + 2], Is.EqualTo(u).Within(1e-4), $"edge {e} ring {i}: u");
                        Assert.That(m.Uvs[2 * vertex + 1], Is.EqualTo(va).Within(1e-4), $"edge {e} ring {i}: v at its start");
                        Assert.That(m.Uvs[2 * vertex + 3], Is.EqualTo(vb).Within(1e-4), $"edge {e} ring {i}: v at its end");
                    }
                    s += len;
                }
            }
            Assert.That(vertex, Is.EqualTo(m.VertexCount), "every vertex checked");
        }

        [Test]
        public void ThePlainShellSpansOneTilePerSurface()
        {
            MeshData m = AdapterGeometry.Shell(2.5, 1.25, 1);
            Assert.That(m.Uvs.Min(), Is.EqualTo(0));
            Assert.That(m.Uvs.Max(), Is.EqualTo(1).Within(1e-6));
        }

        static List<(int, int, int)> Triples(List<int> t) =>
            Enumerable.Range(0, t.Count / 3).Select(k => (t[3 * k], t[3 * k + 1], t[3 * k + 2])).ToList();

        static double[] Vec(List<float> a, int stride, int i) =>
            new double[] { a[stride * i], a[stride * i + 1], a[stride * i + 2] };

        static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];

        static double[] Sub(double[] a, double[] b) => new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };

        static double[] Cross(double[] a, double[] b) =>
            new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
    }
}
