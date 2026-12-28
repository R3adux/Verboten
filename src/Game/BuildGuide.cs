using System.Collections.Generic;
using UnityEngine;

namespace Verboten.Game
{
    public static class BuildGuide
    {
        private const float HintEvery = 60f;
        private static readonly Dictionary<ulong, float> LastHint = new Dictionary<ulong, float>();

        public static void OnBuilt(ulong builder, Vector3 p)
        {
            var index = Plugin.Store.Index;
            if (index.OwnedBy(builder).Count > 0) return;
            if (Identity.IsServerAdmin(builder) && index.OwnedBy(Core.Claim.ServerOwner).Count > 0) return;
            if (index.At(p.x, p.z) != null) return;

            float now = Time.unscaledTime;
            if (LastHint.TryGetValue(builder, out float last) && now - last < HintEvery) return;
            string problem = ClaimActions.QuickProblem(builder, p);
            if (problem == null) return;
            LastHint[builder] = now;
            Notify.Chat(builder, L.T("guide.hint", ("problem", problem)));
            BorderDisplay.ShowNear(builder);
        }

        public static void Reset() => LastHint.Clear();
    }
}
