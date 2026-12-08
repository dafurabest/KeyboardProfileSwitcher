using System;
using System.Collections.Generic;

namespace Shine60Switcher
{
    public sealed class ProfileRule
    {
        internal string ProcessName { get; private set; }
        public string Executable { get { return ProcessName + ".exe"; } }
        public int Profile { get; private set; }

        public ProfileRule(string executable, int profile)
        {
            ProcessName = FocusPolicy.Normalize(executable);
            if (ProcessName.Length == 0 || ProcessName == "." || ProcessName == "..")
                throw new ArgumentException("ルールに実行ファイル名を入力してください。");
            ProfileRules.ValidateProfile(profile);
            Profile = profile;
        }
    }

    public sealed class ProfileRules
    {
        public const int ProfileCount = 4;
        private readonly Dictionary<string, int> byProcess = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public int DefaultProfile { get; private set; }
        public IList<ProfileRule> Rules { get; private set; }

        public ProfileRules(int defaultProfile, IEnumerable<ProfileRule> rules)
        {
            ValidateProfile(defaultProfile);
            DefaultProfile = defaultProfile;
            List<ProfileRule> entries = new List<ProfileRule>(rules);
            foreach (ProfileRule rule in entries)
            {
                if (byProcess.ContainsKey(rule.ProcessName))
                    throw new ArgumentException(rule.Executable + " が複数のルールに登録されています。");
                byProcess.Add(rule.ProcessName, rule.Profile);
            }
            Rules = entries.AsReadOnly();
        }

        internal static void ValidateProfile(int number)
        {
            if (number < 1 || number > ProfileCount)
                throw new ArgumentOutOfRangeException("profile", "プロファイル番号は1〜4から選んでください。");
        }

        internal static ProfileRules FromSingleRule(string executable)
        {
            return new ProfileRules(1, new[] { new ProfileRule(executable, 2) });
        }

        internal int Find(string normalizedProcess, out bool matched)
        {
            int profile;
            matched = byProcess.TryGetValue(normalizedProcess, out profile);
            return matched ? profile : DefaultProfile;
        }
    }
}
