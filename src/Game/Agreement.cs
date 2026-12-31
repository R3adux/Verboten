using System;
using System.Collections.Generic;
using Assets.Scripts.Objects;
using Verboten.Core;

namespace Verboten.Game
{
    public static class Agreement
    {
        private static readonly List<WaitingAnchor> Waiting = new List<WaitingAnchor>();
        private static readonly HashSet<(ulong Owner, ulong Player)> Asked = new HashSet<(ulong, ulong)>();

        public static void Load(IEnumerable<WaitingAnchor> saved)
        {
            Reset();
            foreach (var w in saved)
                if (w != null) Waiting.Add(w);
        }

        public static List<WaitingAnchor> CopyForSave() =>
            Waiting.ConvertAll(w => new WaitingAnchor { AnchorId = w.AnchorId, Player = w.Player });

        public static void Reset()
        {
            Waiting.Clear();
            Asked.Clear();
        }

        public static void Wait(Structure anchor, ulong player)
        {
            var entry = new WaitingAnchor { AnchorId = anchor.ReferenceId, Player = player };
            Waiting.Add(entry);
            Ask(entry, anchor.OwnerClientId);
        }

        public static void Joined(ulong player)
        {
            Asked.RemoveWhere(pair => pair.Player == player);
            foreach (var entry in Waiting)
                if (entry.Player == player && AnchorOf(entry) is Structure anchor) Ask(entry, anchor.OwnerClientId);
        }

        public static bool AskAgain(ulong player)
        {
            foreach (var entry in Waiting)
                if (entry.Player == player && AnchorOf(entry) is Structure anchor && Commands.AskFor(player, anchor.OwnerClientId, entry.AnchorId)) return true;
            return false;
        }

        private static void Ask(WaitingAnchor entry, ulong owner)
        {
            ulong player = entry.Player;
            if (Asked.Contains((owner, player)) || !Upkeep.IsGreeted(player) || !Notify.IsHere(player) || Pins.IsLocked(player)) return;
            if (Commands.AskFor(player, owner, entry.AnchorId)) Asked.Add((owner, player));
        }

        private static Structure AnchorOf(WaitingAnchor entry) =>
            Thing.Find(entry.AnchorId) is Structure s && Anchor.IsAnchor(s) && !s.BeingDestroyed && World.IsActivePlayer(s.OwnerClientId) ? s : null;

        public static void Review()
        {
            if (Waiting.Count == 0) return;
            World.WithSnapshot(() =>
            {
                foreach (var entry in Waiting.ToArray())
                {
                    var anchor = AnchorOf(entry);
                    if (anchor == null || Plugin.Store.Index.At(anchor.Position.x, anchor.Position.z) != null) Waiting.Remove(entry);
                    else TryClaim(entry, anchor);
                }
            });
        }

        private static ClaimActions.Result TryClaim(WaitingAnchor entry, Structure anchor, ulong agreed = 0)
        {
            ulong owner = anchor.OwnerClientId;
            string name = World.NameOf(owner);
            var result = ClaimActions.CreateFromAnchor(owner, name, anchor.Position, entry.AnchorId, agreed);
            if (result.Success)
            {
                Waiting.Remove(entry);
                Anchor.Announce(owner, name, result);
            }
            else if (result.Ask != 0)
            {
                entry.Player = result.Ask;
                Ask(entry, owner);
            }
            return result;
        }

        public static bool Accept(ulong player, long anchorId, out Claim claim)
        {
            claim = null;
            var entry = Waiting.Find(w => w.AnchorId == anchorId);
            var anchor = entry != null ? AnchorOf(entry) : null;
            if (anchor == null) return false;
            var result = TryClaim(entry, anchor, player);
            claim = result.Claim;
            if (!result.Success && result.Ask == 0) Notify.PopupOrLater(anchor.OwnerClientId, Texts.Refused(result.Message, result.Hint));
            return result.Success;
        }
    }
}
