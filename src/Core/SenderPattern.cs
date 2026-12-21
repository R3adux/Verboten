using System.Collections.Generic;

namespace Verboten.Core
{
    public struct IlOp
    {
        public string OpCode;
        public string CallTarget;
        public int Local;

        public bool IsCall => OpCode == "call" || OpCode == "callvirt";
        public bool IsLdloc => OpCode != null && OpCode.StartsWith("ldloc") && !OpCode.StartsWith("ldloca");

        public override string ToString() => CallTarget != null ? $"{OpCode} {CallTarget}" : Local >= 0 ? $"{OpCode} V_{Local}" : OpCode;
    }

    public static class SenderPattern
    {
        public const string HandleTraffic = "NetworkManager.HandleGeneralTraffic";
        public const string PlayerConnected = "NetworkManager.PlayerConnected";
        public const string PlayerDisconnected = "NetworkManager.PlayerDisconnected";

        public sealed class Result
        {
            public int SenderLocal = -1;
            public int SenderLoadIndex = -1;
            public readonly List<int> HandleCalls = new List<int>();
            public string Error;
            public bool Ok => Error == null;
        }

        public static Result Find(IReadOnlyList<IlOp> ops)
        {
            var r = new Result();
            var candidates = new List<int>();

            for (int i = 0; i < ops.Count; i++)
            {
                var op = ops[i];
                if (!op.IsCall) continue;
                if (op.CallTarget == HandleTraffic) r.HandleCalls.Add(i);
                else if (op.CallTarget == PlayerDisconnected && i >= 1 && ops[i - 1].IsLdloc) candidates.Add(i - 1);
                else if (op.CallTarget == PlayerConnected && i >= 2 && ops[i - 2].IsLdloc && ops[i - 1].OpCode.StartsWith("ldc.i4"))
                    candidates.Add(i - 2);
            }

            if (r.HandleCalls.Count == 0) { r.Error = "no call to HandleGeneralTraffic found"; return r; }
            if (candidates.Count < 2) { r.Error = $"sender variable not found (only {candidates.Count} use(s))"; return r; }

            int local = ops[candidates[0]].Local;
            foreach (int c in candidates)
                if (ops[c].Local != local) { r.Error = "the game uses different variables for the sender"; return r; }

            r.SenderLocal = local;
            r.SenderLoadIndex = candidates[0];
            return r;
        }

        public static int LocalIndexOf(string opCode, object operandIndex)
        {
            switch (opCode)
            {
                case "ldloc.0": return 0;
                case "ldloc.1": return 1;
                case "ldloc.2": return 2;
                case "ldloc.3": return 3;
                case "ldloc.s":
                case "ldloc":
                    return operandIndex is int i ? i : -1;
                default: return -1;
            }
        }
    }
}
