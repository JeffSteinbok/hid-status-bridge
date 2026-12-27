using HidSharp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace HidStatusBridge;

public sealed class WindowsPlatform : IHidPlatform
{
    public static void ConfigureService(IServiceCollection services) =>
        services.AddWindowsService(options => options.ServiceName = "HidStatusBridge");

    // HidSharp enumeration order changes between processes, even without hotplug.
    public IEnumerable<IHidInterface> Discover() =>
        DeviceList.Local.GetHidDevices().OrderBy(device => device.DevicePath, StringComparer.Ordinal)
            .Select((device, index) => new WindowsInterface(device, index));

    private sealed class WindowsInterface(HidDevice device, int index) : IHidInterface
    {
        public Device Info { get; } = Describe(device, index);

        private static Device Describe(HidDevice device, int index)
        {
            var info = new Device(index, $"0x{device.VendorID:X4}", $"0x{device.ProductID:X4}",
                null, null, null, []);
            try
            {
                var descriptor = device.GetReportDescriptor();
                uint? usage = descriptor.DeviceItems.SelectMany(item => item.Usages.GetAllValues())
                    .Cast<uint?>().FirstOrDefault();
                return info with
                {
                    UsagePage = (int?)(usage >> 16),
                    Usage = (int?)(usage & 0xffff),
                    FeatureLength = device.GetMaxFeatureReportLength(),
                    FeatureIds = descriptor.FeatureReports.Select(r => r.ReportID).Distinct().Order().ToArray()
                };
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // Protected collections can still be listed, but must not match templates.
                return info;
            }
        }

        public string? ReadSerial()
        {
            try { return device.GetSerialNumber(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                return null;
            }
        }

        public byte[] ReadFeature(byte id)
        {
            if (!Info.FeatureIds.Contains(id) || Info.FeatureLength is not > 0)
                throw new IOException("Feature not advertised.");
            using var stream = device.Open();
            var bytes = new byte[Info.FeatureLength.Value];
            bytes[0] = id;
            stream.GetFeature(bytes);
            return bytes;
        }
    }
}
