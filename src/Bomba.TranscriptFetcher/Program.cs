using System.Text.Json;
using Bomba.DB;
using Bomba.Embeddings;
using Bomba.TranscriptFetcher;
using Microsoft.Extensions.Configuration;

var configuration = new ConfigurationBuilder()
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
    .AddJsonFile("appsettings.Development.json", optional: true, reloadOnChange: true)
    .Build();

if (args.Length == 0 || args.Any(a => a.StartsWith('-')))
{
    PrintUsage();
    return 1;
}

var targets = ResolveTargets(args);
if (targets.Count == 0)
{
    Console.WriteLine("[MAIN] No ingestion targets found.");
    return 1;
}

var openRouterApiKey = configuration.GetValue<string>("OpenRouterApiKey");

var bombaDb = new BombaDbContext();
await bombaDb.Database.EnsureCreatedAsync();

var scriptExtractor = new ScriptExtractor(bombaDb);
var scriptChunker = new ScriptChunker(bombaDb);
var embeddingService = new OpenRouterEmbeddingService(openRouterApiKey);
var scriptEmbeddingService = new ScriptEmbeddingService(bombaDb, embeddingService);

Console.WriteLine($"[MAIN] Starting ingestion for {targets.Count} target(s)...");

foreach (var target in targets)
{
    if (IsPlaylistUrl(target))
    {
        await scriptExtractor.ExtractScriptsForPlaylist(target);
    }
    else
    {
        var videoMetadata = await YoutubeMetadataDownloader.GetVideoMetadataAsync(target);
        if (videoMetadata is null)
        {
            Console.WriteLine($"[MAIN] Failed to resolve video metadata, skipping: {target}");
            continue;
        }

        await scriptExtractor.ExtractScript(videoMetadata);
    }
}

// Chunking and embedding are driven by DB state, so they also pick up
// anything left unfinished by an earlier interrupted run.
await scriptChunker.GetScriptChunks();
await scriptEmbeddingService.GenerateAndStoreEmbeddingsAsync();

Console.WriteLine("[MAIN] Ingestion completed.");
return 0;

static void PrintUsage()
{
    Console.WriteLine("Usage: Bomba.TranscriptFetcher <video-url | playlist-url | file-with-urls> [...]");
    Console.WriteLine("  video-url      Single YouTube video URL");
    Console.WriteLine("  playlist-url   YouTube playlist URL");
    Console.WriteLine("  file-with-urls Text file with one URL per line (# comments allowed)");
    Console.WriteLine("Each target is ingested through all stages: extract -> chunk -> embed.");
}

static List<string> ResolveTargets(string[] arguments)
{
    var targets = new List<string>();

    foreach (var argument in arguments)
    {
        if (File.Exists(argument))
        {
            foreach (var line in File.ReadLines(argument))
            {
                var trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith('#'))
                    continue;
                targets.Add(trimmed);
            }
        }
        else
        {
            targets.Add(argument.Trim());
        }
    }

    return targets.Distinct().ToList();
}

static bool IsPlaylistUrl(string url)
{
    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        return false;

    return uri.AbsolutePath.StartsWith("/playlist", StringComparison.OrdinalIgnoreCase);
}

async Task ExportBombaDbToJson(string filePath)
{
    var allScripts = bombaDb.VideoScripts.ToList();
    var json = JsonSerializer.Serialize(allScripts, new JsonSerializerOptions { WriteIndented = true });
    await File.WriteAllTextAsync(filePath, json);
}
