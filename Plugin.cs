using System;
using System.Runtime.CompilerServices;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using Scrap = PrintedShreds.Scrap;

[assembly: System.Reflection.AssemblyDescription("Splits the balloon print across the torn pieces of latex when a balloon pops.")]
[assembly: System.Reflection.AssemblyMetadata("TestedGameVersion", "1.03")]

namespace PrintedShards
{
    [BepInPlugin(Id, "Printed Shards", "1.0.1")]
    public sealed class Plugin : BaseUnityPlugin
    {
        // Keep the published ID for BepInEx upgrades and Stretched Shards 1.0.0.
        const string Id = "local.balloonpump.printedshreds";
        static readonly ConditionalWeakTable<TiedBalloon, Print> tiedPrints =
            new ConditionalWeakTable<TiedBalloon, Print>();
        static BepInEx.Logging.ManualLogSource log;
        static Renderer rug;

        void Awake()
        {
            log = Logger;
            var h = new Harmony(Id);
            try {
                h.Patch(AccessTools.Method(typeof(TiedBalloon), "Create"),
                        postfix: new HarmonyMethod(typeof(Plugin), nameof(Tied)));
                foreach (var source in new[] { typeof(BalloonBodyPhysics), typeof(TiedBalloon) })
                    h.Patch(AccessTools.Method(typeof(BalloonDebris), "Build", new[] { source, typeof(BasementRoom) }),
                            postfix: new HarmonyMethod(typeof(Plugin), nameof(Burst)));
            } catch (Exception e) {
                h.UnpatchSelf();
                log.LogError("Cannot install Printed Shards on this game version: " + e);
            }
        }

        // The tied copy can discard its CPU mesh. Save the UVs and positions
        // from the original, in the local frame of the corresponding copy.
        static void Tied(BalloonBodyPhysics physics, TiedBalloon __result)
        {
            if (!__result) return;
            try {
                var print = Print.Read(physics);
                if (print == null) return;
                foreach (var r in __result.GetComponentsInChildren<MeshRenderer>()) {
                    if (r.name != physics.name) continue;
                    print.Frame = r.transform;
                    tiedPrints.Add(__result, print);
                    return;
                }
            } catch (Exception e) {
                log.LogWarning("Cannot save the tied print: " + e);
            }
        }

        // Build only runs for Rubber. Leave the original pieces, their
        // lifetimes and all other effects under the game's control.
        static void Burst(BalloonDebris __instance, Component __0, BasementRoom __1,
                          Array ___pieces, Bounds ___room, ref Bounds[] ___obstacles)
        {
            try {
                Print print;
                float radius;
                Vector3 velocity;
                if (__0 is BalloonBodyPhysics body) {
                    print = Print.Read(body);
                    if (print == null) return;
                    radius = body.Radius;
                    velocity = body.MeanVelocity;
                } else {
                    var tied = (TiedBalloon)__0;
                    if (!tiedPrints.TryGetValue(tied, out print)) return;
                    tiedPrints.Remove(tied);
                    radius = tied.Radius;
                    velocity = tied.Body ? tied.Body.linearVelocity : Vector3.zero;
                }
                if (!print.Frame || !print.Picture) return;
                var random = new System.Random(__instance.GetHashCode() ^ Time.frameCount);
                var cuts = print.Cut(radius, random);
                if (cuts.Count == 0 || cuts.Count > ___pieces.Length) return;
                var scraps = Scrap.Match(__instance, ___pieces, cuts);
                var ink = __instance.gameObject.AddComponent<Ink>();
                ink.Bake(print, scraps[0].Renderer.sharedMaterial.color);
                if (__1.CurrentRoom == BasementRoom.RoomKind.Bedroom) AddRug(ref ___obstacles);
                for (int i = 0; i < cuts.Count; ++i)
                    scraps[i].Shape(cuts[i], ink, ___room, velocity, random);
                ink.Release(scraps);
            } catch (Exception e) {
                log.LogWarning("Could not transfer this print to the rubber: " + e);
            }
        }

        // The bedroom rug and its stripes are decorative, so the game's
        // solver normally lets scraps settle under them. Only change the
        // obstacles of this debris group. Include the fringe at both ends.
        static void AddRug(ref Bounds[] obstacles)
        {
            if (!rug) {
                var go = GameObject.Find("Woven rug");
                if (go) rug = go.GetComponent<Renderer>();
            }
            if (!rug || !rug.enabled || !rug.gameObject.activeInHierarchy) return;
            var surface = rug.bounds;
            surface.SetMinMax(surface.min - new Vector3(0, .1f, .1f),
                              surface.max + new Vector3(0, .0035f, .1f));
            Array.Resize(ref obstacles, obstacles.Length + 1);
            obstacles[obstacles.Length - 1] = surface;
        }
    }
}
