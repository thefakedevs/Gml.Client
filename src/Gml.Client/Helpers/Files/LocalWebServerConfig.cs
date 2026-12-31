using System.IO;
using Gml.Dto.Profile;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Gml.Client.Helpers.Files;

// KubeJS rotates its local auth value. Use the manifest as a first-run/repair template only.
internal static class LocalWebServerConfig
{
    internal static bool ShouldKeep(ProfileReadInfoDto profile, string root, string path)
    {
        if (profile.ProfileName != "SVO-Trigger" ||
            !NativeLibrarySecurity.PathComparer.Equals(Path.GetFileName(path), "web_server.json"))
            return false;

        var expected = Path.Combine("game data", "SVO-Trigger");
        if (!NativeLibrarySecurity.PathComparer.Equals(
                SystemIoProcedures.NormalizePath(profile.ReleativePath).TrimEnd(Path.DirectorySeparatorChar), expected) ||
            !NativeLibrarySecurity.PathComparer.Equals(Path.GetRelativePath(root, path),
                Path.Combine(expected, "kubejs", "config", "web_server.json")))
            return false;

        var info = new FileInfo(path);
        if (!info.Exists || info.Length is 0 or > 65536) return false;
        try
        {
            var json = JObject.Parse(File.ReadAllText(path),
                new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            return json["enabled"]?.Type == JTokenType.Boolean &&
                   json["port"]?.Type == JTokenType.Integer &&
                   int.TryParse(json["port"]!.ToString(), out var port) && port is >= 0 and <= 65535 &&
                   json["public_address"]?.Type == JTokenType.String &&
                   json["auth"]?.Type == JTokenType.String &&
                   !string.IsNullOrWhiteSpace(json.Value<string>("auth"));
        }
        catch (JsonException)
        {
            // Parser messages can contain credentials. Never forward them to diagnostics.
            return false;
        }
    }
}
