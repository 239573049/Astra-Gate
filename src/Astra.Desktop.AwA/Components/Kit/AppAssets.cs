using System.Reflection;
using AwAUI.Imaging;

namespace Astra.Desktop.Components.Kit;

/// <summary>The web's own pictures, linked into the assembly from <c>web/src/assets</c>. Each is decoded once and shared.</summary>
public static class AppAssets
{
    /// <summary>The app logo with its dark rim (web <c>AstraLogo</c>, <c>assets/logo.png</c>): the sidebar header.</summary>
    public static ImageSource Logo => field ??= ImageSource.FromBytes(Bytes("logo.png"));

    /// <summary>The bare mark (web <c>assets/logo-mark.png</c>): the traces hub node.</summary>
    public static ImageSource LogoMark => field ??= ImageSource.FromBytes(Bytes("logo-mark.png"));

    /// <summary>A linked picture's file.</summary>
    public static byte[] Bytes(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new InvalidOperationException($"Missing asset {name}.");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
}
