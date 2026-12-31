using System;
using System.Collections.Generic;
using UnityEngine;
using Random = System.Random;

namespace PrintedShards
{
    // Only the image selector paints this layer. Character shaders, knots,
    // vinyl, etc. may also have a base texture but are not image prints.
    sealed class Print
    {
        public Transform Frame;
        public Texture Picture;
        Vector2[] uv;
        int[] faces;
        Vector3[] points;
        float size;
        bool doubleSided;

        public static Print Read(BalloonBodyPhysics body)
        {
            var renderer = body.GetComponent<MeshRenderer>();
            if (!renderer || !renderer.enabled || renderer.forceRenderingOff) return null;
            var mat = renderer.sharedMaterial;
            if (!mat || !mat.HasProperty("_ImagePrint") || mat.GetFloat("_ImagePrint") < .5f) return null;
            var picture = mat.GetTexture("_BaseMap");
            var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
            if (!picture || !mesh || !mesh.isReadable) return null;
            var uv = mesh.uv;
            if (uv.Length != mesh.vertexCount) return null;

            // The game marks the unprinted part of the membrane with remote
            // UVs. Never interpolate through those sentinels to the far side.
            var indices = mesh.triangles;
            int count = 0;
            for (int i = 0; i < indices.Length; i += 3) {
                int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                if (!Valid(uv[a]) || !Valid(uv[b]) || !Valid(uv[c])) continue;
                indices[count++] = a;
                indices[count++] = b;
                indices[count++] = c;
            }
            if (count == 0) return null;
            Array.Resize(ref indices, count);
            return new Print {
                Frame = renderer.transform, Picture = picture, uv = uv, faces = indices,
                points = mesh.vertices, size = BalloonImagePrints.SizeFor(body.Definition),
                doubleSided = body.Definition.keepShape
            };
        }

        static bool Valid(Vector2 p) => p.x >= -.051f && p.x <= 1.051f && p.y >= -.051f && p.y <= 1.051f;

        // A short-lived lookup from picture pixels to triangles. Use the same
        // mapping to mask the ink and to recover the actual curved skin as it
        // starts to tear. Positions are sampled before the render mesh is reused.
        public const int Size = 288;
        static readonly int[] front = new int[Size * Size], back = new int[Size * Size];
        public bool Printed(int pixel) => front[pixel] != 0 || (doubleSided && back[pixel] != 0);

        void Project()
        {
            Array.Clear(front, 0, front.Length);
            if (doubleSided) Array.Clear(back, 0, back.Length);
            var matrix = Frame.localToWorldMatrix;
            for (int i = 0; i < points.Length; ++i) points[i] = matrix.MultiplyPoint3x4(points[i]);
            // Long has a second impression on the opposite side. Identify
            // the two sets of triangles in the actual pose, even after tying.
            var middle = new Vector2(.5f, .5f);
            Vector3 axis = Vector3.zero, center = Vector3.zero;
            if (doubleSided) {
                float best = float.MaxValue;
                foreach (int i in faces) {
                    center += points[i];
                    float d = (uv[i] - middle).sqrMagnitude;
                    if (d < best) { best = d; axis = points[i]; }
                }
                center /= faces.Length;
                axis -= center;
            }
            for (int i = 0; i < faces.Length; i += 3) {
                int a = faces[i], b = faces[i + 1], c = faces[i + 2];
                bool reverse = doubleSided && Vector3.Dot(points[a] + points[b] + points[c] - 3 * center, axis) < 0;
                Raster(reverse ? back : front, i + 1, uv[a] * Size, uv[b] * Size, uv[c] * Size);
            }
        }

        static void Raster(int[] map, int index, Vector2 a, Vector2 b, Vector2 c)
        {
            if (a.y > b.y) Swap(ref a, ref b);
            if (b.y > c.y) Swap(ref b, ref c);
            if (a.y > b.y) Swap(ref a, ref b);
            int first = Mathf.Max(0, Mathf.CeilToInt(a.y - .5f));
            int end = Mathf.Min(Size, Mathf.CeilToInt(c.y - .5f));
            for (int y = first; y < end; ++y) {
                float row = y + .5f;
                float p = At(a, c, row);
                float q = row < b.y ? At(a, b, row) : At(b, c, row);
                int start = Mathf.Max(0, Mathf.CeilToInt(Mathf.Min(p, q) - .5f));
                int stop = Mathf.Min(Size, Mathf.CeilToInt(Mathf.Max(p, q) - .5f));
                for (int x = start; x < stop; ++x) map[y * Size + x] = index;
            }
        }

        static void Swap(ref Vector2 a, ref Vector2 b) { var tmp = a; a = b; b = tmp; }
        static float At(Vector2 a, Vector2 b, float y) => a.x + (b.x - a.x) * (y - a.y) / (b.y - a.y);

        // Invert the triangle's UV basis to get a position and tangents.
        bool Sample(int[] map, Vector2 p, out Vector3 position, out Vector3 right, out Vector3 up)
        {
            position = right = up = Vector3.zero;
            int x = Mathf.Clamp((int)(p.x * Size), 0, Size - 1);
            int y = Mathf.Clamp((int)(p.y * Size), 0, Size - 1);
            int i = map[y * Size + x] - 1;
            if (i < 0) return false;
            int a = faces[i], b = faces[i + 1], c = faces[i + 2];
            var u = uv[b] - uv[a];
            var v = uv[c] - uv[a];
            float det = u.x * v.y - u.y * v.x;
            if (Mathf.Abs(det) < 1e-9f) return false;
            var ab = points[b] - points[a];
            var ac = points[c] - points[a];
            right = (ab * v.y - ac * u.y) / det;
            up = (ac * u.x - ab * v.x) / det;
            var d = p - uv[a];
            position = points[a] + right * d.x + up * d.y;
            return true;
        }

        // If the cut straddles a hole, start it on the nearest bit of its
        // own membrane. A cut entirely inside the hole gets no shard.
        static bool Nearest(int[] map, Cell cell, out Vector2 result)
        {
            Vector2 lo = cell.Center, hi = cell.Center;
            foreach (var p in cell.Rim) {
                lo = Vector2.Min(lo, p);
                hi = Vector2.Max(hi, p);
            }
            int x0 = Mathf.Max(0, (int)(lo.x * Size)), x1 = Mathf.Min(Size, Mathf.CeilToInt(hi.x * Size));
            int y0 = Mathf.Max(0, (int)(lo.y * Size)), y1 = Mathf.Min(Size, Mathf.CeilToInt(hi.y * Size));
            float best = float.MaxValue;
            result = cell.Center;
            for (int y = y0; y < y1; ++y) {
                for (int x = x0; x < x1; ++x) {
                    if (map[y * Size + x] == 0) continue;
                    var p = new Vector2((x + .5f) / Size, (y + .5f) / Size);
                    float d = (cell.Center - p).sqrMagnitude;
                    if (d < best && cell.Contains(p)) { best = d; result = p; }
                }
            }
            return best < float.MaxValue;
        }

        public List<Cut> Cut(float radius, Random random)
        {
            Project();
            var cuts = new List<Cut>();
            int count = Mathf.Clamp(Mathf.RoundToInt(2 + size * size * (doubleSided ? 10 : 18)), 3, 13);
            float scale = Mathf.Clamp(Mathf.Pow(radius, .6f), .7f, 2.8f);
            for (int side = 0; side < (doubleSided ? 2 : 1); ++side) {
                int[] map = side == 0 ? front : back;
                foreach (var cell in Tears.Split(count, random)) {
                    bool centered = Sample(map, cell.Center, out var origin, out var right, out var up);
                    if (!centered && (!Nearest(map, cell, out var nearest) ||
                                      !Sample(map, nearest, out origin, out right, out up))) continue;
                    var normal = Vector3.Cross(up, right).normalized;
                    if (normal == Vector3.zero) continue;
                    var cut = new Cut {
                        Cell = cell, Length = .70f * size * scale,
                        Origin = origin, Right = right.normalized, Normal = normal
                    };
                    if (centered) {
                        cut.Stretched = new Vector3[Cell.Nodes];
                        for (int i = 1; i < Cell.Nodes; ++i) {
                            var p = cell.Point(i);
                            var d = p - cell.Center;
                            var tangent = right * d.x + up * d.y;
                            if (!Sample(map, p, out var world, out _, out _) ||
                                (world - origin).sqrMagnitude > 4 * tangent.sqrMagnitude)
                                world = origin + tangent;
                            cut.Stretched[i] = Vector3.ClampMagnitude(world - origin, radius * .92f);
                        }
                    }
                    cuts.Add(cut);
                }
            }
            return cuts;
        }
    }

    sealed class Cut
    {
        public Cell Cell;
        public Vector3 Origin, Normal, Right;
        public Vector3[] Stretched;
        public float Length;
    }
}
