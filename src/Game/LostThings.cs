using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Objects;
using UnityEngine;

namespace Verboten.Game
{
    public static class LostThings
    {
        private const float Every = 5f, Limit = 8192f, Inside = 2048f;

        private static Dictionary<long, Vector3> _places = new Dictionary<long, Vector3>();
        private static float _next;

        public static void Reset() => _places.Clear();

        public static void Tick()
        {
            float now = Time.unscaledTime;
            if (now < _next || !GameManager.RunSimulation || GameManager.GameState != GameState.Running || World.IsJoinPause) return;
            _next = now + Every;

            var places = new Dictionary<long, Vector3>(_places.Count);
            var lost = new List<DynamicThing>();
            OcclusionManager.AllDynamicThings.ForEach(thing =>
            {
                if (thing == null || thing.BeingDestroyed || thing.ParentSlot != null) return;
                var p = thing.Position;
                bool known = _places.TryGetValue(thing.ReferenceId, out var place);
                if (!IsWithin(p, Limit)) lost.Add(thing);
                else if (IsWithin(p, Inside) && LiesStill(thing.RigidBody)) { place = p; known = true; }
                if (known) places[thing.ReferenceId] = place;
            });
            _places = places;

            foreach (var thing in lost)
            {
                if (!places.TryGetValue(thing.ReferenceId, out var place)) place = LandingSite();
                Plugin.Log.LogWarning($"{thing.DisplayName} (#{thing.ReferenceId}) was thrown out of the world and is back at ({place.x:0}, {place.y:0}, {place.z:0}).");
                World.Teleport(thing, place);
            }
        }

        private static bool IsWithin(Vector3 p, float limit) => Math.Abs(p.x) <= limit && Math.Abs(p.y) <= limit && Math.Abs(p.z) <= limit;

        private static bool LiesStill(Rigidbody body) => body == null || body.isKinematic || body.IsSleeping() || body.velocity.sqrMagnitude < 1f;

        private static Vector3 LandingSite()
        {
            var zones = World.LandingZones();
            return SpawnPoint.GetSafePoint(zones.Count > 0 ? new Vector3(zones[0].X, 0f, zones[0].Z) : Vector3.zero);
        }
    }
}
