using System;
using PrintedShards;
using UnityEngine;

// Run without a player so rare combinations of seeds are cheap to check.
static class CheckLayouts
{
    static void Main()
    {
        const int layouts = 100000;
        for (int i = 0; i < layouts; ++i) {
            int count = 3 + i % 11;
            var cells = Tears.Split(count, new System.Random(127 * i));
            if (cells.Length != count) throw new Exception("Missing pieces at " + i);
            foreach (var cell in cells) {
                if (cell.Rim.Count != Tears.Sides) throw new Exception("Wrong rim size at " + i);
                for (int j = 0; j < cell.Rim.Count; ++j) {
                    var p = cell.Rim[j];
                    var a = p - cell.Center;
                    var b = cell.Rim[(j + 1) % Tears.Sides] - cell.Center;
                    if (!(a.x * b.y > a.y * b.x)) throw new Exception("Folded cut at " + i);
                    if (p.x < -1f/6 || p.x > 7f/6 || p.y < -1f/6 || p.y > 7f/6)
                        throw new Exception("Cut outside the texture at " + i);
                }
            }
            for (int k = 0; k < 64; ++k) {
                var p = new Vector2((k % 8 + .4653f) / 8, (k / 8 + .3179f) / 8);
                int hits = 0;
                foreach (var cell in cells) if (cell.Contains(p)) ++hits;
                if (hits != 1) throw new Exception($"Overlap or gap at layout {i}, sample {k}");
            }
        }
        Console.WriteLine($"PASS: {layouts} tear layouts, winding, texture margins and sampled coverage.");
    }
}
