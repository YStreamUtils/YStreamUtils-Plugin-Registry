using System.IO.Compression;
using Octokit;

namespace ci;

public static class Release
{
    public static async Task ExecuteAsync(GitHubClient client)
    {
        Console.WriteLine("=== Publishing Plugin Releases ===");

        if (client.Credentials == Credentials.Anonymous)
        {
            Console.WriteLine("Error: GITHUB_TOKEN is required to create plugin releases.");
            Environment.Exit(1);
        }

        var repoSlug = Environment.GetEnvironmentVariable("GITHUB_REPOSITORY");
        if (string.IsNullOrWhiteSpace(repoSlug))
            repoSlug = "YStreamUtils/YStreamUtils-Plugin-Registry";

        var slugParts = repoSlug.Split('/', 2);
        if (slugParts.Length != 2)
        {
            Console.WriteLine($"Error: Invalid GITHUB_REPOSITORY value '{repoSlug}'.");
            Environment.Exit(1);
        }

        var owner = slugParts[0];
        var repo = slugParts[1];
        var commitSha = Environment.GetEnvironmentVariable("GITHUB_SHA");

        var projectRoot = Directory.GetCurrentDirectory();
        List<DiscoveredPlugin> plugins = [];

        try
        {
            plugins = await PluginDiscovery.DiscoverAllAsync(projectRoot);
            var buildablePlugins = plugins.Where(p => p.CsprojPath != null).ToList();

            if (buildablePlugins.Count == 0)
            {
                Console.WriteLine("No .csproj plugins found under plugins/. Nothing to release.");
                return;
            }

            foreach (var plugin in buildablePlugins)
            {
                var name = plugin.Manifest.Name;
                var version = plugin.ReleaseVersion;
                var tag = $"{name}@{version}";

                if (await ReleaseExistsAsync(client, owner, repo, tag))
                {
                    Console.WriteLine($"[Skip] Release '{tag}' already exists.");
                    continue;
                }

                Console.WriteLine($"[Release] Creating '{tag}'...");

                var newRelease = new NewRelease(tag)
                {
                    Name = $"{name} {version}",
                    Body = $"Automated release for `{name}` (`{version}`).",
                    Draft = false,
                    Prerelease = false
                };

                if (!string.IsNullOrWhiteSpace(commitSha))
                {
                    newRelease.TargetCommitish = commitSha;
                }

                var created = await client.Repository.Release.Create(owner, repo, newRelease);

                var zipPath = Path.Combine(Path.GetTempPath(), $"{name}-{Guid.NewGuid():N}.zip");
                try
                {
                    CreatePluginZip(plugin.BuildOutputDir!, zipPath);

                    await using (var zipStream = File.OpenRead(zipPath))
                    {
                        var zipUpload = new ReleaseAssetUpload
                        {
                            FileName = $"{name}.zip",
                            ContentType = "application/zip",
                            RawData = zipStream
                        };
                        await client.Repository.Release.UploadAsset(created, zipUpload);
                    }

                    if (!string.IsNullOrEmpty(plugin.PrimaryDllPath) && File.Exists(plugin.PrimaryDllPath))
                    {
                        await using var dllStream = File.OpenRead(plugin.PrimaryDllPath);
                        var dllUpload = new ReleaseAssetUpload
                        {
                            FileName = $"{name}.dll",
                            ContentType = "application/octet-stream",
                            RawData = dllStream
                        };
                        await client.Repository.Release.UploadAsset(created, dllUpload);
                    }

                    Console.WriteLine($"[Release] Published '{tag}' with {name}.zip and {name}.dll.");
                }
                finally
                {
                    if (File.Exists(zipPath))
                    {
                        try { File.Delete(zipPath); } catch { /* ignore */ }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"RELEASE PIPELINE FAILURE: {ex.Message}");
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

    private static void CreatePluginZip(string sourceDir, string zipPath)
    {
        using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var fileName = Path.GetFileName(file);
            if (fileName.Contains("YStreamUtils-PluginSDK", StringComparison.OrdinalIgnoreCase))
                continue;

            var entryName = Path.GetRelativePath(sourceDir, file).Replace('\\', '/');
            archive.CreateEntryFromFile(file, entryName, CompressionLevel.Optimal);
        }
    }

    private static async Task<bool> ReleaseExistsAsync(GitHubClient client, string owner, string repo, string tag)
    {
        try
        {
            await client.Repository.Release.Get(owner, repo, tag);
            return true;
        }
        catch (NotFoundException)
        {
            return false;
        }
    }
}
