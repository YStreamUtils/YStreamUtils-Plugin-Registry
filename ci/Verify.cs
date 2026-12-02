using System.Text.Json;
using YStreamUtils.SDK.Plugin;

namespace ci;

public static class Verify
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static async Task ExecuteAsync()
    {
        var projectRoot = Directory.GetCurrentDirectory();
        List<DiscoveredPlugin> plugins = [];

        try
        {
            plugins = await PluginDiscovery.DiscoverAllAsync(projectRoot);
            if (plugins.Count == 0)
            {
                Console.WriteLine("No plugins found under plugins/. Nothing to verify.");
                return;
            }

            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var plugin in plugins)
            {
                var manifest = plugin.Manifest;

                if (string.IsNullOrWhiteSpace(manifest.Name))
                    throw new Exception("Plugin manifest is missing a 'Name'.");

                if (!seenNames.Add(manifest.Name))
                    throw new Exception($"Duplicate plugin name detected: '{manifest.Name}'.");

                if (string.IsNullOrWhiteSpace(manifest.Version))
                    throw new Exception($"Plugin '{manifest.Name}' is missing a 'Version'.");

                if (!Version.TryParse(PluginDiscovery.NormalizeVersion(manifest.Version), out _))
                    throw new Exception($"Plugin '{manifest.Name}' has invalid version '{manifest.Version}'.");

                if (plugin.CsprojPath != null && !string.IsNullOrWhiteSpace(plugin.CsprojVersion))
                {
                    var csprojVer = PluginDiscovery.NormalizeVersion(plugin.CsprojVersion);
                    var attrVer = PluginDiscovery.NormalizeVersion(manifest.Version);
                    if (!string.Equals(csprojVer, attrVer, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new Exception(
                            $"Version mismatch for '{manifest.Name}': .csproj Version ('{plugin.CsprojVersion}') does not match PluginManifestAttribute ('{manifest.Version}').");
                    }
                }

                if (plugin.CsprojPath != null && plugin.ManifestJsonPath != null)
                {
                    var jsonText = await File.ReadAllTextAsync(plugin.ManifestJsonPath);
                    var jsonManifest = JsonSerializer.Deserialize<PluginManifest>(jsonText, JsonOptions);
                    if (jsonManifest != null)
                    {
                        if (!string.Equals(jsonManifest.Name, manifest.Name, StringComparison.OrdinalIgnoreCase))
                            throw new Exception($"Name mismatch for '{manifest.Name}': manifest.json has '{jsonManifest.Name}'.");

                        if (!string.Equals(
                                PluginDiscovery.NormalizeVersion(jsonManifest.Version),
                                PluginDiscovery.NormalizeVersion(manifest.Version),
                                StringComparison.OrdinalIgnoreCase))
                        {
                            throw new Exception(
                                $"Version mismatch for '{manifest.Name}': manifest.json ('{jsonManifest.Version}') does not match assembly ('{manifest.Version}').");
                        }
                    }
                }

                var sourceKind = plugin.CsprojPath != null ? "csproj" : "manifest.json";
                Console.WriteLine($"PASS: Verified {manifest.Name} ({manifest.Version}) [{sourceKind}]");
            }

            Console.WriteLine("\n=== Validation Succeeded: All plugins approved. ===");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"\nREJECTED BY AUTOMATION PIPELINE: {ex.Message}");
            Environment.Exit(1);
        }
        finally
        {
            foreach (var plugin in plugins)
            {
                plugin.Dispose();
            }
        }
    }
}
