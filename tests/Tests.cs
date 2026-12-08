using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Shine60Switcher;

internal static class Tests
{
    private static int passed;

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }

    private static void Check(string name, Action action)
    {
        action();
        passed++;
        Console.WriteLine("PASS " + name);
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }

    private static int Main()
    {
        try
        {
            Check("Multiple executable rules and a configurable default select saved profiles", delegate
            {
                var rules = new ProfileRules(4, new[] {
                    new ProfileRule("DJMAX RESPECT V.exe", 2), new ProfileRule(" editor.EXE ", 3), new ProfileRule("Player", 4)
                });
                var policy = new FocusPolicy(rules, TimeSpan.Zero);
                DateTime now = DateTime.UtcNow;
                Assert(policy.DesiredLayer(new ForegroundInfo { IsKnown = true, ProcessName = "djmax respect v" }) == 2, "First rule");
                Assert(policy.DesiredLayer(new ForegroundInfo { IsKnown = true, ProcessName = "Editor.exe" }) == 3, "Second rule");
                var match = policy.Decide(new ForegroundInfo { IsKnown = true, ProcessName = "Player" }, now, 2, false);
                var missing = policy.Decide(new ForegroundInfo { IsKnown = true, ProcessName = "Editor Helper" }, now, 2, false);
                Assert(match.IsTarget && match.DesiredLayer == 4 && !missing.IsTarget && missing.DesiredLayer == 4, "Matched default and unmatched fallback");
                Assert(!policy.DesiredLayer(new ForegroundInfo { IsKnown = false, ProcessName = "Editor" }).HasValue, "Unknown does not change profiles");
            });
            Check("Invalid and duplicate executable rules are rejected", delegate
            {
                Throws<ArgumentException>(() => new ProfileRule("C:\\Windows\\Example.exe", 2));
                Throws<ArgumentException>(() => new ProfileRule(".exe", 2));
                Throws<ArgumentOutOfRangeException>(() => new ProfileRule("app.exe", 5));
                Throws<ArgumentException>(() => new ProfileRules(1, new[] { new ProfileRule(" Notepad.exe ", 2), new ProfileRule("NOTEPAD", 3) }));
                Throws<ArgumentOutOfRangeException>(() => new ProfileRules(0, new ProfileRule[0]));
            });
            Check("Rule XML saves several mappings, replaces them and permits a default-only preset", delegate
            {
                WithSettingsPaths((path, old) =>
                {
                    ProfileSettings.Save(path, new ProfileRules(3, new[] { new ProfileRule("ゲーム.exe", 2), new ProfileRule("Editor", 4) }));
                    ProfileRules loaded = ProfileSettings.Load(path, old);
                    Assert(loaded.DefaultProfile == 3 && loaded.Rules.Count == 2, "Two rules and the default round trip");
                    Assert(loaded.Rules[0].Executable == "ゲーム.exe" && loaded.Rules[1].Profile == 4, "UTF-8 executable names and profile numbers");
                    ProfileSettings.Save(path, new ProfileRules(1, new ProfileRule[0]));
                    loaded = ProfileSettings.Load(path, old);
                    Assert(loaded.DefaultProfile == 1 && loaded.Rules.Count == 0, "Deleting every rule persists");
                    Assert(Directory.GetFiles(Path.GetDirectoryName(path), "*.tmp").Length == 0, "Temporary file cleaned up");
                });
            });
            Check("Existing Shine60 settings supply the first rule and the new file takes precedence", delegate
            {
                WithSettingsPaths((path, old) =>
                {
                    ProfileRules starter = ProfileSettings.Load(path, old);
                    Assert(starter.DefaultProfile == 1 && starter.Rules.Single().Executable == "DJMAX RESPECT V.exe", "Default for a new user");
                    const string previous = "<settings><gameProcess>Game Alternate.exe</gameProcess></settings>";
                    File.WriteAllText(old, previous);
                    ProfileRules migrated = ProfileSettings.Load(path, old);
                    Assert(migrated.DefaultProfile == 1 && migrated.Rules.Single().Executable == "Game Alternate.exe" && migrated.Rules[0].Profile == 2, "Legacy mapping imported");
                    ProfileSettings.Save(path, new ProfileRules(4, new[] { new ProfileRule("NewGame", 3) }));
                    Assert(ProfileSettings.Load(path, old).Rules.Single().Executable == "NewGame.exe", "Current settings win");
                    Assert(File.ReadAllText(old) == previous, "Previous settings file is intact");
                });
            });
            Check("Invalid or unknown on-disk settings do not silently change the requested profile", delegate
            {
                WithSettingsPaths((path, old) =>
                {
                    File.WriteAllText(path, "<settings version='2' defaultProfile='8'><rules /></settings>");
                    Throws<ArgumentOutOfRangeException>(() => ProfileSettings.Load(path, old));
                    File.WriteAllText(path, "<settings version='3' defaultProfile='1' />");
                    Throws<InvalidDataException>(() => ProfileSettings.Load(path, old));
                });
            });
            Check("Foreground focus, not game-running status, chooses the profile", delegate
            {
                FocusPolicy policy = new FocusPolicy("DJMAX.exe", TimeSpan.FromMilliseconds(100));
                DateTime now = new DateTime(2026, 10, 14, 0, 0, 0, DateTimeKind.Utc);
                ForegroundInfo game = new ForegroundInfo { IsKnown = true, ProcessName = "djmax" };
                ForegroundInfo chat = new ForegroundInfo { IsKnown = true, ProcessName = "Discord" };
                Assert(!policy.Observe(game, now, 1, false).HasValue, "Must settle first");
                Assert(policy.Observe(game, now.AddMilliseconds(100), 1, false) == 2, "Game layer");
                Assert(!policy.Observe(chat, now.AddMilliseconds(200), 2, false).HasValue, "Settle chat");
                Assert(policy.Observe(chat, now.AddMilliseconds(300), 2, false) == 1, "Normal layer while game may still run");
            });
            Check("Held keys defer switching and unchanged focus sends no repeated switch", delegate
            {
                FocusPolicy policy = new FocusPolicy("DJMAX", TimeSpan.Zero);
                DateTime now = DateTime.UtcNow;
                ForegroundInfo game = new ForegroundInfo { IsKnown = true, ProcessName = "DJMAX.exe" };
                Assert(!policy.Observe(game, now, 1, true).HasValue, "Held key");
                Assert(policy.Observe(game, now, 1, false) == 2, "Release");
                Assert(!policy.Observe(game, now, 2, false).HasValue, "No redundant command");
            });
            Check("Unknown foreground cancels pending switch and restarts the settling period", delegate
            {
                FocusPolicy policy = new FocusPolicy("DJMAX", TimeSpan.FromMilliseconds(100));
                DateTime now = DateTime.UtcNow;
                ForegroundInfo game = new ForegroundInfo { IsKnown = true, ProcessName = "DJMAX" };
                policy.Observe(game, now, 1, false);
                Assert(!policy.Observe(null, now.AddSeconds(1), 1, false).HasValue, "Unknown");
                Assert(!policy.Observe(game, now.AddSeconds(2), 1, false).HasValue, "Fresh settle");
            });
            Check("A short focus excursion does not change the profile", delegate
            {
                FocusPolicy policy = new FocusPolicy("DJMAX", TimeSpan.FromMilliseconds(100));
                DateTime now = DateTime.UtcNow;
                ForegroundInfo game = new ForegroundInfo { IsKnown = true, ProcessName = "DJMAX" };
                ForegroundInfo chat = new ForegroundInfo { IsKnown = true, ProcessName = "Discord" };
                policy.Observe(chat, now, 2, false);
                Assert(!policy.Observe(game, now.AddMilliseconds(50), 2, false).HasValue, "No excursion switch");
            });
            Check("Real DJMAX executable name with spaces matches exactly and reports its decision", delegate
            {
                FocusPolicy policy = new FocusPolicy(" DJMAX RESPECT V.exe ", TimeSpan.FromMilliseconds(100));
                DateTime now = DateTime.UtcNow;
                ForegroundInfo game = new ForegroundInfo { IsKnown = true, ProcessName = "djmax respect v" };
                Assert(policy.Decide(game, now, 1, false).Kind == FocusDecisionKind.Settling, "Settling reason");
                FocusDecision decision = policy.Decide(game, now.AddMilliseconds(100), 1, false);
                Assert(decision.IsTarget && decision.Kind == FocusDecisionKind.SwitchRequired && decision.DesiredLayer == 2, "Exact match");
                Assert(policy.Decide(game, now.AddMilliseconds(200), 2, false).Kind == FocusDecisionKind.AlreadySelected, "No-write reason");
                game.ProcessName = "DJMAX RESPECT V Launcher";
                decision = policy.Decide(game, now.AddMilliseconds(300), 2, false);
                Assert(!decision.IsTarget && decision.DesiredLayer == 1, "No partial match");
                game.ProcessName = "";
                Assert(policy.Decide(game, now, 2, false).Kind == FocusDecisionKind.UnknownForeground, "Empty name is unknown");
            });
            Check("Failed foreground name lookup exposes the error and retries the same PID", delegate
            {
                int attempts = 0;
                uint pid = 123;
                NativeForeground reader = new NativeForeground(() => pid, delegate(uint id)
                {
                    attempts++;
                    if (attempts == 1)
                        throw new UnauthorizedAccessException("simulated access denial");
                    return id == 123 ? "DJMAX RESPECT V" : "Discord";
                });
                ForegroundInfo unknown = reader.Read();
                Assert(!unknown.IsKnown && unknown.ProcessId == 123 && unknown.Error.Contains("UnauthorizedAccessException"), "Permission error retained");
                Assert(reader.Read().ProcessName == "DJMAX RESPECT V" && attempts == 2, "Failed lookup not cached");
                Assert(reader.Read().IsKnown && attempts == 2, "Successful lookup cached");
                pid = 124;
                Assert(reader.Read().ProcessName == "Discord" && attempts == 3, "Focus change refreshes name");
                pid = 0;
                Assert(!reader.Read().IsKnown && attempts == 3, "No foreground invalidates cache");
                pid = 124;
                Assert(reader.Read().IsKnown && attempts == 4, "Resume after unknown refreshes name");
            });
            Check("Foreground API failures are visible instead of silently stopping every timer tick", delegate
            {
                NativeForeground reader = new NativeForeground(delegate { throw new InvalidOperationException("simulated API failure"); }, id => "unused");
                ForegroundInfo unknown = reader.Read();
                Assert(!unknown.IsKnown && unknown.Error.Contains("simulated API failure"), "API failure surfaced");
                FocusDecision decision = new FocusPolicy("DJMAX RESPECT V", TimeSpan.Zero).Decide(unknown, DateTime.UtcNow, 2, false);
                Assert(decision.Kind == FocusDecisionKind.UnknownForeground, "Preserve layer after failed lookup");
            });
            Check("IME modes, gamepad states and reserved codes cannot block keyboard profile changes", delegate
            {
                int queried = 0;
                KeyboardHoldState keys = KeyboardHoldState.Read(delegate(int key)
                {
                    queried++;
                    return KeyboardHoldState.IsKeyboardKey(key) ? (short)0 : unchecked((short)0x8000);
                });
                Assert(!keys.AnyHeld && queried > 100, "Only keyboard key states queried");
                foreach (int excluded in new int[] { 0x15, 0x16, 0x1a, 0x3a, 0x88, 0xc3, 0xda, 0xe5, 0xe7, 0xfe })
                    Assert(!KeyboardHoldState.IsKeyboardKey(excluded), "Excluded mode/gamepad/reserved code " + excluded);
            });
            Check("DJMAX keys, mapped modifiers and punctuation still defer switching until release", delegate
            {
                foreach (int held in new int[] { 0x46, 0x4a, 0xa0, 0xa1, 0xa4, 0xa5, 0xdc, 0xdd })
                {
                    KeyboardHoldState keys = KeyboardHoldState.Read(key => key == held ? unchecked((short)0x8000) : (short)0);
                    Assert(keys.AnyHeld, "Physical key should defer: " + held);
                }
                KeyboardHoldState letters = KeyboardHoldState.Read(key => key == 0x46 || key == 0x4a ? unchecked((short)0x8000) : (short)0);
                Assert(letters.Summary == "キーボードのキー", "No character identities retained");
                KeyboardHoldState released = KeyboardHoldState.Read(key => (short)1);
                Assert(!released.AnyHeld, "Recently pressed/toggle low bit is ignored");
            });
            Check("Legacy Shine60 feature reports match the report ID, opcodes and Bit7 checksum", delegate
            {
                AssertReport(ProfileReports.ReadRequest(ProfileReports.Identity), 0x8f, 0, 0x70);
                AssertReport(ProfileReports.ReadRequest(ProfileReports.ReadLayer), 0x84, 0, 0x7b);
                AssertReport(ProfileReports.SwitchRequest(1), 0x04, 0, 0xfb);
                AssertReport(ProfileReports.SwitchRequest(2), 0x04, 1, 0xfa);
                AssertReport(ProfileReports.SwitchRequest(4), 0x04, 3, 0xf8);
                Throws<ArgumentOutOfRangeException>(() => ProfileReports.SwitchRequest(0));
                Throws<ArgumentOutOfRangeException>(() => ProfileReports.SwitchRequest(5));
                Throws<ArgumentOutOfRangeException>(() => ProfileReports.ReadRequest(ProfileReports.SelectLayer));
            });
            Check("HID structures match the Windows layout from the SDK", delegate
            {
                var native = typeof(WindowsHid).GetNestedType("Native", BindingFlags.NonPublic);
                var caps = native.GetNestedType("Capabilities", BindingFlags.NonPublic);
                var device = native.GetNestedType("DeviceInterface", BindingFlags.NonPublic);
                var attrs = native.GetNestedType("Attributes", BindingFlags.NonPublic);
                Assert(Marshal.SizeOf(caps) == 64 && Marshal.OffsetOf(caps, "FeatureReportLength").ToInt32() == 8, "HIDP_CAPS");
                Assert(Marshal.SizeOf(device) == (IntPtr.Size == 8 ? 32 : 28), "SP_DEVICE_INTERFACE_DATA");
                Assert(Marshal.SizeOf(attrs) == 12, "HIDD_ATTRIBUTES");
            });
            Check("Only the two official Shine60 USB identity pairs are eligible", delegate
            {
                Assert(new DeviceInfo("usb", 2836, 0x3151, 0x5029).IsSupported, "User's board");
                Assert(new DeviceInfo("usb", 2832, 0x3151, 0x5030).IsSupported, "Second wired model");
                Assert(!new DeviceInfo("usb", 2832, 0x3151, 0x5029).IsSupported, "Shared PID with a different model");
                Assert(!new DeviceInfo("usb", 2836, 0x3151, 0x4001).IsSupported, "Unrelated receiver");
                Assert(WindowsHid.IsShine60Path(@"\\?\HID#VID_3151&PID_5029&MI_01"), "Case-insensitive HID path");
                Assert(!WindowsHid.IsShine60Path(@"\\?\HID#VID_3151&PID_4001"), "Skip receiver path");
            });
            Check("USB discovery reads the identity and deduplicates an interface", delegate
            {
                var keyboard = new MockKeyboard();
                var other = new MockKeyboard { Id = 99 };
                var unrelated = new MockKeyboard { ProductId = 0x4001 };
                var devices = new Dictionary<string, MockKeyboard>(StringComparer.OrdinalIgnoreCase)
                {
                    { "wired", keyboard }, { "other", other }, { "receiver", unrelated }
                };
                var client = new HidProfileClient(
                    () => new List<string> { "wired", "WIRED", "other", "receiver", "ordinary keyboard" },
                    path => devices.ContainsKey(path) ? devices[path] : null, NoDelay);
                var found = client.Discover();
                Assert(found.Count == 1 && found[0].Id == 2836, "Matching model discovered");
                Assert(keyboard.Commands.SequenceEqual(new byte[] { 0x8f }), "Single read-only identity query");
                Assert(other.Commands.SequenceEqual(new byte[] { 0x8f }) && unrelated.Commands.Count == 0, "Skip writes to unrelated boards");
            });
            Check("Initial attachment and selecting the active layer use read requests only", delegate
            {
                var keyboard = new MockKeyboard { Layer = 2 };
                HidProfileClient client = ConnectTo(keyboard);
                var device = client.Discover().Single();
                Assert(client.ReadLayer(device) == 2, "Read current layer");
                Assert(client.SwitchLayer(device, 2) == 2 && keyboard.SelectionCount == 0, "Do not rewrite active profile");
            });
            Check("Both layer buttons verify the selected layer and restore normal", delegate
            {
                var keyboard = new MockKeyboard();
                HidProfileClient client = ConnectTo(keyboard);
                DeviceInfo device = TestDevice();
                Assert(client.SwitchLayer(device, 2) == 2 && keyboard.Layer == 2, "DJMAX profile");
                Assert(client.SwitchLayer(device, 1) == 1 && keyboard.Layer == 1, "Normal profile");
                Assert(keyboard.SelectionCount == 2 && keyboard.Commands.Last() == 0x84, "Two writes, each read back");
            });
            Check("A replacement device with a shared VID/PID receives no profile selection", delegate
            {
                var keyboard = new MockKeyboard { Id = 7 };
                HidProfileClient client = ConnectTo(keyboard);
                Throws<IOException>(() => client.SwitchLayer(TestDevice(), 2));
                Assert(keyboard.Commands.SequenceEqual(new byte[] { 0x8f }) && keyboard.Disposals == 1, "Identity mismatch closes handle");
            });
            Check("An unrelated reply or short payload never validates a write", delegate
            {
                var keyboard = new MockKeyboard { StaleReplies = 1 };
                Assert(ConnectTo(keyboard).ReadLayer(TestDevice()) == 1, "Stale reply recovered");
                Assert(keyboard.Commands.SequenceEqual(new byte[] { 0x8f, 0x8f, 0x84 }), "Identity query retried");
                keyboard = new MockKeyboard { ShortReplies = 3 };
                Throws<IOException>(() => ConnectTo(keyboard).SwitchLayer(TestDevice(), 2));
                Assert(keyboard.SelectionCount == 0, "Short replies rejected");
            });
            Check("A layer value outside the physical four profiles fails closed", delegate
            {
                var keyboard = new MockKeyboard { Layer = 75 };
                Throws<IOException>(() => ConnectTo(keyboard).SwitchLayer(TestDevice(), 2));
                Assert(keyboard.SelectionCount == 0, "Invalid layer rejected");
            });
            Check("Transient receiving errors retry safely", delegate
            {
                var keyboard = new MockKeyboard { ReadFailures = 1 };
                Assert(ConnectTo(keyboard).ReadLayer(TestDevice()) == 1, "Recovered");
                Assert(keyboard.Commands.Count == 3 && keyboard.SelectionCount == 0, "One extra query");
                keyboard = new MockKeyboard { ReadFailures = 10 };
                Throws<IOException>(() => ConnectTo(keyboard).ReadLayer(TestDevice()));
                Assert(keyboard.Commands.Count == 2, "Repeated USB error does not keep probing");
            });
            Check("A write that took effect before USB reported an error is not repeated", delegate
            {
                var keyboard = new MockKeyboard();
                keyboard.OnSelect = layer =>
                {
                    keyboard.Layer = layer;
                    throw new HidCommunicationException("mock USB write", 1117);
                };
                Assert(ConnectTo(keyboard).SwitchLayer(TestDevice(), 2) == 2, "Actual target observed");
                Assert(keyboard.SelectionCount == 1 && keyboard.Commands.Count(command => command == 0x8f) == 2, "Fresh identity/profile after error");
            });
            Check("A transient failed selection is retried once after confirming the original layer", delegate
            {
                var keyboard = new MockKeyboard();
                keyboard.OnSelect = layer =>
                {
                    if (keyboard.SelectionCount == 1)
                        throw new HidCommunicationException("mock USB write", 31);
                    keyboard.Layer = layer;
                };
                Assert(ConnectTo(keyboard).SwitchLayer(TestDevice(), 2) == 2, "Recovered");
                Assert(keyboard.SelectionCount == 2, "Exactly one retry");
            });
            Check("A competing change during recovery is left intact", delegate
            {
                var keyboard = new MockKeyboard();
                keyboard.OnSelect = layer =>
                {
                    keyboard.Layer = 3;
                    throw new HidCommunicationException("mock USB write", 31);
                };
                Throws<IOException>(() => ConnectTo(keyboard).SwitchLayer(TestDevice(), 2));
                Assert(keyboard.SelectionCount == 1 && keyboard.Layer == 3, "No overwrite after competing change");
            });
            Check("Read-back mismatch never reports success or repeats a successful USB write", delegate
            {
                var keyboard = new MockKeyboard { OnSelect = layer => { } };
                Throws<IOException>(() => ConnectTo(keyboard).SwitchLayer(TestDevice(), 2));
                Assert(keyboard.SelectionCount == 1, "No repeat of an accepted request");
                Assert(keyboard.Commands.Count(command => command == 0x84) == 4, "Bounded read-back");
            });
            Check("A disconnected device never redirects a write to a different USB path", delegate
            {
                var keyboard = new MockKeyboard();
                var client = new HidProfileClient(() => new List<string> { "another-path" },
                    path => path == "another-path" ? keyboard : null, NoDelay);
                Throws<IOException>(() => client.SwitchLayer(TestDevice(), 2));
                Assert(keyboard.Commands.Count == 0, "No transfer to another interface");
            });
            Check("A pending focus change can interrupt the request just before selection", delegate
            {
                using (var cancellation = new CancellationTokenSource())
                {
                    var keyboard = new MockKeyboard();
                    HidProfileClient client = ConnectTo(keyboard);
                    Throws<OperationCanceledException>(() =>
                        client.SwitchLayer(TestDevice(), 2, new CancellationToken(true)));
                    Assert(keyboard.Commands.Count == 0, "Already cancelled");
                    keyboard.OnRead = command =>
                    {
                        if (command == 0x84)
                            cancellation.Cancel();
                    };
                    Throws<OperationCanceledException>(() => client.SwitchLayer(TestDevice(), 2, cancellation.Token));
                    Assert(keyboard.SelectionCount == 0, "Cancellation before write");
                }
            });
            Check("After cancellation during a selection the next request reads the actual layer", delegate
            {
                using (var cancellation = new CancellationTokenSource())
                {
                    var keyboard = new MockKeyboard();
                    keyboard.OnSelect = layer =>
                    {
                        keyboard.Layer = layer;
                        cancellation.Cancel();
                    };
                    HidProfileClient client = ConnectTo(keyboard);
                    Throws<OperationCanceledException>(() => client.SwitchLayer(TestDevice(), 2, cancellation.Token));
                    Assert(keyboard.Layer == 2, "Cancelled after a device-side change");
                    Assert(client.SwitchLayer(TestDevice(), 1) == 1 && keyboard.SelectionCount == 2, "Normal layer restored");
                }
            });
            Check("The focus policy and USB client switch to DJMAX and back", delegate
            {
                var keyboard = new MockKeyboard();
                var client = ConnectTo(keyboard);
                var device = client.Discover().Single();
                var policy = new FocusPolicy("DJMAX RESPECT V.exe", TimeSpan.Zero);
                var game = new ForegroundInfo { IsKnown = true, ProcessName = "DJMAX RESPECT V" };
                var desktop = new ForegroundInfo { IsKnown = true, ProcessName = "notepad" };
                int current = client.ReadLayer(device);
                Assert(!policy.Observe(game, DateTime.UtcNow, current, true).HasValue, "Wait for key release");
                current = client.SwitchLayer(device, policy.Observe(game, DateTime.UtcNow, current, false).Value);
                Assert(current == 2, "Auto-select game profile");
                Assert(!policy.Observe(game, DateTime.UtcNow, current, false).HasValue, "No repeat with unchanged focus");
                current = client.SwitchLayer(device, policy.Observe(desktop, DateTime.UtcNow, current, false).Value);
                Assert(current == 1 && keyboard.SelectionCount == 2, "Normal profile restored exactly once");
            });
            Console.WriteLine(passed + " checks passed.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static void WithSettingsPaths(Action<string, string> check)
    {
        string directory = Path.Combine(Path.GetTempPath(), "KeyboardProfileSwitcher-Test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try { check(Path.Combine(directory, "settings.xml"), Path.Combine(directory, "old.xml")); }
        finally { Directory.Delete(directory, true); }
    }

    private static DeviceInfo TestDevice()
    {
        return new DeviceInfo("wired", 2836, 0x3151, 0x5029);
    }

    private static void NoDelay(int milliseconds, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
    }

    private static HidProfileClient ConnectTo(MockKeyboard keyboard)
    {
        return new HidProfileClient(() => new List<string> { "wired" }, path => keyboard, NoDelay);
    }

    private static void AssertReport(byte[] report, byte opcode, byte value, byte checksum)
    {
        byte[] expected = new byte[65];
        expected[1] = opcode;
        expected[2] = value;
        expected[8] = checksum;
        Assert(report.SequenceEqual(expected), "Unexpected report for opcode " + opcode.ToString("X2"));
    }

    private sealed class MockKeyboard : IHidFeatureChannel
    {
        private byte lastCommand;
        public uint VendorId { get { return 0x3151; } }
        public uint ProductId { get; set; }
        public uint Id = 2836;
        public int Layer = 1;
        public int SelectionCount;
        public int Disposals;
        public int StaleReplies;
        public int ShortReplies;
        public int ReadFailures;
        public Action<int> OnSelect;
        public Action<byte> OnRead;
        public readonly List<byte> Commands = new List<byte>();

        public MockKeyboard()
        {
            ProductId = 0x5029;
        }

        public void Send(byte[] report)
        {
            Assert(report.Length == 65 && report[0] == 0, "Malformed Windows HID report");
            Assert(report.Skip(1).Take(8).Sum(value => (int)value) == 0xFF, "Bit7 checksum");
            lastCommand = report[1];
            Commands.Add(lastCommand);
            if (lastCommand == 0x04)
            {
                SelectionCount++;
                int requested = report[2] + 1;
                if (OnSelect == null)
                    Layer = requested;
                else
                    OnSelect(requested);
            }
            else
                Assert(lastCommand == 0x8f || lastCommand == 0x84, "Unrelated opcode: " + lastCommand);
        }

        public byte[] Receive()
        {
            if (ReadFailures-- > 0)
                throw new HidCommunicationException("mock USB read", 1117);
            if (ShortReplies-- > 0)
                return new byte[3];

            byte[] reply = new byte[65];
            if (StaleReplies-- > 0)
                return reply;
            reply[1] = lastCommand;
            if (lastCommand == 0x8f)
            {
                for (int i = 0; i < 4; i++)
                    reply[i + 2] = (byte)(Id >> (8 * i));
            }
            else
                reply[2] = (byte)(Layer - 1);
            if (OnRead != null)
                OnRead(lastCommand);
            return reply;
        }

        public void Dispose()
        {
            Disposals++;
        }
    }
}
