using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Shine60Switcher
{
    public sealed class NativeForeground
    {
        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

        [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", ExactSpelling = true,
            CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref uint size);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern short GetAsyncKeyState(int key);

        private readonly Func<uint> readProcessId;
        private readonly Func<uint, string> readProcessName;
        private uint lastProcessId;
        private ForegroundInfo lastInfo;
        private DateTime cacheUntil;

        public NativeForeground() : this(ReadWindowsProcessId, ReadWindowsProcessName) { }

        // Injectable readers exercise permission failures and recovery without
        // a Windows desktop or a connected physical keyboard.
        public NativeForeground(Func<uint> processIdReader, Func<uint, string> processNameReader)
        {
            readProcessId = processIdReader;
            readProcessName = processNameReader;
        }

        private static uint ReadWindowsProcessId()
        {
            IntPtr window = GetForegroundWindow();
            if (window == IntPtr.Zero)
                return 0;
            uint processId;
            if (GetWindowThreadProcessId(window, out processId) == 0)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "前面ウインドウのプロセスIDを取得できません。");
            return processId;
        }

        private static string ReadWindowsProcessName(uint processId)
        {
            // Query the image with limited-information rights. Do not inspect
            // process modules, window titles, or any game memory.
            string nativeError;
            IntPtr handle = OpenProcess(0x1000, false, processId); // PROCESS_QUERY_LIMITED_INFORMATION
            if (handle != IntPtr.Zero)
            {
                try
                {
                    StringBuilder path = new StringBuilder(32768);
                    uint length = (uint)path.Capacity;
                    if (QueryFullProcessImageName(handle, 0, path, ref length))
                        return Path.GetFileNameWithoutExtension(path.ToString());
                    nativeError = "QueryFullProcessImageName Win32=" + Marshal.GetLastWin32Error();
                }
                finally { CloseHandle(handle); }
            }
            else
                nativeError = "OpenProcess Win32=" + Marshal.GetLastWin32Error();

            // The older API can still succeed on some process types.
            try
            {
                using (Process process = Process.GetProcessById((int)processId))
                    return process.ProcessName;
            }
            catch (Exception error)
            {
                throw new InvalidOperationException(nativeError + " ／ ProcessName: " +
                    error.GetType().Name + ": " + error.Message, error);
            }
        }

        public ForegroundInfo Read()
        {
            uint processId = 0;
            try
            {
                processId = readProcessId();
                if (processId == 0)
                    throw new InvalidOperationException("前面ウインドウの確認待ちです。");
                if (lastInfo != null && lastInfo.IsKnown && lastProcessId == processId && DateTime.UtcNow < cacheUntil)
                    return lastInfo;
                string name = readProcessName(processId);
                if (String.IsNullOrWhiteSpace(name))
                    throw new InvalidOperationException("前面アプリの実行ファイル名が空です。");
                lastInfo = new ForegroundInfo { IsKnown = true, ProcessName = name, ProcessId = processId };
                lastProcessId = processId;
                cacheUntil = DateTime.UtcNow.AddSeconds(5);
                return lastInfo;
            }
            catch (Exception error)
            {
                // Never hide lookup errors or cache failed lookups.
                lastProcessId = 0;
                lastInfo = null;
                return new ForegroundInfo { IsKnown = false, ProcessName = "", ProcessId = processId,
                    Error = error.GetType().Name + ": " + error.Message };
            }
        }

        public KeyboardHoldState ReadHeldKeys()
        {
            return KeyboardHoldState.Read(GetAsyncKeyState);
        }
    }

    public sealed class KeyboardHoldState
    {
        public bool AnyHeld;
        public string Summary;

        public static bool IsKeyboardKey(int key)
        {
            // The former 8..254 scan included IME mode flags, reserved codes,
            // VK_PACKET, and gamepad axes/buttons. Check keyboard keys only.
            // Left/right modifiers are queried separately to avoid double counts.
            return key == 0x08 || key == 0x09 || key == 0x0c || key == 0x0d ||
                key == 0x13 || key == 0x14 || key == 0x1b || key == 0x1c || key == 0x1d ||
                (key >= 0x20 && key <= 0x39) || (key >= 0x41 && key <= 0x5d) ||
                (key >= 0x60 && key <= 0x87) || key == 0x90 || key == 0x91 ||
                (key >= 0xa0 && key <= 0xb7) || (key >= 0xba && key <= 0xc0) ||
                (key >= 0xdb && key <= 0xdf) || key == 0xe2;
        }

        private static string Group(int key)
        {
            switch (key)
            {
                case 0xa0: return "左Shift";
                case 0xa1: return "右Shift";
                case 0xa2: return "左Ctrl";
                case 0xa3: return "右Ctrl";
                case 0xa4: return "左Alt";
                case 0xa5: return "右Alt";
                case 0x5b: case 0x5c: return "Windowsキー";
                case 0x09: return "Tab";
                default: return "キーボードのキー";
            }
        }

        public static KeyboardHoldState Read(Func<int, short> readState)
        {
            List<string> groups = new List<string>();
            for (int key = 8; key <= 0xe2; key++)
            {
                if (!IsKeyboardKey(key) || (readState(key) & 0x8000) == 0)
                    continue;
                string group = Group(key);
                if (!groups.Contains(group))
                    groups.Add(group);
            }
            // Retain no character codes or history of typed keys.
            return new KeyboardHoldState { AnyHeld = groups.Count != 0,
                Summary = String.Join("・", groups.ToArray()) };
        }
    }
}
