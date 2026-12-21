using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Motherboards;
using HarmonyLib;
using TerrainSystem;
using TerrainSystem.Lods;
using UnityEngine;
using Verboten.Core;

namespace Verboten.Game
{
    public static class Flares
    {
        private const string Prefab = "ItemRoadFlare";
        public const int LandingZoneFlares = 12;
        private const float Height = 1.5f;
        private const int MaxPerArea = 32;

        private sealed class Lit
        {
            public long Id;
            public ColorType Color;
            public float Until;
        }

        private static readonly Dictionary<string, Lit> Spots = new Dictionary<string, Lit>();
        private static readonly HashSet<long> Ids = new HashSet<long>();

        public static void Register()
        {
            Hooks.Add(Hooks.Kind.Protection, "Border flares do not set gas on fire", "RoadFlare.OnAtmosphericTick",
                () => AccessTools.Method(typeof(RoadFlare), nameof(RoadFlare.OnAtmosphericTick), Type.EmptyTypes),
                typeof(Flares), prefix: nameof(NoFirePrefix));
        }

        private static bool NoFirePrefix(RoadFlare __instance) => __instance == null || !IsFlare(__instance.ReferenceId);

        public static bool IsFlare(long referenceId) => referenceId != 0 && Ids.Contains(referenceId);

        public static void AtCorners(IList<Claim> group, bool own, float seconds)
        {
            if (group == null || group.Count == 0) return;
            var color = own ? ColorType.Gray : ColorType.Khaki;
            var parts = new List<Box>();
            foreach (var c in group) parts.Add(c.Bounds);
            var corners = ClaimGeometry.OutlineCorners(parts);
            int step = Math.Max(1, (corners.Count + MaxPerArea - 1) / MaxPerArea);
            var result = new Placed();
            for (int k = 0; k < corners.Count; k += step)
            {
                var (x, z) = corners[k];
                result.Add(Place($"c:{Mathf.RoundToInt(x * 10f)}:{Mathf.RoundToInt(z * 10f)}", x, z, group[0].AnchorY, color, seconds));
            }
            result.Log($"corners of {group[0].DisplayName}" + (group.Count > 1 ? $" (+{group.Count - 1} touching)" : ""), corners.Count);
        }

        public static void AtCorners(Claim claim, bool own, float seconds)
        {
            if (claim != null) AtCorners(new List<Claim> { claim }, own, seconds);
        }

        public static void AroundLandingZone(LandingZone zone, int number, float y, float seconds)
        {
            float r = zone.ProtectedRadius;
            var result = new Placed();
            for (int i = 0; i < LandingZoneFlares; i++)
            {
                double a = 2 * Math.PI * i / LandingZoneFlares;
                float x = zone.X - r * (float)Math.Sin(a), z = zone.Z - r * (float)Math.Cos(a);
                var color = i % (LandingZoneFlares / 4) == 0 ? ColorType.Yellow : ColorType.Red;
                result.Add(Place($"z:{number}:{i}", x, z, y, color, seconds));
            }
            result.Log($"landing zone {number + 1}", LandingZoneFlares);
        }

        private enum Outcome { Lit, LitNoGround, StillBurning, Failed }

        private sealed class Placed
        {
            private int _lit, _noGround, _burning, _failed;

            public void Add(Outcome o)
            {
                if (o == Outcome.Lit) _lit++;
                else if (o == Outcome.LitNoGround) _noGround++;
                else if (o == Outcome.StillBurning) _burning++;
                else _failed++;
            }

            public void Log(string what, int wanted)
            {
                string line = $"Flares at the {what}: {wanted} wanted, {_lit} lit on the ground, {_burning} already burning" +
                              (_noGround > 0 ? $", {_noGround} WITHOUT ground below (at the viewer's height)" : "") +
                              (_failed > 0 ? $", {_failed} FAILED" : "") + ".";
                if (_noGround > 0 || _failed > 0) Plugin.Log.LogWarning(line); else Plugin.Log.LogInfo(line);
            }
        }

        private static Outcome Place(string key, float x, float z, float y, ColorType color, float seconds)
        {
            if (!GameManager.RunSimulation) return Outcome.Failed;
            float until = Time.unscaledTime + seconds;
            if (Spots.TryGetValue(key, out var lit))
            {
                var existing = Thing.Find(lit.Id);
                if (existing != null && !existing.BeingDestroyed && lit.Color == color) { lit.Until = until; return Outcome.StillBurning; }
                Remove(key);
            }
            try
            {
                bool ground = TryGroundAt(x, z, y, out float groundY);
                var at = new Vector3(x, groundY + Height, z);
                var flare = OnServer.Create<RoadFlare>(Prefab, at, Quaternion.Euler(180f, 0f, 0f));
                if (flare == null) return Outcome.Failed;
                var body = flare.RigidBody;
                if (body != null) body.isKinematic = true;
                flare.CanPickup = false;
                var swatch = GameManager.GetColorSwatch((int)color);
                if (swatch != null) OnServer.SetCustomColor(flare, swatch.Index);
                flare.WaitThenBurn().Forget();
                Spots[key] = new Lit { Id = flare.ReferenceId, Color = color, Until = until };
                Ids.Add(flare.ReferenceId);
                return ground ? Outcome.Lit : Outcome.LitNoGround;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Could not light a border flare: {ex.Message}");
                return Outcome.Failed;
            }
        }

        private static bool TryGroundAt(float x, float z, float fallback, out float y)
        {
            var from = new Vector3(x, fallback + 500f, z);
            if (Physics.Raycast(from, Vector3.down, out var hit, 1500f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                y = hit.point.y;
                if (DensityAt(new Vector3(x, y + 1.5f, z)) > 0.5f && TryTerrainTop(x, z, y + 500f, y + 1.5f, out float top)) y = top;
                return true;
            }
            if (TryTerrainTop(x, z, fallback + 500f, fallback - 1000f, out y)) return true;
            y = fallback;
            return false;
        }

        private const float CellCentre = 0.499f;

        private static bool TryTerrainTop(float x, float z, float from, float to, out float y)
        {
            y = 0f;
            float fx = x - CellCentre, fz = z - CellCentre;
            int x0 = Mathf.FloorToInt(fx), z0 = Mathf.FloorToInt(fz);
            float tx = fx - x0, tz = fz - z0;
            if (!TryColumnTop(x0, z0, from, to, out float h00)) return false;
            float near = Mathf.Min(from, h00 + 8f);
            if (!TryColumnTop(x0 + 1, z0, near, to, out float h10) && !TryColumnTop(x0 + 1, z0, from, to, out h10)) return false;
            if (!TryColumnTop(x0, z0 + 1, near, to, out float h01) && !TryColumnTop(x0, z0 + 1, from, to, out h01)) return false;
            if (!TryColumnTop(x0 + 1, z0 + 1, near, to, out float h11) && !TryColumnTop(x0 + 1, z0 + 1, from, to, out h11)) return false;
            y = Mathf.Lerp(Mathf.Lerp(h00, h10, tx), Mathf.Lerp(h01, h11, tx), tz);
            return true;
        }

        private static bool TryColumnTop(int cx, int cz, float from, float to, out float y)
        {
            y = 0f;
            var lods = LodManager.Instance;
            if (lods == null) return false;
            var range = lods.TerrainHeight;
            int high = Mathf.FloorToInt(Mathf.Min(from, range.y)), low = Mathf.CeilToInt(Mathf.Max(to, range.x));
            if (high <= low) return false;
            float above = Density(cx, high, cz);
            if (above > 0.5f) return false;
            for (int h = high - 1; h >= low; h--)
            {
                float d = Density(cx, h, cz);
                if (d > 0.5f)
                {
                    y = h + CellCentre + (d - 0.5f) / (d - above);
                    return true;
                }
                above = d;
            }
            return false;
        }

        private static float DensityAt(Vector3 p)
        {
            float fx = p.x - CellCentre, fy = p.y - CellCentre, fz = p.z - CellCentre;
            int x0 = Mathf.FloorToInt(fx), y0 = Mathf.FloorToInt(fy), z0 = Mathf.FloorToInt(fz);
            float tx = fx - x0, ty = fy - y0, tz = fz - z0;
            float Layer(int cy) => Mathf.Lerp(Mathf.Lerp(Density(x0, cy, z0), Density(x0 + 1, cy, z0), tx),
                                              Mathf.Lerp(Density(x0, cy, z0 + 1), Density(x0 + 1, cy, z0 + 1), tx), tz);
            return Mathf.Lerp(Layer(y0), Layer(y0 + 1), ty);
        }

        private static float Density(int cx, int cy, int cz) =>
            VoxelTerrain.GetDensityWorldSpace(new Vector3(cx + 0.5f, cy + 0.5f, cz + 0.5f));

        public static void Tick()
        {
            if (Spots.Count == 0) return;
            float now = Time.unscaledTime;
            List<string> done = null;
            foreach (var kv in Spots)
            {
                bool over = now >= kv.Value.Until;
                if (!over)
                {
                    var thing = Thing.Find(kv.Value.Id);
                    over = thing == null || thing.BeingDestroyed || thing.RootParentHuman != null;
                }
                if (over) (done ?? (done = new List<string>())).Add(kv.Key);
            }
            if (done != null) foreach (var key in done) Remove(key);
        }

        public static void RemoveAll()
        {
            foreach (var key in new List<string>(Spots.Keys)) Remove(key);
        }

        private static void Remove(string key)
        {
            if (!Spots.TryGetValue(key, out var lit)) return;
            Spots.Remove(key);
            Ids.Remove(lit.Id);
            try
            {
                var thing = Thing.Find(lit.Id);
                if (thing != null && !thing.BeingDestroyed) OnServer.Destroy(thing);
            }
            catch (Exception ex) { Plugin.Log.LogWarning($"Could not remove a flare: {ex.Message}"); }
        }

        public static void Reset()
        {
            Spots.Clear();
            Ids.Clear();
        }
    }
}
