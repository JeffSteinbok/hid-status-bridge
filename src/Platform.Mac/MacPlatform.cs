namespace HidStatusBridge;

public sealed class MacPlatform : IHidPlatform
{
    public IEnumerable<IHidInterface> Discover() =>
        throw new PlatformNotSupportedException("macOS HID discovery is not implemented.");
}
