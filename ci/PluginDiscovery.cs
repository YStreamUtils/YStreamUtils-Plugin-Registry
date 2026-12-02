using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Xml.Linq;
using YStreamUtils.SDK.Plugin;

namespace ci;

public sealed class DiscoveredPlugin : IDisposable
{
    public required PluginManifest Manifest { get; init; }
    public string? CsprojPath { get; init; }
    public string? CsprojVersion { get; init; }
    public string? ManifestJsonPath { get; init; }
    public string? BuildOutputDir { get; init; }
    public string? PrimaryDllPath { get; init; }

    public string ReleaseVersion =>
        !string.IsNullOrWhiteSpace(Manifest.Version) ? Manifest.Version : (CsprojVersion ?? string.Empty);

    public void Dispose()
    {
        if (!string.IsNullOrEmpty(BuildOutputDir) && Directory.Exists(BuildOutputDir))
        {
            try
            {
                Directory.Delete(BuildOutputDir, recursive: true);
            }
            catch
            {
                // Best-effort cleanup of temp build output.
            }
        }
    }
}

public static class PluginDiscovery
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    /// <summary>
    /// Discovers all plugins under the plugins/ directory.
    /// Builds .csproj plugins to extract PluginManifestAttribute, and falls back to
    /// standalone manifest.json files for folders that do not yet contain a .csproj.
    /// </summary>
    public static async Task<List<DiscoveredPlugin>> DiscoverAllAsync(string projectRoot)
    {
        var pluginsPath = Path.Combine(projectRoot, "plugins");
        if (!Directory.Exists(pluginsPath))
            return [];

        var results = new List<DiscoveredPlugin>();

        var csprojFiles = Directory
            .GetFiles(pluginsPath, "*.csproj", SearchOption.AllDirectories)
            .Where(p => !IsInsideBuildOutput(p))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var csprojDirs = new HashSet<string>(
            csprojFiles.Select(p => Path.GetDirectoryName(p)!),
            StringComparer.OrdinalIgnoreCase);

        foreach (var csproj in csprojFiles)
        {
            results.Add(await LoadFromCsprojAsync(csproj));
        }

        var manifestFiles = Directory
            .GetFiles(pluginsPath, "manifest.json", SearchOption.AllDirectories)
            .Where(p => !IsInsideBuildOutput(p))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        foreach (var manifestPath in manifestFiles)
        {
            var dir = Path.GetDirectoryName(manifestPath)!;
            if (csprojDirs.Contains(dir))
                continue;

            var jsonText = await File.ReadAllTextAsync(manifestPath);
            var manifest = JsonSerializer.Deserialize<PluginManifest>(jsonText, JsonOptions)
                ?? throw new Exception($"Failed to deserialize manifest JSON: {manifestPath}");

            results.Add(new DiscoveredPlugin
            {
                Manifest = manifest,
                ManifestJsonPath = manifestPath
            });
        }

        return results;
    }

    public static string NormalizeVersion(string version) =>
        version.Trim().TrimStart('v', 'V');

    private static bool IsInsideBuildOutput(string path)
    {
        var segments = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return segments.Any(s =>
            string.Equals(s, "bin", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(s, "obj", StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<DiscoveredPlugin> LoadFromCsprojAsync(string csprojPath)
    {
        var (csprojVersion, assemblyName) = ReadCsprojMetadata(csprojPath);
        var tempOutDir = Path.Combine(
            Path.GetTempPath(),
            "ystreamutils-ci",
            $"{Path.GetFileNameWithoutExtension(csprojPath)}-{Guid.NewGuid():N}");

        Directory.CreateDirectory(tempOutDir);

        try
        {
            await RunDotnetPublishAsync(csprojPath, tempOutDir);

            var (manifest, primaryDllPath) = ExtractManifestFromOutput(
                tempOutDir,
                assemblyName ?? Path.GetFileNameWithoutExtension(csprojPath),
                csprojVersion);

            var adjacentManifest = Path.Combine(Path.GetDirectoryName(csprojPath)!, "manifest.json");

            return new DiscoveredPlugin
            {
                Manifest = manifest,
                CsprojPath = csprojPath,
                CsprojVersion = csprojVersion,
                ManifestJsonPath = File.Exists(adjacentManifest) ? adjacentManifest : null,
                BuildOutputDir = tempOutDir,
                PrimaryDllPath = primaryDllPath
            };
        }
        catch
        {
            if (Directory.Exists(tempOutDir))
            {
                try { Directory.Delete(tempOutDir, recursive: true); } catch { /* ignore */ }
            }
            throw;
        }
    }

    private static (string? Version, string? AssemblyName) ReadCsprojMetadata(string csprojPath)
    {
        var doc = XDocument.Load(csprojPath);
        var props = doc.Descendants()
            .Where(e => e.Parent?.Name.LocalName == "PropertyGroup")
            .ToList();

        string? GetProp(string name) =>
            props.FirstOrDefault(e => string.Equals(e.Name.LocalName, name, StringComparison.OrdinalIgnoreCase))
                ?.Value.Trim();

        var version = GetProp("Version") ?? GetProp("VersionPrefix") ?? GetProp("PackageVersion");
        var assemblyName = GetProp("AssemblyName");

        return (string.IsNullOrWhiteSpace(version) ? null : version,
                string.IsNullOrWhiteSpace(assemblyName) ? null : assemblyName);
    }

    private static async Task RunDotnetPublishAsync(string csprojPath, string outputDir)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add("publish");
        psi.ArgumentList.Add(csprojPath);
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("Release");
        psi.ArgumentList.Add("--no-self-contained");
        psi.ArgumentList.Add("-o");
        psi.ArgumentList.Add(outputDir);
        psi.ArgumentList.Add("--nologo");

        using var process = Process.Start(psi)
            ?? throw new Exception($"Failed to start dotnet publish for {csprojPath}");

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();

        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        if (process.ExitCode != 0)
        {
            throw new Exception($"dotnet publish failed for {csprojPath}:\n{stdout}\n{stderr}");
        }
    }

    private static (PluginManifest Manifest, string PrimaryDllPath) ExtractManifestFromOutput(
        string outputDir,
        string expectedAssemblyName,
        string? csprojVersion)
    {
        var candidateDlls = Directory.GetFiles(outputDir, "*.dll", SearchOption.TopDirectoryOnly)
            .OrderByDescending(p => string.Equals(
                Path.GetFileNameWithoutExtension(p),
                expectedAssemblyName,
                StringComparison.OrdinalIgnoreCase))
            .ToList();

        var assemblyByteMap = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var dll in candidateDlls)
        {
            var fileName = Path.GetFileName(dll);
            if (fileName.Contains("YStreamUtils-PluginSDK", StringComparison.OrdinalIgnoreCase))
                continue;

            assemblyByteMap[fileName] = File.ReadAllBytes(dll);
        }

        var loadContext = new AssemblyLoadContext("PluginInspectionContext", isCollectible: true);
        Func<AssemblyLoadContext, AssemblyName, Assembly?> resolver = (context, name) =>
        {
            try
            {
                return AssemblyLoadContext.Default.LoadFromAssemblyName(name);
            }
            catch
            {
                // Fall back to dependencies in the plugin's build output directory.
            }

            var key = $"{name.Name}.dll";
            return assemblyByteMap.TryGetValue(key, out var depBytes)
                ? context.LoadFromStream(new MemoryStream(depBytes))
                : null;
        };

        loadContext.Resolving += resolver;
        try
        {
            foreach (var dllPath in candidateDlls)
            {
                var fileName = Path.GetFileName(dllPath);
                if (!assemblyByteMap.TryGetValue(fileName, out var dllBytes))
                    continue;

                var assembly = loadContext.LoadFromStream(new MemoryStream(dllBytes));
                var attr = assembly.GetCustomAttribute<PluginManifestAttribute>();
                if (attr == null)
                    continue;

                var manifest = attr.ToManifest();
                if (string.IsNullOrWhiteSpace(manifest.Version) && !string.IsNullOrWhiteSpace(csprojVersion))
                {
                    manifest = new PluginManifest
                    {
                        Name = manifest.Name,
                        Version = csprojVersion,
                        Permissions = manifest.Permissions,
                        Authors = manifest.Authors,
                        Source = manifest.Source,
                        Documentation = manifest.Documentation
                    };
                }

                return (manifest, dllPath);
            }

            throw new Exception(
                $"No assembly in '{outputDir}' declared [assembly: PluginManifestAttribute].");
        }
        finally
        {
            loadContext.Resolving -= resolver;
            loadContext.Unload();
        }
    }
}
