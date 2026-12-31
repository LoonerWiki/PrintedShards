using UnityEngine;
using Scrap = PrintedShreds.Scrap;

namespace PrintedShards
{
    // One texture per pop, shared by every printed fragment.
    sealed class Ink : MonoBehaviour
    {
        const int Size = Print.Size, Border = Size / 6, Side = Size + 2 * Border;
        static readonly Color32[] pixels = new Color32[Side * Side * 2];
        static Texture last;
        static Color32[] picture;
        public Texture2D Atlas { get; private set; }

        public static Vector2 Map(Vector2 uv, int back)
        {
            var p = (uv * Size + Vector2.one * Border) / Side;
            return new Vector2((p.x + back) * .5f, p.y);
        }

        // The game's pictures are GPU-only. Keep just the most recent
        // downsample, so repeated pops of the same design need no readback.
        static void Read(Texture source)
        {
            if (source == last) return;
            var old = RenderTexture.active;
            var target = RenderTexture.GetTemporary(Size, Size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var image = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
            try {
                Graphics.Blit(source, target);
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, Size, Size), 0, 0, false);
                picture = image.GetPixels32();
                last = source;
            } finally {
                RenderTexture.active = old;
                RenderTexture.ReleaseTemporary(target);
                Destroy(image);
            }
        }

        public void Bake(Print print, Color32 rubber)
        {
            Read(print.Picture);
            for (int i = 0; i < pixels.Length; ++i) pixels[i] = rubber;
            for (int y = 0; y < Size; ++y) {
                int dst = (y + Border) * 2 * Side + Border;
                for (int x = 0; x < Size; ++x) {
                    int i = y * Size + x;
                    var ink = picture[i];
                    if (ink.a == 0 || !print.Printed(i)) continue;
                    pixels[dst + x] = Blend(rubber, ink, ink.a);
                    // A weaker impression shows through from the inside.
                    pixels[dst + x + Side] = Blend(rubber, ink, ink.a * 45 / 100);
                }
            }
            Atlas = new Texture2D(2 * Side, Side, TextureFormat.RGBA32, true) {
                name = "Torn print", wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear, anisoLevel = 2
            };
            Atlas.SetPixels32(pixels);
            Atlas.Apply(true, true);
        }

        static Color32 Blend(Color32 a, Color32 b, int weight) => new Color32(
            (byte)((a.r * (255 - weight) + b.r * weight + 127) / 255),
            (byte)((a.g * (255 - weight) + b.g * weight + 127) / 255),
            (byte)((a.b * (255 - weight) + b.b * weight + 127) / 255), 255);

        Scrap[] releasing;
        float start;

        public void Release(Scrap[] scraps)
        {
            start = Time.time;
            releasing = scraps;
            Update();
        }

        // Only the first few frames need extra work. Use scaled game time
        // so the release respects the built-in slow-motion and pause modes.
        void Update()
        {
            if (releasing == null) return;
            float elapsed = (Time.time - start) / .085f;
            foreach (var scrap in releasing) scrap.Recoil(elapsed);
            if (elapsed >= 1) {
                releasing = null;
                enabled = false;
            }
        }

        void OnDestroy()
        {
            if (Atlas) Destroy(Atlas);
        }
    }
}
