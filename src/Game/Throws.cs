using System.Collections.Generic;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Entities;
using UnityEngine;
using Verboten.Core;

namespace Verboten.Game
{
    public static class Throws
    {
        private const float WatchFor = 10f;

        private sealed class Watched
        {
            public DynamicThing Thing;
            public ulong Thrower;
            public Vector3 From;
            public float Until;
        }

        private static readonly List<Watched> Items = new List<Watched>();

        public static void Thrown(long itemId, ulong thrower, Human throwerBody)
        {
            if (itemId == 0 || thrower == 0 || throwerBody == null || Plugin.Store.Index.Count == 0) return;
            var thing = Thing.Find<DynamicThing>(itemId);
            if (thing == null || thing is Entity) return;
            Items.RemoveAll(w => w.Thing == thing);
            Items.Add(new Watched
            {
                Thing = thing,
                Thrower = thrower,
                From = throwerBody.Position + Vector3.up * 0.5f,
                Until = Time.unscaledTime + WatchFor,
            });
        }

        public static void Tick()
        {
            if (Items.Count == 0) return;
            float now = Time.unscaledTime;
            var index = Plugin.Store.Index;
            for (int i = Items.Count - 1; i >= 0; i--)
            {
                var w = Items[i];
                if (w.Thing == null || w.Thing.BeingDestroyed || now > w.Until)
                {
                    Items.RemoveAt(i);
                    continue;
                }
                if (w.Thing.ParentSlot != null) continue;
                var p = w.Thing.Position;
                ulong rights = Pins.IsLocked(w.Thrower) ? 0 : w.Thrower;
                var claim = index.FirstBlockingNear(p.x, p.z, 0f, rights, Permission.Containers);
                if (claim == null) continue;
                Items.RemoveAt(i);
                World.Teleport(w.Thing, w.From);
                Notify.Chat(w.Thrower, L.Denied("drop", claim));
                Plugin.Log.LogInfo($"Put back {Claim.CleanName(w.Thing.DisplayName) ?? "an item"} that {World.NameOf(w.Thrower)} ({w.Thrower}) threw into {claim.DisplayName}.");
            }
        }

        public static void Reset() => Items.Clear();
    }
}
