using System.Reflection;
using ElsaMina.Core.Services.Config;

namespace ElsaMina.Console;

/// <summary>
/// The version the bot was built with: the one its release/vX.Y.Z tag names (Version in Directory.Build.props).
/// </summary>
public class VersionProvider : IVersionProvider
{
    public string Version { get; } = FromInformationalVersion(typeof(VersionProvider).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty);

    /// <summary>
    /// The version without the build metadata the SDK appends to it (the commit, as in 7.4.0+5f2c1e9).
    /// </summary>
    public static string FromInformationalVersion(string informationalVersion)
    {
        var metadataStart = informationalVersion.IndexOf('+');
        return metadataStart < 0 ? informationalVersion : informationalVersion[..metadataStart];
    }
}
