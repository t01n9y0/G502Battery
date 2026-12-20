using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace G502Battery
{
    internal sealed class HidInterface
    {
        internal string Path;
        internal ushort ProductId;
        internal ushort InputLength;
        internal ushort OutputLength;

        internal static List<HidInterface> Find()
        {
            Guid hidGuid;
            Native.HidD_GetHidGuid(out hidGuid);
            var devices = Native.SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, 0x12);
            if (devices == new IntPtr(-1))
                throw new System.ComponentModel.Win32Exception();

            var results = new List<HidInterface>();
            try
            {
                for (uint index = 0; ; index++)
                {
                    var item = new Native.DeviceInterfaceData();
                    item.Size = Marshal.SizeOf(item);
                    if (!Native.SetupDiEnumDeviceInterfaces(devices, IntPtr.Zero, ref hidGuid, index, ref item))
                    {
                        int error = Marshal.GetLastWin32Error();
                        if (error != 259) // ERROR_NO_MORE_ITEMS
                            throw new System.ComponentModel.Win32Exception(error);
                        break;
                    }

                    uint required;
                    Native.SetupDiGetDeviceInterfaceDetail(devices, ref item, IntPtr.Zero, 0, out required, IntPtr.Zero);
                    if (required < 8)
                        continue;
                    var detail = Marshal.AllocHGlobal((int)required);
                    try
                    {
                        // The Unicode detail structure starts with a DWORD followed by the path.
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        if (!Native.SetupDiGetDeviceInterfaceDetail(devices, ref item, detail, required, out required, IntPtr.Zero))
                            continue;
                        string path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                        if (path.IndexOf("vid_046d", StringComparison.OrdinalIgnoreCase) < 0)
                            continue;
                        var candidate = Describe(path);
                        if (candidate != null)
                            results.Add(candidate);
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(detail);
                    }
                }
            }
            finally
            {
                Native.SetupDiDestroyDeviceInfoList(devices);
            }
            return results;
        }

        private static HidInterface Describe(string path)
        {
            using (var handle = Native.CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (handle.IsInvalid)
                    return null;
                var attributes = new Native.HidAttributes { Size = Marshal.SizeOf(typeof(Native.HidAttributes)) };
                if (!Native.HidD_GetAttributes(handle, ref attributes) || attributes.VendorId != 0x046D)
                    return null;
                IntPtr data;
                if (!Native.HidD_GetPreparsedData(handle, out data))
                    return null;
                try
                {
                    Native.HidCaps caps;
                    if (Native.HidP_GetCaps(data, out caps) != 0x00110000)
                        return null;
                    bool isHidPlus = (caps.UsagePage == 0xFF00 && (caps.Usage == 1 || caps.Usage == 2)) ||
                                     (caps.UsagePage == 0xFF43 && (caps.Usage & 0xFF) == 2);
                    if (!isHidPlus || caps.InputReportByteLength < 7 || caps.OutputReportByteLength < 7)
                        return null;
                    return new HidInterface
                    {
                        Path = path,
                        ProductId = attributes.ProductId,
                        InputLength = caps.InputReportByteLength,
                        OutputLength = caps.OutputReportByteLength
                    };
                }
                finally
                {
                    Native.HidD_FreePreparsedData(data);
                }
            }
        }
    }

    internal sealed class HidConnection : IDisposable
    {
        private readonly HidInterface device;
        private readonly SafeFileHandle handle;
        private readonly EventWaitHandle completed = new EventWaitHandle(false, EventResetMode.ManualReset);
        private int softwareId = 8;
        private const int ReplyTimeoutMs = 320;

        internal HidConnection(HidInterface device)
        {
            this.device = device;
            handle = Native.CreateFile(device.Path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
        }

        internal bool IsOpen { get { return !handle.IsInvalid; } }

        internal byte[] ReadFeature(byte slot, byte index, int function, params byte[] parameters)
        {
            byte report = device.OutputLength >= 20 ? (byte)0x11 : (byte)0x10;
            byte selector = (byte)((function << 4) | softwareId);
            softwareId = softwareId == 14 ? 8 : softwareId + 1;
            var output = new byte[device.OutputLength];
            output[0] = report;
            output[1] = slot;
            output[2] = index;
            output[3] = selector;
            Array.Copy(parameters, 0, output, 4, parameters.Length);
            if (Transfer(output, true, ReplyTimeoutMs) != output.Length)
                return null;

            var watch = Stopwatch.StartNew();
            var input = new byte[device.InputLength];
            while (watch.ElapsedMilliseconds < ReplyTimeoutMs)
            {
                int length = Transfer(input, false, ReplyTimeoutMs - (int)watch.ElapsedMilliseconds);
                if (length <= 0)
                    break;
                if (length < 7 || (input[0] != 0x10 && input[0] != 0x11) || input[1] != slot)
                    continue;
                if ((input[2] == 0xFF || input[2] == 0x8F) && input[3] == index && input[4] == selector)
                    return null;
                if (input[2] != index || input[3] != selector)
                    continue;
                int payloadLength = Math.Min(length, input[0] == 0x10 ? 7 : 20) - 4;
                var response = new byte[payloadLength];
                Array.Copy(input, 4, response, 0, payloadLength);
                return response;
            }
            return null;
        }

        private unsafe int Transfer(byte[] report, bool write, int timeoutMs)
        {
            completed.Reset();
            var operation = new Native.Overlapped { Event = completed.SafeWaitHandle.DangerousGetHandle() };
            fixed (byte* buffer = report)
            {
                bool ready = write
                    ? Native.WriteFile(handle, buffer, report.Length, IntPtr.Zero, &operation)
                    : Native.ReadFile(handle, buffer, report.Length, IntPtr.Zero, &operation);
                if (!ready && Marshal.GetLastWin32Error() != 997) // ERROR_IO_PENDING
                    return -1;
                int count;
                if (ready || completed.WaitOne(Math.Max(0, timeoutMs)))
                    return Native.GetOverlappedResult(handle, &operation, out count, false) ? count : -1;

                // Wait for cancellation before the stack pointer and pinned buffer expire.
                Native.CancelIoEx(handle, &operation);
                Native.GetOverlappedResult(handle, &operation, out count, true);
                return -1;
            }
        }

        public void Dispose()
        {
            handle.Dispose();
            completed.Dispose();
        }
    }

    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct DeviceInterfaceData
        {
            internal int Size;
            internal Guid InterfaceClass;
            internal int Flags;
            internal IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct HidAttributes
        {
            internal int Size;
            internal ushort VendorId, ProductId, VersionNumber;
        }

        [StructLayout(LayoutKind.Explicit, Size = 64)]
        internal struct HidCaps
        {
            [FieldOffset(0)] internal ushort Usage;
            [FieldOffset(2)] internal ushort UsagePage;
            [FieldOffset(4)] internal ushort InputReportByteLength;
            [FieldOffset(6)] internal ushort OutputReportByteLength;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Overlapped
        {
            internal IntPtr Internal, InternalHigh;
            internal uint Offset, OffsetHigh;
            internal IntPtr Event;
        }

        [DllImport("hid.dll")]
        internal static extern void HidD_GetHidGuid(out Guid guid);

        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        internal static extern bool HidD_GetAttributes(SafeFileHandle handle, ref HidAttributes attributes);

        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        internal static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr preparsed);

        [DllImport("hid.dll")]
        [return: MarshalAs(UnmanagedType.U1)]
        internal static extern bool HidD_FreePreparsedData(IntPtr preparsed);

        [DllImport("hid.dll")]
        internal static extern int HidP_GetCaps(IntPtr preparsed, out HidCaps capabilities);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern IntPtr SetupDiGetClassDevs(ref Guid guid, IntPtr enumerator, IntPtr parent, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        internal static extern bool SetupDiEnumDeviceInterfaces(IntPtr devices, IntPtr info, ref Guid guid, uint index, ref DeviceInterfaceData data);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr devices, ref DeviceInterfaceData data, IntPtr detail, uint size, out uint required, IntPtr info);

        [DllImport("setupapi.dll")]
        internal static extern bool SetupDiDestroyDeviceInfoList(IntPtr devices);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern unsafe bool ReadFile(SafeFileHandle handle, byte* buffer, int length, IntPtr count, Overlapped* operation);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern unsafe bool WriteFile(SafeFileHandle handle, byte* buffer, int length, IntPtr count, Overlapped* operation);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern unsafe bool GetOverlappedResult(SafeFileHandle handle, Overlapped* operation, out int count, bool wait);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern unsafe bool CancelIoEx(SafeFileHandle handle, Overlapped* operation);
    }
}
