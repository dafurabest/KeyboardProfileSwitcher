using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;

namespace Shine60Switcher
{
    internal static class ProfileSettings
    {
        internal const string StarterExecutable = "DJMAX RESPECT V.exe";
        internal const string DataFolderName = "KeyboardProfileSwitcher";

        public static ProfileRules Load(string settingsPath, string previousSettingsPath)
        {
            string path = File.Exists(settingsPath) ? settingsPath : previousSettingsPath;
            if (!File.Exists(path))
                return ProfileRules.FromSingleRule(StarterExecutable);

            XmlDocument document = new XmlDocument { XmlResolver = null };
            XmlReaderSettings secureReader = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using (XmlReader reader = XmlReader.Create(path, secureReader))
                document.Load(reader);

            XmlElement root = document.DocumentElement;
            if (root == null || root.Name != "settings")
                throw new InvalidDataException("設定ファイルの形式を確認してください。");

            if (!root.HasAttribute("version"))
            {
                XmlNode oldGame = root.SelectSingleNode("gameProcess");
                if (oldGame != null)
                    return ProfileRules.FromSingleRule(oldGame.InnerText);
            }
            if (root.GetAttribute("version") != "2")
                throw new InvalidDataException("対応している設定ファイルの形式を確認してください。");

            int defaultProfile = ReadProfile(root.GetAttribute("defaultProfile"));
            List<ProfileRule> rules = new List<ProfileRule>();
            foreach (XmlElement entry in root.SelectNodes("rules/rule"))
                rules.Add(new ProfileRule(entry.GetAttribute("executable"), ReadProfile(entry.GetAttribute("profile"))));
            return new ProfileRules(defaultProfile, rules);
        }

        private static int ReadProfile(string value)
        {
            int number;
            if (!Int32.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number))
                throw new InvalidDataException("設定ファイルのプロファイル番号を読み取れません。");
            ProfileRules.ValidateProfile(number);
            return number;
        }

        public static void Save(string settingsPath, ProfileRules rules)
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(settingsPath));
            Directory.CreateDirectory(directory);
            string pending = Path.Combine(directory, "settings-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                XmlWriterSettings options = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) };
                using (XmlWriter writer = XmlWriter.Create(pending, options))
                {
                    writer.WriteStartElement("settings");
                    writer.WriteAttributeString("version", "2");
                    writer.WriteAttributeString("defaultProfile", rules.DefaultProfile.ToString(CultureInfo.InvariantCulture));
                    writer.WriteStartElement("rules");
                    foreach (ProfileRule rule in rules.Rules)
                    {
                        writer.WriteStartElement("rule");
                        writer.WriteAttributeString("executable", rule.Executable);
                        writer.WriteAttributeString("profile", rule.Profile.ToString(CultureInfo.InvariantCulture));
                        writer.WriteEndElement();
                    }
                    writer.WriteEndElement();
                    writer.WriteEndElement();
                }

                if (File.Exists(settingsPath))
                    File.Replace(pending, settingsPath, null);
                else
                    File.Move(pending, settingsPath);
            }
            finally
            {
                if (File.Exists(pending))
                    File.Delete(pending);
            }
        }
    }
}
