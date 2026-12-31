using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Gml.Dto.Profile;

namespace Gml.Client.Helpers.Files;

// See GENERATED-FILES.md. No trust is inferred from filenames, .input files or the local cache.
internal static class GeneratedExecutables
{
    private const string Root = "game data/SVO-Trigger/";
    private const string Natives = "client/neoforge-21.1.268/natives/";
    private const string Flashback = "mods/SVO-Flashback-1.21.1-0.39.10-svo-optional-mod.jar";
    private const string FlashbackHash = "7b2c04c814001bed4accfccafe44b7e5a9ceb30d";

    // Source paths and SHA-1 are bound to verified manifest entries. Output SHA-256 is independent.
    private static readonly (string Source, string SourceHash, string Output, string Digest)[] Rules =
    [
        (Flashback, FlashbackHash,
            ".cache/connector/temp/Flashback-0.39.10-for-MC1.21.1$lattice-1.3.1.jar",
            "f897006b9ee61fc7728338dbce03ce3ba20ece53ca7f431c0bf656ffa00426f2"),
        (Flashback, FlashbackHash,
            ".cache/connector/temp/Flashback-0.39.10-for-MC1.21.1$mixinconstraints-1.0.8.jar",
            "b5bb9bcc8a7d1c5d4f49d8ad66cbb4f0e4240ab7fe7366db5f75046c938a2bd4"),
        (Flashback, FlashbackHash,
            ".cache/connector/temp/Flashback-0.39.10-for-MC1.21.1$mixinsquared-fabric-0.3.7-beta.1.jar",
            "a107966c0ffae89647da33a94b1adbdbb8a2db89642a5853b69e422247638a0b"),
        (Flashback, FlashbackHash,
            Natives + "lwjgl_nfd.dll",
            "5429853c1eecb9b2fc3eeb2f9ab340bbca09525c41e9ce97513ec36a32e0d650"),
        ("libraries/windows/64/org/lwjgl/lwjgl-opengl/3.3.3/lwjgl-opengl-3.3.3-natives-windows.jar",
            "e6c1eec8be8a71951b830a4d69efc01c6531900c",
            Natives + "lwjgl_opengl.dll",
            "fe200dc96ab31237a52facd6345d31f9740ef16dd411e5f9be014eaa30f89fb6"),
        ("libraries/windows/64/org/lwjgl/lwjgl-openal/3.3.3/lwjgl-openal-3.3.3-natives-windows.jar",
            "cf83862ae95d98496b26915024c7e666d8ab1c8f",
            Natives + "OpenAL.dll",
            "0630aa42492f78126da1c4d99769632e03c55b2e63b050efe7e3005e07e3e6fc"),
        ("libraries/windows/64/org/lwjgl/lwjgl-freetype/3.3.3/lwjgl-freetype-3.3.3-natives-windows.jar",
            "81091b006dbb43fab04c8c638e9ac87c51b4096d",
            Natives + "freetype.dll",
            "c0b73302f4d4f7ea372be946011daa77521304c00d96936742fd65fb18c34fc4"),
        ("libraries/windows/64/org/lwjgl/lwjgl-jemalloc/3.3.3/lwjgl-jemalloc-3.3.3-natives-windows.jar",
            "426222fc027602a5f21b9c0fe79cde6a4c7a011f",
            Natives + "jemalloc.dll",
            "9abf0095066ebab37b78968e11370a8078313e48cb5be8eda01f67623c6a6248"),
        ("libraries/windows/64/org/lwjgl/lwjgl/3.3.3/lwjgl-3.3.3-natives-windows.jar",
            "a5ed18a2b82fc91b81f40d717cb1f64c9dcb0540",
            Natives + "lwjgl.dll",
            "a39adf52947fafd954c2a86ce031abb8c59825f7ee50337ac8c41e4280abe82d"),
        ("libraries/windows/64/org/lwjgl/lwjgl-glfw/3.3.3/lwjgl-glfw-3.3.3-natives-windows.jar",
            "e449e28b4891fc423c54c85fbc5bb0b9efece67a",
            Natives + "glfw.dll",
            "affa7e54eb0dedce4a5721c327c1a16035edbbd039cd402e08107d6d2d55eb1a"),
        ("libraries/windows/64/org/lwjgl/lwjgl-stb/3.3.3/lwjgl-stb-3.3.3-natives-windows.jar",
            "1d9facdf6541de114b0f963be33505b7679c78cb",
            Natives + "lwjgl_stb.dll",
            "de03f38f8c7471b4924aa8bdf8724c181d1a7c20428dbce2ed301877e1d387e4"),
        ("libraries/windows/64/net/java/dev/jna/jna/5.14.0/jna-5.14.0.jar",
            "67bf3eaea4f0718cb376a181a629e5f88fa1c9dd",
            Natives + "jna.dll",
            "69c45175ecfd25af023f96ac0bb2c45e6a95e3ba8a5a50ee7969ccab14825c44"),
        // Operator-approved remapped outputs for Connector 2.0.0-beta.17+1.21.1, client.
        (Flashback, FlashbackHash,
            ".cache/connector/Flashback-0.39.10-for-MC1.21.1$lattice-1.3.1_mapped_moj_1.21.1.jar",
            "4f0ace47f1e5882d5c03385bcde0ff94b9519febec35a53ed5c3a97adc788743"),
        (Flashback, FlashbackHash,
            ".cache/connector/Flashback-0.39.10-for-MC1.21.1$mixinconstraints-1.0.8_mapped_moj_1.21.1.jar",
            "e40395265122144a611c3885d3b8524530450fea1f9a0b02826ce46b24d3fcff"),
        (Flashback, FlashbackHash,
            ".cache/connector/Flashback-0.39.10-for-MC1.21.1$mixinsquared-fabric-0.3.7-beta.1_mapped_moj_1.21.1.jar",
            "c6c73bda6f466fea0b01711ae68e774d120fc3ff8adf7b2386990d5c2b544b1e"),
        (Flashback, FlashbackHash,
            ".cache/connector/Flashback-0.39.10-for-MC1.21.1_mapped_moj_1.21.1.jar",
            "0869c21fef34d66375521e4e8b5f4deec318a56d6a86adaba752c02da52eafc8"),
    ];

    internal static void AcceptVerified(ProfileReadInfoDto profile, Dictionary<string, string> sources,
        IEnumerable<string> candidates, Func<string, string> sha256, Action<string> accept)
    {
        if (profile.ProfileName != "SVO-Trigger" || profile.ClientVersion != "1.21.1" ||
            profile.LaunchVersion != "neoforge-21.1.268" ||
            !NativeLibrarySecurity.PathComparer.Equals(
                SystemIoProcedures.NormalizePath(profile.ReleativePath).Replace('\\', '/').TrimEnd('/') + "/", Root))
            return;

        foreach (var key in candidates.ToArray())
        {
            var path = key.Replace('\\', '/');
            if (!path.StartsWith(Root, NativeLibrarySecurity.PathComparison)) continue;
            var output = path.Substring(Root.Length);
            // JNA assigns a random numeric suffix. Only this exact directory and DLL payload are accepted.
            if (output.StartsWith(Natives, NativeLibrarySecurity.PathComparison) &&
                Regex.IsMatch(output.Substring(Natives.Length), @"\Ajna[0-9]{1,20}\.dll\z"))
                output = Natives + "jna.dll";
            else if (output.Equals(Natives + "jna.dll", NativeLibrarySecurity.PathComparison)) continue;

            foreach (var rule in Rules)
            {
                if (!output.Equals(rule.Output, NativeLibrarySecurity.PathComparison) ||
                    !sources.TryGetValue(Root + rule.Source, out var actual) ||
                    !rule.SourceHash.Equals(actual, StringComparison.OrdinalIgnoreCase)) continue;
                if (rule.Digest.Equals(sha256(key), StringComparison.OrdinalIgnoreCase)) accept(key);
                break;
            }
        }
    }
}
