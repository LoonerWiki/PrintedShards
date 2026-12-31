using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using HarmonyLib;
using UnityEngine;

[BepInPlugin("local.balloonpump.checkshards", "Check Shards", "1.0.0")]
public sealed class CheckShards : BaseUnityPlugin
{
    BalloonSimulator sim;
    BalloonBodyPhysics body;
    Camera view;
    int renderWarnings;
    readonly string output = Environment.GetEnvironmentVariable("SHARD_IMAGES");
    readonly bool record = Environment.GetEnvironmentVariable("SHARD_FRAMES") == "1";
    static T Get<T>(object obj, string key) => (T)AccessTools.Field(obj.GetType(), key).GetValue(obj);
    object Call(string method, params object[] args) =>
        AccessTools.Method(typeof(BalloonSimulator), method).Invoke(sim, args);
    static void Check(bool ok, string why)
    {
        if (!ok) throw new Exception(why);
    }

    void Choose(BalloonDefinition def)
    {
        int index = Array.IndexOf(Get<BalloonDefinition[]>(sim, "balloonTypes"), def);
        Call("SetBalloonChoicesVisible", true);
        Call("SelectBalloonType", index);
        if (Get<int>(sim, "balloonTypeIndex") != index) Call("SelectBalloonType", index);
        Call("SetBalloonChoicesVisible", false);
        Check(body.Definition == def, "Cannot select " + def.name);
    }

    IEnumerator Start()
    {
        Application.runInBackground = true;
        var test = Run();
        while (true) {
            try {
                if (!test.MoveNext()) break;
            } catch (Exception e) {
                File.WriteAllText("result.txt", "FAIL " + e + "\n");
                Application.Quit(1);
                yield break;
            }
            yield return test.Current;
        }
        File.WriteAllText("result.txt", "PASS: image cuts, physics, tying, selection, pop effects and cleanup.\n");
        Application.Quit();
    }

    void Capture(string name, Vector3 center, Vector3 look, float height, Vector3 up = default)
    {
        if (string.IsNullOrEmpty(output)) return;
        var old = view.targetTexture;
        var active = RenderTexture.active;
        var position = view.transform.position;
        var rotation = view.transform.rotation;
        var fov = view.fieldOfView;
        var near = view.nearClipPlane;
        var target = RenderTexture.GetTemporary(1440, 1080, 24);
        try {
            view.targetTexture = target;
            view.fieldOfView = 40;
            view.nearClipPlane = .012f;
            view.transform.position = center - look.normalized * height * 1.374f;
            view.transform.LookAt(center, up == default ? Vector3.up : up);
            view.Render();
            Read(target, name);
        } finally {
            view.targetTexture = old;
            RenderTexture.active = active;
            view.fieldOfView = fov;
            view.nearClipPlane = near;
            view.transform.SetPositionAndRotation(position, rotation);
            RenderTexture.ReleaseTemporary(target);
        }
    }

    Color32[] Read(RenderTexture target, string name)
    {
        var old = RenderTexture.active;
        var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
        try {
            RenderTexture.active = target;
            image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            if (!string.IsNullOrEmpty(output)) {
                Directory.CreateDirectory(output);
                File.WriteAllBytes(Path.Combine(output, name + ".png"), image.EncodeToPNG());
            }
            return image.GetPixels32();
        } finally {
            RenderTexture.active = old;
            Destroy(image);
        }
    }

    Color32[] Read(Texture2D source, string name)
    {
        var old = RenderTexture.active;
        var target = RenderTexture.GetTemporary(source.width, source.height, 0);
        try {
            Graphics.Blit(source, target);
            return Read(target, name);
        } finally {
            RenderTexture.active = old;
            RenderTexture.ReleaseTemporary(target);
        }
    }

    static Texture2D Ink(MeshRenderer r)
    {
        var block = new MaterialPropertyBlock();
        r.GetPropertyBlock(block, 0);
        return block.GetTexture("_BaseMap") as Texture2D;
    }

    static Mesh MeshOf(MeshRenderer r) => r.GetComponent<MeshFilter>().sharedMesh;

    // Compare against the actual membrane, including the pose of a tied copy.
    static void CheckPlacement(MeshRenderer[] scraps, Matrix4x4 frame, Vector3[] vertices, Vector2[] uv)
    {
        foreach (var r in scraps) {
            var mesh = MeshOf(r);
            var p = Vector2.Scale(mesh.uv[0], new Vector2(2, 1));
            var target = (p - .125f * Vector2.one) / .75f;
            float best = float.MaxValue;
            int nearest = 0;
            for (int i = 0; i < uv.Length; ++i) {
                float d = (target - uv[i]).sqrMagnitude;
                if (d < best) { best = d; nearest = i; }
            }
            var rest = frame.MultiplyPoint3x4(vertices[nearest]);
            var error = Vector3.Distance(rest, mesh.vertices[0]);
            Check(error < .135f, $"Print placed {error:F3} m away from {target}");
        }
    }

    MeshRenderer[] Scraps(GameObject group, int copies, bool hole = false)
    {
        var rubber = group.GetComponentsInChildren<MeshRenderer>().Where(r => r.name == "Rubber fragment").ToArray();
        Check(rubber.Length == 28, "Changed rubber count");
        var scraps = rubber.Where(r => Ink(r)).ToArray();
        if (copies == 0) {
            Check(scraps.Length == 0, "Unexpected print");
            return scraps;
        }
        Check(scraps.Length >= (hole ? 1 : 3 * copies) && scraps.Length < 28, "Printed " + scraps.Length + " shards");
        float area = 0;
        var coverage = new int[32 * 32];
        foreach (var r in scraps) {
            Check(Ink(r) == Ink(scraps[0]), "Texture per fragment");
            var mesh = MeshOf(r);
            Check(mesh.subMeshCount == 2 && mesh.GetIndexCount(1) == 96, "Missing rubber edges");
            var uv = mesh.uv;
            var t = mesh.GetTriangles(0);
            for (int i = 0; i < uv.Length / 2; ++i) {
                Check((uv[i + 49] - uv[i] - new Vector2(.5f, 0)).magnitude < 1e-5f, "Back displaced");
                Check(uv[i].x >= 0 && uv[i].x <= .5f && uv[i].y >= 0 && uv[i].y <= 1, "Atlas bleed");
            }
            for (int i = 0; i < t.Length; i += 3) {
                if (t[i] >= 49) continue;
                var a = uv[t[i]];
                float cross = Vector3.Cross(uv[t[i+1]] - a, uv[t[i+2]] - a).z;
                Check(cross < 1e-6f, "Folded UV triangle " + cross);
                area -= cross * .5f;
            }
            // The perimeter outside the print can ripple. Within the print
            // every point must belong to exactly one scrap per impression.
            for (int s = 0; s < coverage.Length; ++s) {
                float x = ((s % 32 + .5f) / 32 * .75f + .125f) * .5f;
                float y = (s / 32 + .5f) / 32 * .75f + .125f;
                bool inside = false;
                for (int i = 33, j = 48; i <= 48; j = i++) {
                    var a = uv[i];
                    var b = uv[j];
                    if ((a.y > y) != (b.y > y) && x < (b.x - a.x) * (y - a.y) / (b.y - a.y) + a.x)
                        inside = !inside;
                }
                if (inside) ++coverage[s];
            }
        }
        if (hole) {
            // Cuts entirely inside the opening can be absent. Only allow a
            // gap over bare latex, never over part of the selected picture.
            var atlas = Ink(scraps[0]);
            var pixels = Read(atlas, "ring");
            for (int s = 0; s < coverage.Length; ++s) {
                int x = (int)(((s % 32 + .5f) / 32 * .75f + .125f) * atlas.height);
                int y = (int)(((s / 32 + .5f) / 32 * .75f + .125f) * atlas.height);
                Check(coverage[s] == 1 || (coverage[s] == 0 && pixels[y*atlas.width+x].Equals(pixels[0])),
                      "Overlapping or missing print at the opening");
            }
        } else {
            float expected = copies * 1.14f * 1.14f * .75f * .75f * .5f;
            Check(Mathf.Abs(area - expected) < .04f && coverage.All(x => x == copies), $"Incomplete or overlapping cuts, UV area {area}");
        }
        return scraps;
    }

    GameObject Group => Get<GameObject>(sim, "shardGroup");
    void SetPrint(string file, float size)
    {
        BalloonImagePrints.SetSize(body.Definition, size);
        Call("SetBalloonImage", file);
    }

    IEnumerator Run()
    {
        while (!(sim = FindAnyObjectByType<BalloonSimulator>()) || (bool)Call("get_IsLoading")) yield return null;
        Time.captureFramerate = 60;
        view = Get<Camera>(sim, "simulationCamera");
        body = Get<BalloonBodyPhysics>(sim, "balloonPhysics");
        BalloonPopEffects.Set(BalloonPopEffects.Confetti, false);
        BalloonPopEffects.Set(BalloonPopEffects.SlowMo, !record);
        var types = Get<BalloonDefinition[]>(sim, "balloonTypes");
        var round = types.First(d => d.name.Replace("(Clone)", "") == "Round");
        Application.logMessageReceived += CheckWarning;
        var picture = BalloonImagePrints.Import(File.ReadAllBytes("Pip.png"));
        Check(!string.IsNullOrEmpty(picture), "Test image import failed");
        round.color = new Color(.09f, .79f, .86f);
        Choose(round);
        SetPrint(picture, .68f);
        body.Pump(6, false);
        yield return new WaitForSeconds(.8f);
        var center = body.Center;
        float radius = body.Radius;
        float relaxed = .70f * BalloonImagePrints.SizeFor(round) * Mathf.Clamp(Mathf.Pow(radius, .6f), .7f, 2.8f);
        var source = body.GetComponent<MeshFilter>().sharedMesh;
        var uv = source.uv;
        var vertices = source.vertices;
        Func<float, float, Vector3> locate = (x, y) => body.transform.TransformPoint(
            vertices[Enumerable.Range(0, uv.Length).OrderBy(i => (uv[i] - new Vector2(x, y)).sqrMagnitude).First()]);
        var look = (center - locate(.5f, .5f)).normalized;
        var up = locate(.5f, .7f) - locate(.5f, .3f);
        Capture("before", center, look, 2.5f * radius, up);
        var frame = body.transform.localToWorldMatrix;
        int warnings = renderWarnings;
        // The game's slow-mo timer uses wall time, including time writing
        // PNGs. For frame-by-frame recording, run at a fixed 300 Hz instead.
        float step = Time.fixedDeltaTime;
        if (record) {
            Time.fixedDeltaTime = 1f / 300;
            Time.captureFramerate = 300;
        }
        Call("PopBalloon");
        var scraps = Scraps(Group, 1);
        CheckPlacement(scraps, frame, vertices, uv);
        if (!record) Check(Time.timeScale < .5f, "Slow motion didn't start");
        var atlas = Ink(scraps[0]);
        var pixels = Read(atlas, "print");
        int mid = atlas.height / 2 * atlas.width + atlas.width / 4;
        var front = pixels[mid];
        var back = pixels[mid + atlas.width / 2];
        var transparent = pixels[atlas.height / 6 * atlas.width + atlas.height / 6];
        Check(Mathf.Abs(pixels[0].r / 255f - round.color.r) < .01f && pixels[0].Equals(transparent) &&
              front.r > 225 && front.g < 160 &&
              back.r > pixels[0].r && back.r < front.r, "Wrong print color, transparency or reverse");
        var start = scraps.Select(r => MeshOf(r).vertices[0]).ToArray();
        float span = scraps.Sum(r => MeshOf(r).bounds.size.magnitude);
        var releaseTime = Time.time;
        bool halfway = false;
        for (int tick = 0; tick < (record ? 72 : 30); ++tick) {
            if (tick == 0) Capture("pop", center, look, 2.5f * radius, up);
            if (tick == 4) Capture("opening", center, look, 2.5f * radius, up);
            float elapsed = Time.time - releaseTime;
            if (!halfway && elapsed >= .033f) {
                float moving = scraps.Sum(r => MeshOf(r).bounds.size.magnitude);
                float travel = scraps.Select((r, i) => Vector3.Distance(start[i], MeshOf(r).vertices[0])).Average();
                Logger.LogInfo($"At {elapsed*1000:F1} ms: span {moving:F2} m, travel {travel:F2} m");
                Check(moving > .32f * span && moving < .75f * span, "Recoil skipped");
                Check(travel < .25f, "Excessive launch speed");
                halfway = true;
            }
            if (record) Capture($"frame{tick:D3}", center, look, 2.5f * radius, up);
            if (tick == 29) {
                Capture("flying", center, look, 2.9f * radius, up);
                for (int i = 0; i < scraps.Length; ++i) {
                    var mesh = MeshOf(scraps[i]);
                    Capture("close" + i, mesh.vertices[0], -mesh.normals[0], .25f);
                }
            }
            yield return null;
        }
        float curled = scraps.Sum(r => MeshOf(r).bounds.size.magnitude);
        Check(halfway && span > 1.8f * curled, "No recoil");
        Logger.LogInfo($"Recoil: {scraps.Length} pieces, combined span {span:F2} to {curled:F2} m");
        if (record) {
            Time.fixedDeltaTime = step;
            Time.captureFramerate = 60;
        }
        yield return new WaitForSeconds(2.4f);
        Check(Mathf.Abs(Time.timeScale - 1) < .001f, "Slow motion didn't finish");
        BalloonPopEffects.Set(BalloonPopEffects.SlowMo, false);
        Time.captureFramerate = 30;
        for (int i = 0; i < scraps.Length; ++i) {
            var mesh = MeshOf(scraps[i]);
            var landed = mesh.vertices;
            var pos = landed[0];
            Check(Vector3.Distance(pos, start[i]) > .03f, $"Shard {i} stayed at its starting position");
            // A long diagonal cut can have a large bounding box after rotating.
            // Compare each node to its own unfolded distance from the center,
            // allowing for the thickness and elasticity of the rubber.
            var coords = mesh.uv;
            for (int j = 1; j < landed.Length / 2; ++j) {
                var delta = Vector2.Scale(coords[j] - coords[0], new Vector2(2, 1)) / .75f;
                float length = delta.magnitude * relaxed;
                float actual = Vector3.Distance(pos, landed[j]);
                Check(actual <= length * 1.15f + .005f,
                      $"Shard {i} node {j} stretched to {actual:F3} m, expected up to {length:F3} m before flex");
            }
            Capture("floor" + i, pos, new Vector3(.24f, -1, .28f), .21f);
        }
        Call("ResetGame");
        yield return null;
        Check(atlas && Ink(scraps[0]) == atlas, "Reset discarded previous print");
        Call("CleanUp");
        yield return null;
        yield return null;
        Check(!atlas && !scraps[0], "Clean Up leaked the print");
        Check(renderWarnings == warnings, "Render texture warning during imported print burst");

        body.Pump(4, false);
        yield return new WaitForSeconds(.55f);
        source = body.GetComponent<MeshFilter>().sharedMesh;
        var tiedUV = source.uv;
        var tiedVertices = source.vertices;
        Call("TieBalloon");
        var tied = Get<List<TiedBalloon>>(sim, "tiedBalloons").Single();
        SetPrint("builtin:smile_black", .2f);
        yield return new WaitForSeconds(.55f);
        body.Pump(4, false);
        yield return new WaitForSeconds(.45f);
        var tiedFrame = tied.GetComponentsInChildren<MeshRenderer>().First(r => r.name == body.name)
                            .transform.localToWorldMatrix;
        warnings = renderWarnings;
        Call("PopTied", tied);
        Call("PopBalloon");
        var tiedGroup = Get<List<GameObject>>(sim, "tiedPops").Last();
        var old = Scraps(tiedGroup, 1);
        CheckPlacement(old, tiedFrame, tiedVertices, tiedUV);
        Check(old.Length == scraps.Length, "Tied balloon used the new print size");
        var saved = Read(Ink(old[0]), "tied");
        Check(saved[mid].r == front.r, "Tied print changed");
        var small = Scraps(Group, 1);
        Check(small.Length < old.Length && Ink(old[0]) != Ink(small[0]), "Small print or independent pops failed");
        var smile = Ink(small[0]);
        var black = Read(smile, "small");
        Check(black[mid].Equals(black[0]) && black[mid - smile.height / 9 + smile.width * (smile.height / 12)].g < 50,
              "Built-in smile missing or changed");
        Call("ResetGame");
        Call("CleanUp");
        yield return null;
        Check(!tiedGroup, "Tied group survived cleanup");
        Check(renderWarnings == warnings, "Render texture warning during simultaneous pops");

        BalloonPopEffects.Set(BalloonPopEffects.Rubber, false);
        body.Pump(4, false);
        yield return new WaitForSeconds(.35f);
        Call("PopBalloon");
        Check(!Group.GetComponent<BalloonDebris>() && Group.transform.childCount == 0, "Ignored Rubber off");
        BalloonPopEffects.Set(BalloonPopEffects.Rubber, true);
        Call("ResetGame");
        SetPrint("", .5f);
        yield return new WaitForSeconds(.3f);
        Call("PopBalloon");
        Scraps(Group, 0);
        Call("ResetGame");

        foreach (var def in types.Where(BalloonImagePrints.Takes)) {
            Choose(def);
            SetPrint("builtin:smile_white", .8f);
            body.Pump(4, false);
            yield return new WaitForSeconds(.85f);
            warnings = renderWarnings;
            if (def == round) {
                body.Pump(2000, false);
                yield return new WaitForSeconds(.12f);
            } else Call("PopBalloon");
            var pieces = Scraps(Group, def.keepShape ? 2 : 1, def.name == "Blossom" || def.name == "Geo");
            Logger.LogInfo($"{def.name}: {pieces.Length} pieces across the print");
            if (!string.IsNullOrEmpty(output)) Read(Ink(pieces[0]), def.name);
            Call("ResetGame");
            Call("CleanUp");
            yield return null;
            Check(renderWarnings == warnings, "Render texture warning popping " + def.name);
        }
        Application.logMessageReceived -= CheckWarning;
    }

    void CheckWarning(string message, string trace, LogType type)
    {
        // Stock image import and loading can warn on this Unity build.
        // Track new warnings specifically between the pop and cleanup.
        if (message.Contains("Releasing render texture")) ++renderWarnings;
    }
}
