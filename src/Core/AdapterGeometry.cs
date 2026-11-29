using System;
using System.Collections.Generic;

namespace UniAdapterMod.Core
{
    /// <summary>A point of the wall's profile: radius from the axis and height, m (part axis = Y, the middle at 0).</summary>
    public struct P2
    {
        public double R, Y;
        public P2(double r, double y) { R = r; Y = y; }
        public override string ToString() => $"({R:0.####}, {Y:0.####})";
    }

    /// <summary>A mesh without Unity: xyz per vertex, normals, uv, triangle indices (Unity winding: clockwise seen
    /// from the front).</summary>
    public sealed class MeshData
    {
        public readonly List<float> Positions = new List<float>();
        public readonly List<float> Normals = new List<float>();
        public readonly List<float> Uvs = new List<float>();
        public readonly List<int> Triangles = new List<int>();
        public int VertexCount => Positions.Count / 3;

        public int Add(double x, double y, double z, double nx, double ny, double nz, double u, double v)
        {
            Positions.Add((float)x); Positions.Add((float)y); Positions.Add((float)z);
            Normals.Add((float)nx); Normals.Add((float)ny); Normals.Add((float)nz);
            Uvs.Add((float)u); Uvs.Add((float)v);
            return VertexCount - 1;
        }
    }

    /// <summary>
    /// Geometry of the adapter (todo/adapter-tz.md, А3): the visible thin-walled frustum with flanges, the caps used
    /// only while the drag cube is rendered, the hollow collider of convex pieces around the circle, and the share of
    /// the ends closed by the neighbours (the weights of the open and closed cubes in the drag). Pure functions: the module turns
    /// the arrays into Unity meshes.
    /// </summary>
    public static class AdapterGeometry
    {
        /// <summary>Segments of the visible mesh around the axis.</summary>
        public const int Segments = 48;
        /// <summary>Convex collider pieces around the circle, as the stock fairing panels (nCollidersPerXSection).</summary>
        public const int ColliderPieces = 12;

        /// <summary>Visible wall thickness, m: thin, a bit thicker on big adapters.</summary>
        public static double WallThickness(double dMax) => Math.Max(0.01, 0.008 * dMax);

        /// <summary>Collider wall thickness, m, measured across the wall: at least a few centimetres, so that a short flat
        /// ring or a flat cone still has a body PhysX can collide with (ТЗ А3 п. 2).</summary>
        public static double ColliderThickness(double dMax) => Math.Max(0.05, 0.02 * dMax);

        /// <summary>
        /// The closed profile of the wall in (radius, height), counter-clockwise: outer wall bottom -> top, the top end
        /// (with an inward flange where it fits), the inner wall down, the bottom end. Revolved by <see cref="Lathe"/>.
        /// The inner wall is the outer one moved in by the wall thickness, but never more than half of an end's radius,
        /// so the ends stay open (ТЗ А3 п. 1: ends open) even on a flat cone with a tiny end.
        /// </summary>
        public static List<P2> Profile(double dTop, double dBottom, double length)
        {
            double rt = dTop / 2, rb = dBottom / 2, h = length / 2;
            double t = WallThickness(Math.Max(dTop, dBottom));
            double slant = Math.Sqrt(length * length + (rt - rb) * (rt - rb));
            double across = t * slant / length;  // horizontal width of a wall of thickness t
            double wt = Math.Min(across, 0.5 * rt), wb = Math.Min(across, 0.5 * rb);
            double InnerAt(double y) => (rb - wb) + ((rt - wt) - (rb - wb)) * (y + h) / length;

            var p = new List<P2> { new P2(rb, -h), new P2(rt, h) };

            // Top end. A flange is a lip of depth f inwards and height hf; drawn only if it sticks out of the inner wall.
            double ft = Math.Max(2 * t, 0.03 * dTop), hft = Math.Min(1.5 * t, length / 4);
            bool topFlange = rt - ft >= 0.2 * rt && rt - ft < InnerAt(h - hft) - 0.002;
            if (topFlange)
            {
                p.Add(new P2(rt - ft, h));
                p.Add(new P2(rt - ft, h - hft));
                p.Add(new P2(InnerAt(h - hft), h - hft));
            }
            else
                p.Add(new P2(InnerAt(h), h));

            double fb = Math.Max(2 * t, 0.03 * dBottom), hfb = Math.Min(1.5 * t, length / 4);
            bool bottomFlange = rb - fb >= 0.2 * rb && rb - fb < InnerAt(-h + hfb) - 0.002;
            if (bottomFlange)
            {
                p.Add(new P2(InnerAt(-h + hfb), -h + hfb));
                p.Add(new P2(rb - fb, -h + hfb));
                p.Add(new P2(rb - fb, -h));
            }
            else
                p.Add(new P2(InnerAt(-h), -h));
            return p;  // closed: the last point joins the first along the bottom end
        }

        /// <summary>Revolves a closed counter-clockwise profile around Y. Each profile edge is its own band of vertices:
        /// sharp edges along the profile, smooth around the axis. Normal of an edge (dR, dY) is (dY, −dR), outwards.</summary>
        public static MeshData Lathe(List<P2> profile, int segments)
        {
            var m = new MeshData();
            double perimeter = 0;
            for (int i = 0; i < profile.Count; i++) perimeter += Dist(profile[i], profile[(i + 1) % profile.Count]);
            double along = 0;
            for (int e = 0; e < profile.Count; e++)
            {
                P2 a = profile[e], b = profile[(e + 1) % profile.Count];
                double len = Dist(a, b);
                if (len < 1e-6) continue;
                double nr = (b.Y - a.Y) / len, ny = -(b.R - a.R) / len;
                int start = m.VertexCount;
                for (int i = 0; i <= segments; i++)
                {
                    double phi = 2 * Math.PI * i / segments, c = Math.Cos(phi), s = Math.Sin(phi);
                    double u = (double)i / segments;
                    m.Add(a.R * c, a.Y, a.R * s, nr * c, ny, nr * s, u, along / perimeter);
                    m.Add(b.R * c, b.Y, b.R * s, nr * c, ny, nr * s, u, (along + len) / perimeter);
                }
                for (int i = 0; i < segments; i++)
                {
                    int a0 = start + 2 * i, b0 = a0 + 1, a1 = a0 + 2, b1 = a0 + 3;
                    // seen from the side the normal points to: a0 bottom-left, b0 top-left, b1 top-right, a1 bottom-right
                    m.Triangles.AddRange(new[] { a0, b0, b1, a0, b1, a1 });
                }
                along += len;
            }
            return m;
        }

        /// <summary>The visible mesh of the adapter.</summary>
        public static MeshData Shell(double dTop, double dBottom, double length) =>
            Lathe(Profile(dTop, dBottom, length), Segments);

        /// <summary>Discs closing both ends at the outer radius, two-sided: added only while the "closed" drag cube is
        /// rendered (ТЗ А3 п. 3), never visible and never a collider.</summary>
        public static MeshData Caps(double dTop, double dBottom, double length)
        {
            var m = new MeshData();
            double h = length / 2;
            foreach (var end in new[] { (r: dTop / 2, y: h), (r: dBottom / 2, y: -h) })
                foreach (double side in new[] { 1.0, -1.0 })
                {
                    int centre = m.Add(0, end.y, 0, 0, side, 0, 0.5, 0.5);
                    int first = m.VertexCount;
                    for (int i = 0; i <= Segments; i++)
                    {
                        double phi = 2 * Math.PI * i / Segments;
                        m.Add(end.r * Math.Cos(phi), end.y, end.r * Math.Sin(phi), 0, side, 0,
                            0.5 + 0.5 * Math.Cos(phi), 0.5 + 0.5 * Math.Sin(phi));
                    }
                    for (int i = 0; i < Segments; i++)
                        if (side > 0) m.Triangles.AddRange(new[] { centre, first + i + 1, first + i });
                        else m.Triangles.AddRange(new[] { centre, first + i, first + i + 1 });
                }
            return m;
        }

        /// <summary>
        /// Vertices of the collider pieces, xyz, 10 per piece: outer edge at the start, middle and end angle of the
        /// sector at the top and the bottom (6), inner edge at the start and end angle at the top and the bottom (4).
        /// The inner edge is the outer one moved across the wall by the collider thickness, slid along the wall back
        /// inside the end planes, at radius >= 0 (a flat cone becomes a plate there — ТЗ А3 п. 2, ПП14). Each piece is
        /// convex; together they leave the middle open.
        /// </summary>
        public static List<float[]> ColliderVertices(double dTop, double dBottom, double length, int pieces = ColliderPieces)
        {
            double rt = dTop / 2, rb = dBottom / 2, h = length / 2;
            double t = ColliderThickness(Math.Max(dTop, dBottom));
            double slant = Math.Sqrt(length * length + (rt - rb) * (rt - rb));
            // generatrix bottom -> top in (R, Y) and its outward normal
            double dr = (rt - rb) / slant, dy = length / slant;
            double nr = dy, ny = -dr;
            P2 Inner(double r, double y)
            {
                // across the wall; a corner that leaves the end plane slides back along the wall, so the thickness across
                // the wall stays (clamping the height alone would leave a sliver on a flat cone)
                double qr = r - t * nr, qy = y - t * ny;
                double s = qy > h ? (h - qy) / dy : qy < -h ? (-h - qy) / dy : 0;
                return new P2(Math.Max(0, qr + s * dr), qy + s * dy);
            }
            P2 it = Inner(rt, h), ib = Inner(rb, -h);

            var result = new List<float[]>();
            for (int k = 0; k < pieces; k++)
            {
                double a0 = 2 * Math.PI * k / pieces, a1 = 2 * Math.PI * (k + 1) / pieces, am = (a0 + a1) / 2;
                var v = new List<float>();
                void Put(double r, double y, double a)
                {
                    v.Add((float)(r * Math.Cos(a))); v.Add((float)y); v.Add((float)(r * Math.Sin(a)));
                }
                Put(rt, h, a0); Put(rt, h, am); Put(rt, h, a1);      // 0 1 2 outer top
                Put(rb, -h, a0); Put(rb, -h, am); Put(rb, -h, a1);   // 3 4 5 outer bottom
                Put(it.R, it.Y, a0); Put(it.R, it.Y, a1);            // 6 7 inner top
                Put(ib.R, ib.Y, a0); Put(ib.R, ib.Y, a1);            // 8 9 inner bottom
                result.Add(v.ToArray());
            }
            return result;
        }

        /// <summary>Faces of a collider piece over the 10 vertices of <see cref="ColliderVertices"/>. PhysX builds the
        /// convex hull from the points; the faces only make a valid mesh.</summary>
        public static readonly int[] ColliderTriangles =
        {
            0, 1, 4, 0, 4, 3, 1, 2, 5, 1, 5, 4,     // outer
            6, 8, 9, 6, 9, 7,                       // inner
            0, 6, 7, 0, 7, 1, 1, 7, 2,              // top
            3, 4, 9, 3, 9, 8, 4, 5, 9,              // bottom
            0, 3, 8, 0, 8, 6, 2, 7, 9, 2, 9, 5,     // sides
        };

        /// <summary>
        /// Share c of the ends closed by the neighbours (ТЗ А3 п. 3, C4): for each end the neighbour's drag-cube area
        /// facing us ÷ the circle of our end, not above 1; an end without a neighbour (area null) gives 0; c is the
        /// smaller of the two ends. The drag then mixes the "open" cube (weight 1 − c) and the "closed" one (weight c):
        /// both ends covered — closed like a stock adapter; one end free — hollow.
        /// </summary>
        public static double CoverFraction(double? areaTop, double? areaBottom, double dTop, double dBottom)
        {
            double End(double? area, double d)
            {
                if (area == null || !(area > 0) || !(d > 0)) return 0;
                return Math.Min(1, area.Value / (Math.PI * d * d / 4));
            }
            return Math.Min(End(areaTop, dTop), End(areaBottom, dBottom));
        }

        /// <summary>
        /// Where a point on (or off) the wall goes when the shape changes, in part coordinates: it keeps its share of the
        /// length from the bottom end (beyond an end — its distance past that end) and its distance from the outer wall
        /// along the radius. For parts attached to the adapter's surface (ТЗ А3 п. 4): they move with the wall instead
        /// of hanging in the air or sinking into it. A point on the axis only moves along it.
        /// </summary>
        public static void MoveWithWall(ref double x, ref double y, ref double z,
            double dTop0, double dBottom0, double length0, double dTop1, double dBottom1, double length1)
        {
            double t = Math.Max(0, Math.Min(1, (y + length0 / 2) / length0));
            double past = y - (-length0 / 2 + t * length0);  // 0 between the ends
            double r0 = dBottom0 / 2 + (dTop0 - dBottom0) / 2 * t, r1 = dBottom1 / 2 + (dTop1 - dBottom1) / 2 * t;
            y = -length1 / 2 + t * length1 + past;
            double rho = Math.Sqrt(x * x + z * z);
            if (rho < 1e-6) return;
            double rho1 = Math.Max(0, rho - r0 + r1);
            x *= rho1 / rho;
            z *= rho1 / rho;
        }

        static double Dist(P2 a, P2 b) => Math.Sqrt((a.R - b.R) * (a.R - b.R) + (a.Y - b.Y) * (a.Y - b.Y));
    }
}
