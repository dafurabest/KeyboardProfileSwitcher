using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Shine60Switcher
{
    internal sealed class WindowsHid : IHidFeatureChannel
    {
        private readonly SafeFileHandle handle;
        public uint VendorId { get; private set; }
        public uint ProductId { get; private set; }

        private WindowsHid(SafeFileHandle handle, uint vendorId, uint productId)
        {
            this.handle = handle;
            VendorId = vendorId;
            ProductId = productId;
        }

        internal static IList<string> ListPaths()
        {
            Guid guid;
            Native.HidD_GetHidGuid(out guid);
            const uint presentDeviceInterfaces = 0x12;
            IntPtr deviceList = Native.SetupDiGetClassDevsW(ref guid, IntPtr.Zero, IntPtr.Zero, presentDeviceInterfaces);
            if (deviceList == new IntPtr(-1))
                throw LastError("USB HID機器一覧");

            var result = new List<string>();
            try
            {
                for (uint index = 0; ; index++)
                {
                    var data = new Native.DeviceInterface();
                    data.Size = Marshal.SizeOf(typeof(Native.DeviceInterface));
                    if (!Native.SetupDiEnumDeviceInterfaces(deviceList, IntPtr.Zero, ref guid, index, ref data))
                    {
                        int error = Marshal.GetLastWin32Error();
                        if (error == 259)
                            break;
                        throw new HidCommunicationException("USB HID機器の列挙", error);
                    }
                    string path = GetDevicePath(deviceList, ref data);
                    if (IsShine60Path(path))
                        result.Add(path);
                }
                return result;
            }
            finally
            {
                Native.SetupDiDestroyDeviceInfoList(deviceList);
            }
        }

        internal static bool IsShine60Path(string path)
        {
            return !String.IsNullOrEmpty(path) &&
                (path.IndexOf("vid_3151&pid_5029", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 path.IndexOf("vid_3151&pid_5030", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static string GetDevicePath(IntPtr deviceList, ref Native.DeviceInterface data)
        {
            uint length;
            Native.SetupDiGetDeviceInterfaceDetailW(deviceList, ref data, IntPtr.Zero, 0, out length, IntPtr.Zero);
            if (length < 8 || length > 65536)
                throw LastError("USB HID機器パスの取得");
            IntPtr details = Marshal.AllocHGlobal((int)length);
            try
            {
                // The Unicode structure's cbSize is 8 on x64 and 6 on x86.
                // Its DevicePath starts just after the DWORD cbSize on both.
                Marshal.WriteInt32(details, IntPtr.Size == 8 ? 8 : 6);
                if (!Native.SetupDiGetDeviceInterfaceDetailW(deviceList, ref data, details, length, out length, IntPtr.Zero))
                    throw LastError("USB HID機器パスの読取");
                return Marshal.PtrToStringUni(IntPtr.Add(details, 4));
            }
            finally
            {
                Marshal.FreeHGlobal(details);
            }
        }

        internal static IHidFeatureChannel Open(string path)
        {
            if (!IsShine60Path(path))
                return null;
            // Inspect every matching collection with a metadata-only handle first.
            // Windows normally rejects read/write opens on the typing interface.
            using (SafeFileHandle metadata = OpenPath(path, 0))
            {
                var attributes = new Native.Attributes();
                attributes.Size = Marshal.SizeOf(typeof(Native.Attributes));
                if (!Native.HidD_GetAttributes(metadata, ref attributes))
                    throw LastError("USB機器IDの取得");
                if (DeviceInfo.ExpectedId(attributes.VendorId, attributes.ProductId) == 0 ||
                    !IsSettingsCollection(metadata))
                    return null;

                const uint readWrite = 0xC0000000;
                return new WindowsHid(OpenPath(path, readWrite), attributes.VendorId, attributes.ProductId);
            }
        }

        private static SafeFileHandle OpenPath(string path, uint access)
        {
            const uint shareReadWrite = 3;
            const uint openExisting = 3;
            SafeFileHandle handle = Native.CreateFileW(path, access, shareReadWrite, IntPtr.Zero,
                openExisting, 0, IntPtr.Zero);
            if (!handle.IsInvalid)
                return handle;
            HidCommunicationException error = LastError("Shine60のUSBチャネルを開く");
            handle.Dispose();
            throw error;
        }

        private static bool IsSettingsCollection(SafeFileHandle handle)
        {
            IntPtr preparsed;
            if (!Native.HidD_GetPreparsedData(handle, out preparsed))
                throw LastError("USB HIDレポート情報の取得");
            try
            {
                Native.Capabilities caps;
                int status = Native.HidP_GetCaps(preparsed, out caps);
                if (status != 0x00110000)
                    throw new IOException("USB HIDレポート情報が取得できませんでした (0x" + status.ToString("X8") + ")。");
                return caps.UsagePage == 0xFFFF && caps.Usage == 2 &&
                    caps.FeatureReportLength == ProfileReports.Length;
            }
            finally
            {
                Native.HidD_FreePreparsedData(preparsed);
            }
        }

        public void Send(byte[] report)
        {
            if (!Native.HidD_SetFeature(handle, report, report.Length))
                throw LastError("USB送信");
        }

        public byte[] Receive()
        {
            byte[] report = new byte[ProfileReports.Length];
            if (!Native.HidD_GetFeature(handle, report, report.Length))
                throw LastError("USB読取");
            return report;
        }

        public void Dispose()
        {
            handle.Dispose();
        }

        private static HidCommunicationException LastError(string operation)
        {
            return new HidCommunicationException(operation, Marshal.GetLastWin32Error());
        }

        private static class Native
        {
            [StructLayout(LayoutKind.Sequential)]
            internal struct DeviceInterface
            {
                internal int Size;
                internal Guid InterfaceClass;
                internal uint Flags;
                internal UIntPtr Reserved;
            }

            [StructLayout(LayoutKind.Sequential)]
            internal struct Attributes
            {
                internal int Size;
                internal ushort VendorId;
                internal ushort ProductId;
                internal ushort Version;
            }

            // Size and offsets follow HIDP_CAPS. The other fields are unused.
            [StructLayout(LayoutKind.Explicit, Size = 64)]
            internal struct Capabilities
            {
                [FieldOffset(0)] internal ushort Usage;
                [FieldOffset(2)] internal ushort UsagePage;
                [FieldOffset(8)] internal ushort FeatureReportLength;
            }

            [DllImport("hid.dll", ExactSpelling = true)]
            internal static extern void HidD_GetHidGuid(out Guid hidGuid);

            [DllImport("setupapi.dll", ExactSpelling = true, SetLastError = true)]
            internal static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, IntPtr enumerator,
                IntPtr owner, uint flags);

            [DllImport("setupapi.dll", ExactSpelling = true, SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceList, IntPtr deviceInfoData,
                ref Guid interfaceGuid, uint index, ref DeviceInterface interfaceData);

            [DllImport("setupapi.dll", ExactSpelling = true, SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr deviceList, ref DeviceInterface interfaceData,
                IntPtr detail, uint size, out uint required, IntPtr deviceInfoData);

            [DllImport("setupapi.dll", ExactSpelling = true, SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceList);

            [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
            internal static extern SafeFileHandle CreateFileW(string path, uint access, uint sharing, IntPtr security,
                uint creation, uint flags, IntPtr template);

            [DllImport("hid.dll", ExactSpelling = true, SetLastError = true)]
            [return: MarshalAs(UnmanagedType.U1)]
            internal static extern bool HidD_GetAttributes(SafeFileHandle handle, ref Attributes attributes);

            [DllImport("hid.dll", ExactSpelling = true, SetLastError = true)]
            [return: MarshalAs(UnmanagedType.U1)]
            internal static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr preparsed);

            [DllImport("hid.dll", ExactSpelling = true)]
            [return: MarshalAs(UnmanagedType.U1)]
            internal static extern bool HidD_FreePreparsedData(IntPtr preparsed);

            [DllImport("hid.dll", ExactSpelling = true)]
            internal static extern int HidP_GetCaps(IntPtr preparsed, out Capabilities caps);

            [DllImport("hid.dll", ExactSpelling = true, SetLastError = true)]
            [return: MarshalAs(UnmanagedType.U1)]
            internal static extern bool HidD_SetFeature(SafeFileHandle handle, [In] byte[] report, int length);

            [DllImport("hid.dll", ExactSpelling = true, SetLastError = true)]
            [return: MarshalAs(UnmanagedType.U1)]
            internal static extern bool HidD_GetFeature(SafeFileHandle handle, [In, Out] byte[] report, int length);
        }
    }
}
