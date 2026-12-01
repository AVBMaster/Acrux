namespace Acrux.Platform;

/// <summary>
/// Optional native drawable accepted by the GPU renderer. This deliberately does
/// not change <see cref="IWindow.Render"/>, which remains the CPU blit path.
/// </summary>
public interface IGpuWindow
{
    bool IsLinux { get; }
    bool IsWindows { get; }
    IntPtr DisplayHandle { get; }
    IntPtr WindowHandle { get; }
}
