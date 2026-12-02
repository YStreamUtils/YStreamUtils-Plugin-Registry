using System.Text.Json;
using Json.Schema;
using Json.Schema.Generation;
using YStreamUtils.SDK.Plugin;
using YStreamUtils.SDK.Registry;

namespace ci;

public static class Publish
{
    public static async Task ExecuteAsync()
    {
        Console.WriteLine("=== Compiling Plugin Registry ===");

        var projectRoot = Directory.GetCurrentDirectory();
        var pluginsPath = Path.Combine(projectRoot, "plugins");
        var outputDir = Path.Combine(projectRoot, "public");

        var outputPath = Path.Combine(outputDir, "registry.json");
        var schemaOutputPath = Path.Combine(outputDir, "schema.json");

        var registry = new RegistryDistribution
        {
            Name = "YStreamUtils Plugin Registry",
            Description = "The Official YStreamUtils plugin registry.",
            Source = new SourceConfig
            {
                Owner = "YStreamUtils",
                Repository = "YStreamUtils-Plugin-Registry"
            },
            Plugins = []
        };

        if (!Directory.Exists(pluginsPath))
        {
            Console.WriteLine("Compilation Error: 'plugins' folder missing.");
            Environment.Exit(1);
        }

        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, WriteIndented = true };
        List<DiscoveredPlugin> discovered = [];

        try
        {
            discovered = await PluginDiscovery.DiscoverAllAsync(projectRoot);
            foreach (var plugin in discovered)
            {
                if (string.IsNullOrWhiteSpace(plugin.Manifest.Name))
                    throw new Exception("Manifest structure data error: missing name.");

                registry.Plugins.Add(plugin.Manifest);
                Console.WriteLine($"[Bundler] Staged object entry for plugin: {plugin.Manifest.Name} ({plugin.Manifest.Version})");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"COMPILATION ARTIFACT FAILURE: {ex.Message}");
            Environment.Exit(1);
        }
        finally
        {
            foreach (var plugin in discovered)
            {
                plugin.Dispose();
            }
        }

        if (!Directory.Exists(outputDir))
        {
            Directory.CreateDirectory(outputDir);
        }

        try
        {
            var registryJson = JsonSerializer.Serialize(registry, options);
            await File.WriteAllTextAsync(outputPath, registryJson);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"ENCODER SERIALIZATION FAILURE: {ex.Message}");
            Environment.Exit(1);
        }

        try
        {
            var schemaBuilder = new JsonSchemaBuilder();
            var schema = schemaBuilder.FromType<PluginManifest>().Build();

            var schemaJson = JsonSerializer.Serialize(schema, options);
            await File.WriteAllTextAsync(schemaOutputPath, schemaJson);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"SCHEMA SERIALIZATION FAILURE: {ex.Message}");
            Environment.Exit(1);
        }

        Console.WriteLine($"Build Complete! Successfully exported to {outputDir}");
    }
}
