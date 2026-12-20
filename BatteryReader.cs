using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace G502Battery
{
    internal enum ChargeState { Unknown, OnBattery, Charging, Full, PluggedIn }

    internal sealed class BatteryReading
    {
        internal string Name;
        internal int? Percent;
        internal string Level;
        internal ChargeState State;
        internal bool Estimated;
        internal int? Millivolts;
    }

    internal sealed class ProbeResult
    {
        internal BatteryReading Battery;
        internal string Status;
        internal bool LastDevicePresent;
        internal readonly List<string> Devices = new List<string>();

        internal bool UsePreviousPercentage(BatteryReading lastReading)
        {
            return LastDevicePresent && lastReading != null && lastReading.Percent.HasValue &&
                (Battery == null || !Battery.Percent.HasValue);
        }
    }

    internal sealed class BatteryReader
    {
        private static readonly byte[] ReceiverSlots = { 0xFF, 1, 2, 3, 4, 5, 6, 0 };
        private static readonly byte[] DirectSlots = { 0xFF, 0 };
        private static readonly ushort[] BatteryFeatures = { 0x1004, 0x1000, 0x1001, 0x1F20 };
        private string previousPath;
        private byte previousSlot;

        internal ProbeResult Probe()
        {
            var result = new ProbeResult();
            var candidates = HidInterface.Find()
                .Where(device => WiredName(device.ProductId) != null || (device.ProductId & 0xFF00) == 0xC500)
                .OrderByDescending(device => WiredName(device.ProductId) != null)
                .ThenByDescending(device => device.Path == previousPath)
                .ThenByDescending(device => device.OutputLength == 20)
                .ToArray();
            result.LastDevicePresent = candidates.Any(device => device.Path == previousPath);
            bool foundMouse = false;
            foreach (var device in candidates)
            {
                string port = string.Format("USB 046D:{0:X4}，封包 {1}/{2}", device.ProductId, device.InputLength, device.OutputLength);
                using (var link = new HidConnection(device))
                {
                    if (!link.IsOpen)
                    {
                        result.Devices.Add(port + "，無法開啟");
                        continue;
                    }

                    string wiredName = WiredName(device.ProductId);
                    var slots = wiredName == null ? ReceiverSlots : DirectSlots;
                    if (device.Path == previousPath)
                        slots = slots.OrderByDescending(slot => slot == previousSlot).ToArray();
                    var found = new List<string>();
                    foreach (byte slot in slots)
                    {
                        string name = wiredName ?? GetName(link, slot);
                        if (!string.IsNullOrWhiteSpace(name))
                            found.Add(string.Format("{0:X2} {1}", slot, name));
                        bool isPreviousDevice = device.Path == previousPath && slot == previousSlot;
                        if (name == null || !Regex.IsMatch(name, @"(?<![A-Z0-9])G\s*502(?![0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                        {
                            if (isPreviousDevice && !string.IsNullOrWhiteSpace(name))
                            {
                                result.LastDevicePresent = false;
                                previousPath = null;
                            }
                            continue;
                        }

                        foundMouse = true;
                        var reading = ReadBattery(link, slot);
                        if (reading == null)
                            continue;
                        reading.Name = name;
                        result.Battery = reading;
                        result.Devices.Add(port + "・" + string.Join("、", found));
                        if (reading.Percent.HasValue)
                        {
                            previousPath = device.Path;
                            previousSlot = slot;
                        }
                        else
                        {
                            result.LastDevicePresent = isPreviousDevice;
                        }
                        return result;
                    }
                    result.Devices.Add(port + (found.Count > 0 ? "・" + string.Join("、", found) : "，裝置未回應"));
                }
            }

            result.Status = foundMouse ? "暫時讀不到電量" : candidates.Length == 0 ? "未偵測到 LIGHTSPEED 接收器或 USB 滑鼠" : "G502 未連線或正在休眠";
            return result;
        }

        private static string WiredName(ushort id)
        {
            switch (id)
            {
                case 0xC08D: return "G502 LIGHTSPEED";
                case 0xC098: return "G502 X LIGHTSPEED";
                case 0xC095: return "G502 X PLUS";
                default: return null;
            }
        }

        private static byte GetFeatureIndex(HidConnection link, byte slot, ushort feature)
        {
            var response = link.ReadFeature(slot, 0, 0, (byte)(feature >> 8), (byte)feature);
            return response == null ? (byte)0 : response[0];
        }

        private static string GetName(HidConnection link, byte slot)
        {
            byte index = GetFeatureIndex(link, slot, 0x0005);
            if (index == 0)
                return null;
            var count = link.ReadFeature(slot, index, 0);
            if (count == null || count[0] == 0 || count[0] > 96)
                return null;
            var name = new byte[count[0]];
            int position = 0;
            while (position < name.Length)
            {
                var chunk = link.ReadFeature(slot, index, 1, (byte)position);
                if (chunk == null)
                    return null;
                int length = Math.Min(chunk.Length, name.Length - position);
                Array.Copy(chunk, 0, name, position, length);
                position += length;
            }
            return Encoding.UTF8.GetString(name).Trim('\0', ' ');
        }

        private static BatteryReading ReadBattery(HidConnection link, byte slot)
        {
            BatteryReading coarse = null;
            foreach (ushort feature in BatteryFeatures)
            {
                byte index = GetFeatureIndex(link, slot, feature);
                if (index == 0)
                    continue;
                bool unified = feature == 0x1004;
                var data = link.ReadFeature(slot, index, unified ? 1 : 0);
                if (data == null)
                    continue;
                var capabilities = unified ? link.ReadFeature(slot, index, 0) : null;
                var reading = Decode(feature, data, capabilities);
                if (reading != null && reading.Percent.HasValue)
                    return reading;
                if (coarse == null)
                    coarse = reading;
            }
            return coarse;
        }

        internal static BatteryReading Decode(ushort feature, byte[] data, byte[] capabilities)
        {
            if (data.Length < 3)
                return null;
            int flags = data[2];
            if (feature == 0x1004 || feature == 0x1000)
            {
                if (flags > 4)
                    return null;
                bool unified = feature == 0x1004;
                var state = flags == 0 ? ChargeState.OnBattery : flags == 3 ? ChargeState.Full : ChargeState.Charging;
                bool hasGauge = unified ? capabilities != null && capabilities.Length >= 2 && (capabilities[1] & 2) != 0
                    : data[0] != 0 || state == ChargeState.OnBattery;
                int? percentage = state == ChargeState.Full ? 100 : (int?)null;
                if (!percentage.HasValue && hasGauge && data[0] <= 100)
                    percentage = data[0];
                string level = unified ? UnifiedLevel(data[1]) : null;
                if (!percentage.HasValue && level == null && state != ChargeState.Charging)
                    return null;
                return new BatteryReading { Percent = percentage, State = state, Level = level };
            }

            int voltage = (data[0] << 8) | data[1];
            if (voltage < 3000 || voltage > 4500)
                return null;
            ChargeState voltageState;
            if (feature == 0x1001)
            {
                int charge = flags & 7;
                voltageState = (flags & 0x80) == 0 ? ChargeState.OnBattery : charge == 0 ? ChargeState.Charging :
                    charge == 1 ? ChargeState.Full : ChargeState.PluggedIn;
            }
            else if (feature == 0x1F20)
            {
                if (flags != 1 && flags != 3 && flags != 7)
                    return null;
                voltageState = flags == 7 ? ChargeState.Full : flags == 3 ? ChargeState.Charging : ChargeState.OnBattery;
            }
            else
            {
                return null;
            }

            return new BatteryReading
            {
                Percent = voltageState == ChargeState.Full ? 100 : EstimatePercent(voltage),
                State = voltageState,
                Estimated = voltageState != ChargeState.Full,
                Millivolts = voltage
            };
        }

        private static string UnifiedLevel(int level)
        {
            switch (level)
            {
                case 1: return "電量極低";
                case 2: return "低電量";
                case 4: return "電量充足";
                case 8: return "高電量";
                default: return null;
            }
        }

        // Ten-percent points from Linux's HID++ Li-ion calibration table.
        private static readonly int[] VoltageAtDecile = { 3500, 3671, 3717, 3751, 3778, 3811, 3859, 3922, 3989, 4067, 4186 };

        internal static int EstimatePercent(int voltage)
        {
            if (voltage <= VoltageAtDecile[0])
                return 0;
            for (int index = 1; index < VoltageAtDecile.Length; index++)
            {
                if (voltage <= VoltageAtDecile[index])
                {
                    int lower = VoltageAtDecile[index - 1];
                    return (index - 1) * 10 + (int)Math.Round(10.0 * (voltage - lower) / (VoltageAtDecile[index] - lower));
                }
            }
            return 100;
        }
    }
}
