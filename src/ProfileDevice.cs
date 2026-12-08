using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Threading;

namespace Shine60Switcher
{
    public sealed class DeviceInfo
    {
        public readonly string Path;
        public readonly uint Id;
        public readonly uint Vid;
        public readonly uint Pid;

        public DeviceInfo(string path, uint id, uint vid, uint pid)
        {
            Path = path;
            Id = id;
            Vid = vid;
            Pid = pid;
        }

        public bool IsSupported
        {
            get { return !String.IsNullOrEmpty(Path) && Id != 0 && Id == ExpectedId(Vid, Pid); }
        }

        internal static uint ExpectedId(uint vid, uint pid)
        {
            if (vid != 0x3151)
                return 0;
            switch (pid)
            {
                case 0x5029: return 2836;
                case 0x5030: return 2832;
                default: return 0;
            }
        }
    }

    public interface IProfileDeviceClient
    {
        List<DeviceInfo> Discover();
        int ReadLayer(DeviceInfo device);
        int SwitchLayer(DeviceInfo device, int layer, CancellationToken cancellationToken = default(CancellationToken));
    }

    internal interface IHidFeatureChannel : IDisposable
    {
        uint VendorId { get; }
        uint ProductId { get; }
        void Send(byte[] report);
        byte[] Receive();
    }

    internal sealed class HidCommunicationException : IOException
    {
        public readonly int WindowsError;

        public HidCommunicationException(string operation, int error)
            : base(operation + " (Win32 " + error + "): " + new Win32Exception(error).Message,
                new Win32Exception(error))
        {
            WindowsError = error;
        }

        public bool CanRetry
        {
            get
            {
                return WindowsError == 31 || WindowsError == 121 || WindowsError == 995 ||
                    WindowsError == 1117 || WindowsError == 1460;
            }
        }
    }

    internal static class ProfileReports
    {
        // Windows prefixes the 64-byte feature payload with report ID zero.
        public const int Length = 65;
        public const byte Identity = 0x8F;
        public const byte ReadLayer = 0x84;
        public const byte SelectLayer = 0x04;

        public static byte[] ReadRequest(byte command)
        {
            if (command != Identity && command != ReadLayer)
                throw new ArgumentOutOfRangeException("command");
            return Report(command, 0);
        }

        public static byte[] SwitchRequest(int layer)
        {
            if (layer < 1 || layer > 4)
                throw new ArgumentOutOfRangeException("layer");
            return Report(SelectLayer, (byte)(layer - 1));
        }

        private static byte[] Report(byte command, byte argument)
        {
            byte[] report = new byte[Length];
            report[1] = command;
            report[2] = argument;
            report[8] = (byte)(0xFF - command - argument);
            return report;
        }

        public static bool Matches(byte[] reply, byte command)
        {
            return reply != null && reply.Length == Length && reply[0] == 0 && reply[1] == command;
        }

        public static uint ReadId(byte[] reply)
        {
            return (uint)reply[2] | ((uint)reply[3] << 8) | ((uint)reply[4] << 16) | ((uint)reply[5] << 24);
        }

        public static int ReadActiveLayer(byte[] reply)
        {
            if (reply[2] > 3)
                throw new IOException("未対応のプロファイル応答です (" + reply[2] + ")。");
            return reply[2] + 1;
        }
    }

    public sealed class HidProfileClient : IProfileDeviceClient
    {
        private readonly Func<IList<string>> listPaths;
        private readonly Func<string, IHidFeatureChannel> open;
        private readonly Action<int, CancellationToken> pause;
        private readonly object gate = new object();
        public event Action<string> Diagnostic;

        public HidProfileClient() : this(WindowsHid.ListPaths, WindowsHid.Open, Wait) {}

        internal HidProfileClient(Func<IList<string>> listPaths, Func<string, IHidFeatureChannel> open,
            Action<int, CancellationToken> pause)
        {
            this.listPaths = listPaths;
            this.open = open;
            this.pause = pause;
        }

        private static void Wait(int milliseconds, CancellationToken token)
        {
            if (!token.CanBeCanceled)
                Thread.Sleep(milliseconds);
            else if (token.WaitHandle.WaitOne(milliseconds))
                token.ThrowIfCancellationRequested();
        }

        private void Trace(string message)
        {
            Action<string> handler = Diagnostic;
            if (handler != null)
                handler(message);
        }

        public List<DeviceInfo> Discover()
        {
            lock (gate)
            {
                var devices = new List<DeviceInfo>();
                var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string path in listPaths())
                {
                    if (!visited.Add(path))
                        continue;
                    try
                    {
                        using (IHidFeatureChannel channel = open(path))
                        {
                            if (channel == null || DeviceInfo.ExpectedId(channel.VendorId, channel.ProductId) == 0)
                                continue;
                            uint id = ReadIdentity(channel, CancellationToken.None);
                            DeviceInfo device = new DeviceInfo(path, id, channel.VendorId, channel.ProductId);
                            if (device.IsSupported)
                                devices.Add(device);
                            else
                                Trace("対象外の機器ID (" + id + ")。");
                        }
                    }
                    catch (IOException error)
                    {
                        Trace("USB機器候補の読取エラー " + error.Message);
                    }
                }
                return devices;
            }
        }

        public int ReadLayer(DeviceInfo device)
        {
            lock (gate)
            using (IHidFeatureChannel channel = OpenConfirmed(device, CancellationToken.None))
                return ReadLayer(channel, CancellationToken.None);
        }

        public int SwitchLayer(DeviceInfo device, int layer, CancellationToken cancellationToken = default(CancellationToken))
        {
            byte[] request = ProfileReports.SwitchRequest(layer);
            lock (gate)
            using (IHidFeatureChannel channel = OpenConfirmed(device, cancellationToken))
            {
                int original = ReadLayer(channel, cancellationToken);
                if (original == layer)
                    return original;

                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    channel.Send(request);
                }
                catch (HidCommunicationException error)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!error.CanRetry)
                        throw;
                    Trace("プロファイル選択中のUSBエラー。機器IDと現在のプロファイルを確認します。 " + error.Message);
                    pause(140, cancellationToken);
                    ConfirmIdentity(channel, device.Id, cancellationToken);
                    int observed = ReadLayer(channel, cancellationToken);
                    if (observed == layer)
                    {
                        Trace("本体でProfile " + layer + "への切り替えを確認しました。");
                        return observed;
                    }
                    if (observed != original)
                        throw new IOException("切替の途中でProfile " + observed + "が選ばれました。", error);
                    Trace("元のProfile " + original + "を確認しました。切替を1回再試行します。");
                    cancellationToken.ThrowIfCancellationRequested();
                    channel.Send(request);
                }

                pause(130, cancellationToken);
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    int actual = ReadLayer(channel, cancellationToken);
                    if (actual == layer)
                        return actual;
                    if (actual != original)
                        throw new IOException("切替後に別のProfile " + actual + "が選ばれました。");
                    if (attempt < 2)
                        pause(100, cancellationToken);
                }
                throw new IOException("本体はProfile " + original + "です。Profile " + layer + "への切り替えを確認できませんでした。");
            }
        }

        private IHidFeatureChannel OpenConfirmed(DeviceInfo device, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (device == null || !device.IsSupported)
                throw new IOException("対応する有線Shine60を接続してください。");
            IHidFeatureChannel channel = open(device.Path);
            if (channel == null)
                throw new IOException("Shine60のUSB接続を確認し、再接続してください。");
            try
            {
                if (channel.VendorId != device.Vid || channel.ProductId != device.Pid)
                    throw new IOException("USB機器が変わりました。");
                ConfirmIdentity(channel, device.Id, token);
                return channel;
            }
            catch
            {
                channel.Dispose();
                throw;
            }
        }

        private void ConfirmIdentity(IHidFeatureChannel channel, uint id, CancellationToken token)
        {
            if (ReadIdentity(channel, token) != id)
                throw new IOException("Shine60の機器IDが一致しません。再接続してください。");
        }

        private uint ReadIdentity(IHidFeatureChannel channel, CancellationToken token)
        {
            return ProfileReports.ReadId(Query(channel, ProfileReports.Identity, "機器ID読取", token));
        }

        private int ReadLayer(IHidFeatureChannel channel, CancellationToken token)
        {
            return ProfileReports.ReadActiveLayer(Query(channel, ProfileReports.ReadLayer, "プロファイル読取", token));
        }

        private byte[] Query(IHidFeatureChannel channel, byte command, string description, CancellationToken token)
        {
            byte[] request = ProfileReports.ReadRequest(command);
            bool retriedIo = false;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    channel.Send(request);
                    pause(30, token);
                    token.ThrowIfCancellationRequested();
                    byte[] response = channel.Receive();
                    token.ThrowIfCancellationRequested();
                    if (ProfileReports.Matches(response, command))
                        return response;
                }
                catch (HidCommunicationException error)
                {
                    token.ThrowIfCancellationRequested();
                    if (!error.CanRetry || retriedIo || attempt == 2)
                        throw new IOException(description + " " + error.Message, error);
                    retriedIo = true;
                    Trace(description + "を再試行します。 " + error.Message);
                }
                if (attempt < 2)
                    pause(45, token);
            }
            throw new IOException(description + "に対応するUSB応答を確認できませんでした。");
        }
    }
}
