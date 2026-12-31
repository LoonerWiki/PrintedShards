using System;
using System.Collections.Generic;
using UnityEngine;
using Random = System.Random;

namespace PrintedShards
{
    sealed class Cell
    {
        public const int Nodes = 1 + 3 * Tears.Sides;
        public Vector2 Center;
        public List<Vector2> Rim;

        public Vector2 Point(int i) => i == 0 ? Center :
            Vector2.Lerp(Center, Rim[(i - 1) % Tears.Sides], (1 + (i - 1) / Tears.Sides) / 3f);

        public bool Contains(Vector2 p)
        {
            bool inside = false;
            var a = Rim[Rim.Count - 1];
            foreach (var b in Rim) {
                if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
                a = b;
            }
            return inside;
        }
    }

    static class Tears
    {
        public const int Sides = 16;

        // A Voronoi partition in the original image. Leave a little bare
        // latex around the outside so a full-bleed print still has a border.
        public static Cell[] Split(int count, Random random)
        {
            var seeds = new Vector2[count];
            for (int i = 0; i < count; ++i) {
                float best = -1;
                for (int trial = 0; trial < 8; ++trial) {
                    var p = new Vector2(.06f + .88f * (float)random.NextDouble(),
                                        .06f + .88f * (float)random.NextDouble());
                    float nearest = float.MaxValue;
                    for (int j = 0; j < i; ++j) nearest = Mathf.Min(nearest, (p - seeds[j]).sqrMagnitude);
                    if (nearest > best) { seeds[i] = p; best = nearest; }
                }
            }

            // A common direction of stretch gives the cracks a slight bias.
            float angle = Mathf.PI * (float)random.NextDouble();
            var axis = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            var cells = new Cell[count];
            var corners = new List<Vector2>();
            for (int i = 0; i < count; ++i) {
                var rim = new List<Vector2> {
                    new Vector2(-.07f, -.07f), new Vector2(1.07f, -.07f),
                    new Vector2(1.07f, 1.07f), new Vector2(-.07f, 1.07f)
                };
                for (int j = 0; j < count; ++j) {
                    if (i == j) continue;
                    var normal = seeds[j] - seeds[i];
                    normal += axis * (1.35f * Vector2.Dot(axis, normal));
                    rim = Clip(rim, (seeds[i] + seeds[j]) * .5f, normal);
                }
                // Both sides clip the same edge in different orders. Weld
                // their last few bits of floating point roundoff.
                for (int j = 0; j < rim.Count; ++j) {
                    int k = 0;
                    while (k < corners.Count && (corners[k] - rim[j]).sqrMagnitude > 1e-10f) ++k;
                    if (k == corners.Count) corners.Add(rim[j]);
                    else rim[j] = corners[k];
                }
                for (int j = rim.Count - 1; j >= 0; --j)
                    if (rim[j] == rim[(j + 1) % rim.Count]) rim.RemoveAt(j);
                if (rim.Count < 3 || rim.Count > Sides) return Array.Empty<Cell>();
                cells[i] = new Cell { Center = Centroid(rim), Rim = rim };
            }

            // Neighbours must kink at the same places. Choose one spacing
            // that fits every piece's 16-node rim, then fill any spare nodes
            // with straight subdivisions that do not change the boundary.
            float density = 2.45f * Mathf.Sqrt(count);
            foreach (var cell in cells)
                while (Nodes(cell.Rim, density) > Sides) density *= .9f;
            float phase = 6.28f * (float)random.NextDouble();
            // Narrow cells can fold back over their own center. Attenuate
            // the matching kinks on both sides of a cut in that case.
            var rims = new List<Vector2>[count];
            for (float amount = .28f; ; amount *= .5f) {
                bool valid = true;
                for (int i = 0; i < count; ++i) {
                    var rim = rims[i] = Ragged(cells[i].Rim, density, phase, amount);
                    for (int j = 0; j < Sides; ++j) {
                        var a = rim[j] - cells[i].Center;
                        var b = rim[(j + 1) % Sides] - cells[i].Center;
                        if (!(a.x * b.y > a.y * b.x)) valid = false;
                    }
                }
                if (valid) break;
                if (amount < .001f) return Array.Empty<Cell>();
            }
            for (int i = 0; i < count; ++i) cells[i].Rim = rims[i];
            return cells;
        }

        static List<Vector2> Clip(List<Vector2> polygon, Vector2 middle, Vector2 normal)
        {
            var result = new List<Vector2>();
            var a = polygon[polygon.Count - 1];
            float da = Vector2.Dot(a - middle, normal);
            foreach (var b in polygon) {
                float db = Vector2.Dot(b - middle, normal);
                if ((da > 0) != (db > 0)) result.Add(a + (b - a) * (da / (da - db)));
                if (db <= 0) result.Add(b);
                a = b;
                da = db;
            }
            return result;
        }

        static Vector2 Centroid(List<Vector2> rim)
        {
            var a = rim[rim.Count - 1];
            var center = Vector2.zero;
            float area = 0;
            foreach (var b in rim) {
                float cross = a.x * b.y - b.x * a.y;
                center += (a + b) * cross;
                area += cross;
                a = b;
            }
            return center / (3 * area);
        }

        static int Steps(Vector2 edge, float density) => 1 + (int)(edge.magnitude * density);

        static int Nodes(List<Vector2> rim, float density)
        {
            int count = 0;
            for (int i = 0; i < rim.Count; ++i)
                count += Steps(rim[(i + 1) % rim.Count] - rim[i], density);
            return count;
        }

        static List<Vector2> Ragged(List<Vector2> rim, float density, float phase, float amount)
        {
            var result = new List<Vector2>(Sides);
            for (int i = 0; i < rim.Count; ++i) {
                var a = rim[i];
                var edge = rim[(i + 1) % rim.Count] - a;
                int steps = Steps(edge, density);
                var step = edge / steps;
                // Never let a ripple on the outside cut into the image.
                var normal = Vector2.ClampMagnitude(new Vector2(-step.y, step.x) * amount, .06f);
                bool reverse = step.x < 0 || (step.x == 0 && step.y < 0);
                if (reverse) normal = -normal;
                result.Add(a);
                for (int j = 1; j < steps; ++j) {
                    var p = reverse ? rim[(i + 1) % rim.Count] - step * (steps - j) : a + step * j;
                    float wave = Mathf.Sin(p.x * 47 + p.y * 71 + phase);
                    result.Add(p + normal * wave);
                }
            }
            while (result.Count < Sides) {
                float longest = 0;
                int index = 0;
                for (int i = 0; i < result.Count; ++i) {
                    float length = (result[i] - result[(i + 1) % result.Count]).sqrMagnitude;
                    if (length > longest) { longest = length; index = i; }
                }
                result.Insert(index + 1, (result[index] + result[(index + 1) % result.Count]) * .5f);
            }
            return result;
        }
    }
}
