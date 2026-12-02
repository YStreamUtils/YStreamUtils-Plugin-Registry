using ci;
using Octokit;

Console.WriteLine("=== Scanning Registry Pipeline ===");

if (args.Length == 0)
{
    Console.WriteLine("Error: Missing execution flag. Use --verify, --publish, or --release.");
    Environment.Exit(1);
}

var command = args[0];

var githubToken = Environment.GetEnvironmentVariable("GITHUB_TOKEN");
GitHubClient client;

if (!string.IsNullOrWhiteSpace(githubToken))
{
    client = new GitHubClient(new ProductHeaderValue("YStreamUtils-Registry-CI"))
    {
        Credentials = new Credentials(githubToken)
    };
    Console.WriteLine("[CI] Initializing authenticated GitHub API client context.");
}
else
{
    client = new GitHubClient(new ProductHeaderValue("YStreamUtils-Registry-CI"));
    Console.WriteLine("[CI] Initializing unauthenticated GitHub API client context.");
}

switch (command)
{
    case "--verify":
        await Verify.ExecuteAsync();
        break;

    case "--publish":
        await Publish.ExecuteAsync();
        break;

    case "--release":
        await ci.Release.ExecuteAsync(client);
        break;

    default:
        Console.WriteLine($"Unknown action flag: {command}");
        Environment.Exit(1);
        break;
}
