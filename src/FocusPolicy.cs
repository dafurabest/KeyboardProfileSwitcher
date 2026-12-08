using System;

namespace Shine60Switcher
{
    public sealed class ForegroundInfo
    {
        public bool IsKnown;
        public string ProcessName;
        public uint ProcessId;
        public string Error;
    }

    public enum FocusDecisionKind
    {
        UnknownForeground,
        Settling,
        AlreadySelected,
        KeyHeld,
        SwitchRequired
    }

    public sealed class FocusDecision
    {
        public FocusDecisionKind Kind;
        public int DesiredLayer;
        public bool IsTarget;
    }

    public sealed class FocusPolicy
    {
        private int pendingLayer;
        private DateTime pendingSince;
        private readonly ProfileRules rules;
        private readonly TimeSpan settleTime;

        public FocusPolicy(string targetProcess, TimeSpan settle) : this(ProfileRules.FromSingleRule(targetProcess), settle) { }

        public FocusPolicy(ProfileRules profiles, TimeSpan settle)
        {
            rules = profiles;
            settleTime = settle;
        }

        public static string Normalize(string process)
        {
            string result = (process ?? "").Trim();
            if (result.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                result = result.Substring(0, result.Length - 4).TrimEnd();
            if (result.IndexOfAny(new char[] { '/', '\\', ':', '"', '<', '>', '|', '?', '*', '\r', '\n', '\t', '\0' }) >= 0)
                throw new ArgumentException("対象には実行ファイル名だけを指定してください。");
            return result;
        }

        public int? DesiredLayer(ForegroundInfo foreground)
        {
            bool isRule;
            return FindProfile(foreground, out isRule);
        }

        private int? FindProfile(ForegroundInfo foreground, out bool isRule)
        {
            isRule = false;
            if (foreground == null || !foreground.IsKnown || String.IsNullOrWhiteSpace(foreground.ProcessName))
                return null;
            return rules.Find(Normalize(foreground.ProcessName), out isRule);
        }

        public FocusDecision Decide(ForegroundInfo foreground, DateTime now, int currentLayer, bool keyHeld)
        {
            bool isTarget;
            int? targetLayer = FindProfile(foreground, out isTarget);
            if (!targetLayer.HasValue)
            {
                // Do not switch during a transient/secure desktop transition.
                pendingLayer = 0;
                return new FocusDecision { Kind = FocusDecisionKind.UnknownForeground };
            }
            int desired = targetLayer.Value;
            if (desired != pendingLayer)
            {
                pendingLayer = desired;
                pendingSince = now;
            }
            FocusDecisionKind kind;
            if (desired == currentLayer)
                kind = FocusDecisionKind.AlreadySelected;
            else if (now - pendingSince < settleTime)
                kind = FocusDecisionKind.Settling;
            else if (keyHeld)
                kind = FocusDecisionKind.KeyHeld;
            else
                kind = FocusDecisionKind.SwitchRequired;
            return new FocusDecision { Kind = kind, DesiredLayer = desired, IsTarget = isTarget };
        }

        public int? Observe(ForegroundInfo foreground, DateTime now, int currentLayer, bool keyHeld)
        {
            FocusDecision decision = Decide(foreground, now, currentLayer, keyHeld);
            return decision.Kind == FocusDecisionKind.SwitchRequired ? (int?)decision.DesiredLayer : null;
        }

        public void Reset()
        {
            pendingLayer = 0;
        }
    }
}
