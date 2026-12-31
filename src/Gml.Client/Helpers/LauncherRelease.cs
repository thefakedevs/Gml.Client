using System.Text.RegularExpressions;
using GmlCore.Interfaces.Storage;

namespace Gml.Client.Helpers;

internal sealed class LauncherRelease : IVersionFile
{
    public object Clone() => MemberwiseClone();
    public string Version { get; set; } = "";
    public string Guid { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string? Sha256 { get; set; }
    public bool HasDigest => Sha256 != null && Regex.IsMatch(Sha256, @"\A[0-9a-fA-F]{64}\z");
}
