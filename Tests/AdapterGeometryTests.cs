using System;
using System.Collections.Generic;
using NUnit.Framework;
using UniAdapterMod.Core;

namespace UniAdapterMod.Tests
{
    /// <summary>Geometry of todo/adapter-tz.md А3: the wall profile and its mesh, the drag caps, the collider pieces, the
    /// share of the ends covered by the neighbours, parts on the wall following it.</summary>
    public class AdapterGeometryTests
    {
        // (top, bottom, length): Е1, Е2, Е4, the КТ5 compartment and ring, the flattest cone (ПП14), the КТ3 blunt cone,
        // the smallest, the largest, the larger end at the bottom
        static readonly object[] Shapes =
        {
            new object[] { 2.5, 1.25, 1.0 }, new object[] { 3.75, 2.5, 1.5 }, new object[] { 6.25, 4.25, 3.5 },
            new object[] { 2.5, 2.5, 2.0 }, new object[] { 10.0, 10.0, 0.1 }, new object[] { 0.125, 10.0, 1.35 },
            new object[] { 0.125, 2.5, 0.35 }, new object[] { 0.125, 0.125, 0.1 }, new object[] { 10.0, 10.0, 20.0 },
            new object[] { 1.25, 3.75, 1.0 }, new object[] { 0.125, 10.0, 5.0 },  // long steep cone: inner radius clamped
        };

        [TestCaseSource(nameof(Shapes))]
        public void ProfileIsASimpleClosedLoopWithOpenEnds(double dTop, double dBottom, double length)
        {
            List<P2> p = AdapterGeometry.Profile(dTop, dBottom, length);
            double h = length / 2;
            Assert.That(p[0].R, Is.EqualTo(dBottom / 2).Within(1e-12), "starts at the outer bottom edge");
            Assert.That(p[1].R, Is.EqualTo(dTop / 2).Within(1e-12), "outer wall up to the top edge");
            Assert.That(p[1].Y, Is.EqualTo(h).Within(1e-12));
            double area = 0;
            for (int i = 0; i < p.Count; i++)
            {
                P2 a = p[i], b = p[(i + 1) % p.Count];
                Assert.That(a.R, Is.GreaterThanOrEqualTo(0), $"point {i} {a}");
                Assert.That(Math.Abs(a.Y), Is.LessThanOrEqualTo(h + 1e-9), $"point {i} {a} out of the ends");
                area += a.R * b.Y - b.R * a.Y;
            }
            Assert.That(area, Is.GreaterThan(0), "counter-clockwise, so the normals point out of the wall");

            // the inner side at each end is inside the outer edge and leaves the end open
            double innerTop = double.MaxValue, innerBottom = double.MaxValue;
            foreach (P2 q in p)
            {
                if (Math.Abs(q.Y - h) < 1e-9) innerTop = Math.Min(innerTop, q.R);
                if (Math.Abs(q.Y + h) < 1e-9) innerBottom = Math.Min(innerBottom, q.R);
            }
            // the hole is at least a fifth of the end's radius (a flange lip may reach that far in, the wall half way)
            Assert.That(innerTop, Is.LessThan(dTop / 2).And.GreaterThanOrEqualTo(0.2 * dTop / 2 - 1e-9),
                "top end: a wall and a hole");
            Assert.That(innerBottom, Is.LessThan(dBottom / 2).And.GreaterThanOrEqualTo(0.2 * dBottom / 2 - 1e-9),
                "bottom end: a wall and a hole");

            // no two edges cross (the flanges fit inside the wall)
            for (int i = 0; i < p.Count; i++)
                for (int j = i + 2; j < p.Count; j++)
                {
                    if (i == 0 && j == p.Count - 1) continue;  // neighbours through the closing edge
                    Assert.That(Cross(p[i], p[(i + 1) % p.Count], p[j], p[(j + 1) % p.Count]), Is.False,
                        $"edges {i} and {j} cross: {string.Join(" ", p)}");
                }
        }

        [TestCaseSource(nameof(Shapes))]
        public void ShellFacesOutwardAndHasTheSize(double dTop, double dBottom, double length)
        {
            MeshData m = AdapterGeometry.Shell(dTop, dBottom, length);
            AssertWindingFollowsNormals(m);
            double maxR = 0, minY = double.MaxValue, maxY = double.MinValue;
            for (int i = 0; i < m.VertexCount; i++)
            {
                double x = m.Positions[3 * i], y = m.Positions[3 * i + 1], z = m.Positions[3 * i + 2];
                maxR = Math.Max(maxR, Math.Sqrt(x * x + z * z));
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
                double nx = m.Normals[3 * i], ny = m.Normals[3 * i + 1], nz = m.Normals[3 * i + 2];
                Assert.That(Math.Sqrt(nx * nx + ny * ny + nz * nz), Is.EqualTo(1).Within(1e-5), "unit normal");
            }
            Assert.That(maxR, Is.EqualTo(Math.Max(dTop, dBottom) / 2).Within(1e-5), "outer radius = the larger end");
            Assert.That(minY, Is.EqualTo(-length / 2).Within(1e-6), "bottom end at the bottom node");
            Assert.That(maxY, Is.EqualTo(length / 2).Within(1e-6), "top end at the top node");
            Assert.That(m.VertexCount, Is.LessThan(65000), "16-bit indices are enough");

            // Faces point out of the material, and the mesh is the closed solid of the profile: the signed volume
            // Σ a·(b×c)/6 (positive only with outward faces) equals the revolved profile's volume 2π·area·R̄ (Pappus);
            // 48 flat segments lose sin(2π/48)/(2π/48) of it
            double vol = 0;
            for (int t = 0; t < m.Triangles.Count; t += 3)
            {
                double[] a = P(m, m.Triangles[t]), b = P(m, m.Triangles[t + 1]), c = P(m, m.Triangles[t + 2]);
                vol += (a[0] * (b[1] * c[2] - b[2] * c[1]) - a[1] * (b[0] * c[2] - b[2] * c[0]) +
                        a[2] * (b[0] * c[1] - b[1] * c[0])) / 6;
            }
            List<P2> p = AdapterGeometry.Profile(dTop, dBottom, length);
            double area = 0, momentR = 0;
            for (int i = 0; i < p.Count; i++)
            {
                P2 u = p[i], w = p[(i + 1) % p.Count];
                double cross = u.R * w.Y - w.R * u.Y;
                area += cross / 2;
                momentR += (u.R + w.R) * cross / 6;
            }
            double n = 2 * Math.PI / AdapterGeometry.Segments;
            double expected = 2 * Math.PI * momentR * Math.Sin(n) / n;
            Assert.That(vol, Is.EqualTo(expected).Within(Math.Abs(expected) * 0.01),
                "signed volume: positive = faces outward; equal = closed and the right size");
        }

        [Test]
        public void CapsCloseBothEndsAndFaceBothWays()
        {
            MeshData m = AdapterGeometry.Caps(3.75, 2.5, 1.5);
            AssertWindingFollowsNormals(m);
            // projected area of the faces looking up = the top circle, looking down = the bottom circle
            double up = 0, down = 0;
            for (int t = 0; t < m.Triangles.Count; t += 3)
            {
                double ny = TriangleNormal(m, t)[1] / 2;  // cross / 2 = area vector
                if (ny > 0 && Y(m, m.Triangles[t]) > 0) up += ny;
                if (ny < 0 && Y(m, m.Triangles[t]) < 0) down -= ny;
            }
            double circle(double d) => Math.PI * d * d / 4;
            Assert.That(up, Is.EqualTo(circle(3.75)).Within(circle(3.75) * 0.01), "top cap looks up");
            Assert.That(down, Is.EqualTo(circle(2.5)).Within(circle(2.5) * 0.01), "bottom cap looks down");
        }

        [TestCaseSource(nameof(Shapes))]
        public void ColliderPiecesStayInsideAndHaveBody(double dTop, double dBottom, double length)
        {
            List<float[]> pieces = AdapterGeometry.ColliderVertices(dTop, dBottom, length);
            Assert.That(pieces.Count, Is.EqualTo(12));
            double h = length / 2, rMax = Math.Max(dTop, dBottom) / 2;
            foreach (float[] v in pieces)
            {
                Assert.That(v.Length, Is.EqualTo(30));
                double minY = double.MaxValue, maxY = double.MinValue, minR = double.MaxValue, maxR = 0;
                for (int i = 0; i < 10; i++)
                {
                    double x = v[3 * i], y = v[3 * i + 1], z = v[3 * i + 2], r = Math.Sqrt(x * x + z * z);
                    Assert.That(r, Is.LessThanOrEqualTo(rMax + 1e-5));
                    Assert.That(Math.Abs(y), Is.LessThanOrEqualTo(h + 1e-5), "inside the end planes");
                    minY = Math.Min(minY, y); maxY = Math.Max(maxY, y); minR = Math.Min(minR, r); maxR = Math.Max(maxR, r);
                }
                Assert.That(maxY - minY, Is.EqualTo(length).Within(1e-5), "the piece spans the whole length");
                Assert.That(maxR - minR, Is.GreaterThan(0.01), "the piece has a body across the wall");
            }
            foreach (int i in AdapterGeometry.ColliderTriangles) Assert.That(i, Is.InRange(0, 9));
        }

        [TestCaseSource(nameof(Shapes))]
        public void ColliderPiecesSitOnTheWall(double dTop, double dBottom, double length)
        {
            double rt = dTop / 2, rb = dBottom / 2, h = length / 2, t = AdapterGeometry.ColliderThickness(Math.Max(dTop, dBottom));
            double slant = Math.Sqrt(length * length + (rt - rb) * (rt - rb));
            double nr = length / slant, ny = -(rt - rb) / slant;  // outward normal of the wall
            List<float[]> pieces = AdapterGeometry.ColliderVertices(dTop, dBottom, length);
            for (int k = 0; k < pieces.Count; k++)
            {
                float[] v = pieces[k];
                double a0 = 2 * Math.PI * k / pieces.Count, a1 = 2 * Math.PI * (k + 1) / pieces.Count;
                double[] angles = { a0, (a0 + a1) / 2, a1, a0, (a0 + a1) / 2, a1, a0, a1, a0, a1 };
                for (int i = 0; i < 10; i++)
                {
                    double x = v[3 * i], y = v[3 * i + 1], z = v[3 * i + 2], r = Math.Sqrt(x * x + z * z);
                    // on its own sector's ray (not across the axis)
                    Assert.That(x * Math.Cos(angles[i]) + z * Math.Sin(angles[i]), Is.GreaterThanOrEqualTo(-1e-5),
                        $"piece {k} corner {i} on the far side of the axis");
                    if (r > 1e-5)
                        Assert.That(Math.Atan2(z, x), Is.EqualTo(Math.Atan2(Math.Sin(angles[i]), Math.Cos(angles[i])))
                            .Within(1e-4), $"piece {k} corner {i} angle");
                    if (i < 6)
                    {
                        // outer corners: exactly on the visible wall's edge, including the sector middle
                        Assert.That(r, Is.EqualTo(i < 3 ? rt : rb).Within(1e-5), $"piece {k} outer corner {i}");
                        Assert.That(y, Is.EqualTo(i < 3 ? h : -h).Within(1e-6));
                        continue;
                    }
                    // inner corners: inside the wall, the collider thickness across it (less only where clamped at the axis)
                    double wallR = rb + (rt - rb) * (y + h) / length;
                    Assert.That(r, Is.LessThanOrEqualTo(wallR + 1e-5), $"piece {k} inner corner {i} outside the wall");
                    double across = -((r - rb) * nr + (y + h) * ny);
                    if (r > 1e-5)
                        Assert.That(across, Is.EqualTo(t).Within(0.002), $"piece {k} inner corner {i} thickness");
                    else
                        Assert.That(across, Is.GreaterThan(0).And.LessThanOrEqualTo(t + 0.002));
                }
            }
        }

        // КТ5: the compartment lets an upper stage engine out, the ring lets a small part fall through: the hole left by
        // the pieces (their inner chord in the middle of a sector) stays wide
        // a cone's small end: the hole there is the narrowest
        [TestCase(2.5, 2.5, 2.0, 1.1)]
        [TestCase(10.0, 10.0, 0.1, 4.5)]
        [TestCase(2.5, 1.25, 1.0, 0.5)]
        [TestCase(1.25, 3.75, 1.0, 0.5)]
        public void ColliderLeavesTheMiddleOpen(double dTop, double dBottom, double length, double minHole)
        {
            foreach (float[] v in AdapterGeometry.ColliderVertices(dTop, dBottom, length))
            {
                // the chords between the inner corners at the top (6, 7) and at the bottom (8, 9) are the nearest the
                // piece comes to the axis
                foreach (int c in new[] { 6, 8 })
                {
                    double mx = (v[3 * c] + v[3 * c + 3]) / 2, mz = (v[3 * c + 2] + v[3 * c + 5]) / 2;
                    Assert.That(Math.Sqrt(mx * mx + mz * mz), Is.GreaterThan(minHole), $"corners {c}, {c + 1}");
                }
            }
        }

        [Test]
        public void ColliderIsThickerAcrossTheWallOfAFlatCone()
        {
            // 0.125 -> 10 m x 1.35 m: the wall lies almost flat; moving the corner across the wall and then clamping only
            // its height to the end plane leaves ~1.4 cm across the wall, sliding it back along the wall keeps the full 20 cm
            float[] v = AdapterGeometry.ColliderVertices(0.125, 10, 1.35)[0];
            double rt = 0.0625, rb = 5, h = 0.675;
            // distance of the inner bottom corner (8) from the outer generatrix line through (rb, -h) and (rt, h)
            double r = Math.Sqrt(v[24] * v[24] + v[26] * v[26]), y = v[25];
            double dr = rt - rb, dy = 2 * h, len = Math.Sqrt(dr * dr + dy * dy);
            double dist = Math.Abs(dy * (r - rb) - dr * (y + h)) / len;
            Assert.That(dist, Is.EqualTo(AdapterGeometry.ColliderThickness(10)).Within(0.02));
        }

        [Test]
        public void CoverFraction()
        {
            double c25 = Math.PI * 2.5 * 2.5 / 4;
            Assert.That(AdapterGeometry.CoverFraction(c25, c25, 2.5, 2.5), Is.EqualTo(1), "both ends under tanks");
            Assert.That(AdapterGeometry.CoverFraction(c25 * 2, c25 * 3, 2.5, 2.5), Is.EqualTo(1), "not above 1");
            Assert.That(AdapterGeometry.CoverFraction(null, c25, 2.5, 2.5), Is.EqualTo(0), "a free end: hollow");
            Assert.That(AdapterGeometry.CoverFraction(c25, null, 2.5, 2.5), Is.EqualTo(0));
            Assert.That(AdapterGeometry.CoverFraction(c25 / 2, c25, 2.5, 2.5), Is.EqualTo(0.5).Within(1e-12),
                "the smaller of the two ends");
            Assert.That(AdapterGeometry.CoverFraction(double.NaN, c25, 2.5, 2.5), Is.EqualTo(0));
            Assert.That(AdapterGeometry.CoverFraction(-1, c25, 2.5, 2.5), Is.EqualTo(0));
            // a cone 3.75 -> 2.5 between tanks of its sizes: each end is compared with its own circle
            double c375 = Math.PI * 3.75 * 3.75 / 4;
            Assert.That(AdapterGeometry.CoverFraction(c375, c25, 3.75, 2.5), Is.EqualTo(1));
        }

        [Test]
        public void PartsOnTheWallFollowIt()
        {
            // Е1 -> Е2: a point on the wall in the middle stays on the wall in the middle
            double x = (1.25 + 0.625) / 2, y = 0, z = 0;
            AdapterGeometry.MoveWithWall(ref x, ref y, ref z, 2.5, 1.25, 1, 3.75, 2.5, 1.5);
            Assert.That(x, Is.EqualTo((1.875 + 1.25) / 2).Within(1e-12));
            Assert.That(y, Is.EqualTo(0).Within(1e-12));

            // a quarter up from the bottom, 5 cm off the wall, at 45°: same share, same 5 cm, same direction
            double r0 = 0.625 + 0.625 * 0.25 + 0.05, a = Math.PI / 4;
            x = r0 * Math.Cos(a); z = r0 * Math.Sin(a); y = -0.5 + 0.25;
            AdapterGeometry.MoveWithWall(ref x, ref y, ref z, 2.5, 1.25, 1, 3.75, 2.5, 1.5);
            Assert.That(Math.Sqrt(x * x + z * z), Is.EqualTo(1.25 + 0.625 * 0.25 + 0.05).Within(1e-12));
            Assert.That(Math.Atan2(z, x), Is.EqualTo(a).Within(1e-12));
            Assert.That(y, Is.EqualTo(-0.75 + 1.5 * 0.25).Within(1e-12));

            // past the top end by 0.1 m: stays 0.1 m past the new top
            x = 1.25; y = 0.6; z = 0;
            AdapterGeometry.MoveWithWall(ref x, ref y, ref z, 2.5, 1.25, 1, 3.75, 2.5, 1.5);
            Assert.That(y, Is.EqualTo(0.85).Within(1e-12));

            // past the bottom end by 0.1 m: stays 0.1 m past the new bottom
            x = 0.625; y = -0.6; z = 0;
            AdapterGeometry.MoveWithWall(ref x, ref y, ref z, 2.5, 1.25, 1, 3.75, 2.5, 1.5);
            Assert.That(y, Is.EqualTo(-0.85).Within(1e-12));
            Assert.That(x, Is.EqualTo(1.25).Within(1e-12), "at the bottom end's radius");

            // on the axis: only along it
            x = 0; y = 0.25; z = 0;
            AdapterGeometry.MoveWithWall(ref x, ref y, ref z, 2.5, 1.25, 1, 3.75, 2.5, 1.5);
            Assert.That(x, Is.EqualTo(0));
            Assert.That(z, Is.EqualTo(0));
            Assert.That(y, Is.EqualTo(0.375).Within(1e-12));

            // the wider end at the bottom: 1.25 -> 3.75 x 1 to 1.25 -> 5 x 2, a point on the wall a quarter up
            x = 1.875 - 1.25 * 0.25; y = -0.25; z = 0;
            AdapterGeometry.MoveWithWall(ref x, ref y, ref z, 1.25, 3.75, 1, 1.25, 5, 2);
            Assert.That(x, Is.EqualTo(2.5 - 1.875 * 0.25).Within(1e-12));
            Assert.That(y, Is.EqualTo(-0.5).Within(1e-12));
        }

        [Test]
        public void MovingThereAndBackReturnsThePoint()
        {
            // the editor applies the move at every change: a one-sided error would let the parts drift away
            var points = new[] { (1.0, 0.1, 0.3), (0.9, -0.45, -0.2), (1.4, 0.6, 0.0), (0.7, -0.62, 0.1), (0.0, 0.2, 0.0) };
            foreach (var (px, py, pz) in points)
            {
                double x = px, y = py, z = pz;
                AdapterGeometry.MoveWithWall(ref x, ref y, ref z, 2.5, 1.25, 1, 1.25, 3.75, 1.75);
                AdapterGeometry.MoveWithWall(ref x, ref y, ref z, 1.25, 3.75, 1.75, 2.5, 1.25, 1);
                Assert.That(x, Is.EqualTo(px).Within(1e-9), $"({px}, {py}, {pz})");
                Assert.That(y, Is.EqualTo(py).Within(1e-9));
                Assert.That(z, Is.EqualTo(pz).Within(1e-9));
            }
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Unity draws the side where the triangle runs clockwise; with its left-handed axes that side is the
        /// direction of Cross(b − a, c − a). It must agree with the vertex normals, or the light and the back-face
        /// culling would show the inside out.</summary>
        static void AssertWindingFollowsNormals(MeshData m)
        {
            for (int t = 0; t < m.Triangles.Count; t += 3)
            {
                double[] n = TriangleNormal(m, t);
                double len = Math.Sqrt(n[0] * n[0] + n[1] * n[1] + n[2] * n[2]);
                if (len < 1e-12) continue;  // degenerate at the axis
                int a = m.Triangles[t];
                double dot = n[0] * m.Normals[3 * a] + n[1] * m.Normals[3 * a + 1] + n[2] * m.Normals[3 * a + 2];
                Assert.That(dot / len, Is.GreaterThan(0.5), $"triangle {t / 3} faces against its normals");
            }
        }

        static double[] TriangleNormal(MeshData m, int t)
        {
            int a = m.Triangles[t], b = m.Triangles[t + 1], c = m.Triangles[t + 2];
            double[] p(int i) => new double[] { m.Positions[3 * i], m.Positions[3 * i + 1], m.Positions[3 * i + 2] };
            double[] pa = p(a), pb = p(b), pc = p(c);
            double ux = pb[0] - pa[0], uy = pb[1] - pa[1], uz = pb[2] - pa[2];
            double vx = pc[0] - pa[0], vy = pc[1] - pa[1], vz = pc[2] - pa[2];
            return new[] { uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx };
        }

        static double Y(MeshData m, int i) => m.Positions[3 * i + 1];

        static double[] P(MeshData m, int i) => new double[] { m.Positions[3 * i], m.Positions[3 * i + 1], m.Positions[3 * i + 2] };

        static bool Cross(P2 a, P2 b, P2 c, P2 d)
        {
            double o(P2 p, P2 q, P2 r) => (q.R - p.R) * (r.Y - p.Y) - (q.Y - p.Y) * (r.R - p.R);
            double d1 = o(a, b, c), d2 = o(a, b, d), d3 = o(c, d, a), d4 = o(c, d, b);
            return ((d1 > 1e-12 && d2 < -1e-12) || (d1 < -1e-12 && d2 > 1e-12)) &&
                   ((d3 > 1e-12 && d4 < -1e-12) || (d3 < -1e-12 && d4 > 1e-12));
        }
    }
}
