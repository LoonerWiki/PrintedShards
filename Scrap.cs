using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using PrintedShards;
using UnityEngine;
using Random = System.Random;

// Stretched Shards 1.0.0 patches Shape by its original fully qualified
// name. Harmony needs the declaring type, so keep just this type stable.
namespace PrintedShreds
{
    sealed class Scrap
    {
        // BalloonDebris owns the solver and its mesh. Each piece is a center
        // and three rings, with the reverse face at the same node indices +49.
        const int Nodes = Cell.Nodes;
        static readonly Type Piece = AccessTools.Inner(typeof(BalloonDebris), "Piece");
        static readonly Type Link = AccessTools.Inner(typeof(BalloonDebris), "Link");
        static readonly FieldInfo Points = AccessTools.Field(Piece, "points");
        static readonly FieldInfo Vertices = AccessTools.Field(Piece, "vertices");
        static readonly FieldInfo Previous = AccessTools.Field(Piece, "previous");
        static readonly FieldInfo Links = AccessTools.Field(Piece, "links");
        static readonly FieldInfo Surface = AccessTools.Field(Piece, "mesh");
        static readonly FieldInfo A = AccessTools.Field(Link, "a");
        static readonly FieldInfo B = AccessTools.Field(Link, "b");
        static readonly FieldInfo Length = AccessTools.Field(Link, "length");
        static readonly FieldInfo Stiffness = AccessTools.Field(Link, "stiffness");
        static readonly MethodInfo Refresh = AccessTools.Method(typeof(BalloonDebris), "UpdateMesh");

        public MeshRenderer Renderer;
        Mesh mesh;
        object piece;
        Vector3[] points, previous;
        Vector3[] stretched, simulated, display;
        float releaseSpeed;

        public static Scrap[] Match(BalloonDebris group, Array pieces, List<Cut> cuts)
        {
            var available = new List<Scrap>();
            var renderers = new Dictionary<Mesh, MeshRenderer>();
            foreach (var filter in group.GetComponentsInChildren<MeshFilter>())
                if (filter.sharedMesh) renderers[filter.sharedMesh] = filter.GetComponent<MeshRenderer>();
            foreach (object piece in pieces) {
                var mesh = (Mesh)Surface.GetValue(piece);
                var points = (Vector3[])Points.GetValue(piece);
                if (!mesh || points.Length != Nodes || mesh.vertexCount != 2 * Nodes ||
                    !renderers.TryGetValue(mesh, out var renderer) || !renderer) continue;
                available.Add(new Scrap {
                    piece = piece, mesh = mesh, Renderer = renderer, points = points,
                    previous = (Vector3[])Previous.GetValue(piece)
                });
            }
            if (available.Count < cuts.Count) throw new InvalidOperationException("Unknown rubber mesh");

            // Use up nearby shards first. Leave the unprinted side alone.
            var result = new Scrap[cuts.Count];
            for (int i = 0; i < result.Length; ++i) {
                float best = float.MaxValue;
                int choice = 0;
                for (int j = 0; j < available.Count; ++j) {
                    float d = (cuts[i].Origin - available[j].points[0]).sqrMagnitude;
                    if (d < best) { choice = j; best = d; }
                }
                result[i] = available[choice];
                available.RemoveAt(choice);
            }
            return result;
        }

        public void Shape(Cut cut, Ink ink, Bounds room, Vector3 velocity, Random random)
        {
            var cell = cut.Cell;
            var n = cut.Normal;
            var up = Vector3.Cross(cut.Right, n);
            float angle = (float)random.NextDouble() * Mathf.PI;
            var roll = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            var x = cut.Right * roll.x + up * roll.y;
            var y = Vector3.Cross(x, n);
            float span = 0;
            foreach (var p in cell.Rim)
                span = Mathf.Max(span, Mathf.Abs(Vector2.Dot(roll, p - cell.Center)));
            float curl = (.75f + .7f * (float)random.NextDouble()) / (span * cut.Length);
            if (random.Next(2) == 0) curl = -curl;

            // Keep the inherited velocity and the game's outward kick, but
            // turn the kick toward the original print's local surface normal.
            float step = .5f * Time.fixedDeltaTime;
            var carry = Vector3.ClampMagnitude(velocity, 3) * step;
            var turn = Quaternion.FromToRotation(mesh.normals[0], n);
            var delta = carry + turn * (points[0] - previous[0] - carry);
            var spin = y * (step * (16 * (float)random.NextDouble() - 8));
            // The game switches to 20% speed just after Build, before the
            // solver sees its first frame. Its Verlet velocity is per step.
            if (BalloonPopEffects.IsOn(BalloonPopEffects.SlowMo) && Time.timeScale > .2f) {
                float ratio = .2f / Time.timeScale;
                delta *= ratio;
                spin *= ratio;
            }
            var bounds = new Bounds(Vector3.zero, Vector3.zero);
            var uv = new Vector2[2 * Nodes];
            for (int i = 0; i < Nodes; ++i) {
                var p = cell.Point(i);
                uv[i] = Ink.Map(p, 0);
                uv[i + Nodes] = Ink.Map(p, 1);
                var plane = (p - cell.Center) * cut.Length;
                float a = Vector2.Dot(plane, roll);
                float b = plane.y * roll.x - plane.x * roll.y;
                // Bend about a random axis without stretching the artwork.
                points[i] = x * (Mathf.Sin(a * curl) / curl) + y * b +
                            n * ((1 - Mathf.Cos(a * curl)) / curl + .12f * b * Mathf.Sin(a * curl * 2));
                bounds.Encapsulate(points[i]);
            }
            var pad = Vector3.one * .008f;
            var center = Vector3.Max(room.min + pad - bounds.min,
                         Vector3.Min(room.max - pad - bounds.max, cut.Origin + n * .025f));
            for (int i = 0; i < Nodes; ++i) {
                var offset = points[i];
                points[i] = center + offset;
                previous[i] = points[i] - delta - Vector3.Cross(spin, offset);
            }

            // Set the new relaxed lengths once, before the first physics
            // step. The native constraints, gravity and collisions take over.
            var links = (Array)Links.GetValue(piece);
            for (int i = 0; i < links.Length; ++i) {
                var link = links.GetValue(i);
                var a = points[(int)A.GetValue(link)];
                var b = points[(int)B.GetValue(link)];
                Length.SetValue(link, Vector3.Distance(a, b));
                // The weak cross-links resist folding. Give the wider inked
                // patches enough spring to avoid collapsing into a tight knot.
                if ((float)Stiffness.GetValue(link) < .01f) Stiffness.SetValue(link, .045f);
                links.SetValue(link, i);
            }
            Refresh.Invoke(null, new[] { piece });
            mesh.uv = uv;
            Paint(ink);
            stretched = cut.Stretched;
            simulated = (Vector3[])Vertices.GetValue(piece);
            display = new Vector3[2 * Nodes];
            releaseSpeed = 1 + .3f * (float)random.NextDouble();
        }

        // Start close to the inflated surface, open gaps along the cuts and
        // spring down to the moving solver mesh. Keep the extra stretch out
        // of the constraints, or the first step can fling the scraps away.
        public void Recoil(float elapsed)
        {
            if (stretched == null || !mesh) return;
            float t = Mathf.Clamp01(1 - elapsed * releaseSpeed);
            float amount = .90f * t * t;
            for (int i = 0; i < Nodes; ++i) {
                var shift = (points[0] + stretched[i] - points[i]) * amount;
                display[i] = simulated[i] + shift;
                display[i + Nodes] = simulated[i + Nodes] + shift;
            }
            mesh.vertices = display;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }

        void Paint(Ink ink)
        {
            // Only the two skins are inked. Side triangles span both halves
            // of the atlas and should use the original solid rubber instead.
            var faces = new List<int>();
            var edges = new List<int>();
            var t = mesh.triangles;
            for (int i = 0; i < t.Length; i += 3) {
                bool front = t[i] < Nodes;
                var list = (t[i + 1] < Nodes) == front && (t[i + 2] < Nodes) == front ? faces : edges;
                list.Add(t[i]);
                list.Add(t[i + 1]);
                list.Add(t[i + 2]);
            }
            mesh.subMeshCount = 2;
            mesh.SetTriangles(faces, 0, false);
            mesh.SetTriangles(edges, 1, false);
            var latex = Renderer.sharedMaterial;
            Renderer.sharedMaterials = new[] { latex, latex };
            var block = new MaterialPropertyBlock();
            Renderer.GetPropertyBlock(block);
            float light = block.GetColor("_BaseColor").maxColorComponent;
            float baseLight = latex.color.maxColorComponent;
            float factor = baseLight > .001f ? light / baseLight : 1;
            block.SetColor("_BaseColor", new Color(factor, factor, factor, 1));
            block.SetTexture("_BaseMap", ink.Atlas);
            Renderer.SetPropertyBlock(block, 0);
        }
    }
}

