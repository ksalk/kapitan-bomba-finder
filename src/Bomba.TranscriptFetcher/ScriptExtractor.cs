using Bomba.DB;
using Microsoft.EntityFrameworkCore;
using Npgsql;

public class ScriptExtractor(BombaDbContext bombaDb)
{
    public async Task ExtractScriptsForPlaylist(string youtubePlaylistUrl, bool extractOnlyMissing = true, bool showSkipInfo = false)
    {
        var videosMetadata = await YoutubeMetadataDownloader.GetPlaylistVideosAsync(youtubePlaylistUrl);

        foreach (var videoMetadata in videosMetadata)
        {
            await ExtractScript(videoMetadata, extractOnlyMissing, showSkipInfo);
        }

        Console.WriteLine("[MAIN] Script extraction process completed.");

        var allVideoIdsInDb = bombaDb.VideoScripts.Select(vs => vs.VideoId).ToHashSet();
        var missingVideos = videosMetadata.Where(vm => !allVideoIdsInDb.Contains(vm.Id)).ToList();

        if (missingVideos.Count > 0)
        {
            Console.WriteLine($"[MAIN] {missingVideos.Count} videos from the playlist are missing in the database after processing:");
        }

        foreach (var missingVideo in missingVideos)
        {
            Console.WriteLine($"[MAIN] Missing video in DB: {missingVideo}");
        }
    }

    public async Task ExtractScript(YoutubeVideoMetadata videoMetadata, bool extractOnlyMissing = true, bool showSkipInfo = false)
    {
        var existingEntry = await bombaDb.VideoScripts.FirstOrDefaultAsync(vs => vs.VideoId == videoMetadata.Id);
        if (existingEntry != null && extractOnlyMissing)
        {
            if (showSkipInfo)
                Console.WriteLine($"[MAIN] Script already exists for video: {videoMetadata}, skipping...");
            return;
        }

        Console.WriteLine($"[MAIN] Processing video: {videoMetadata}");

        var script = await TryGettingVideoScript(videoMetadata);
        if (script is null)
        {
            Console.WriteLine($"[MAIN] Failed to extract script for video: {videoMetadata}");
            return;
        }

        // Upsert the extracted script in the database
        VideoScript? addedEntry = null;
        if (existingEntry != null)
        {
            ApplyScript(existingEntry, videoMetadata, script);
        }
        else
        {
            addedEntry = new VideoScript();
            ApplyScript(addedEntry, videoMetadata, script);
            bombaDb.VideoScripts.Add(addedEntry);
        }

        try
        {
            await bombaDb.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (addedEntry is not null &&
            ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another ingestion run inserted the same video concurrently; update that row instead
            bombaDb.Entry(addedEntry).State = EntityState.Detached;
            var concurrentEntry = await bombaDb.VideoScripts.FirstAsync(vs => vs.VideoId == videoMetadata.Id);
            ApplyScript(concurrentEntry, videoMetadata, script);
            await bombaDb.SaveChangesAsync();
        }

        Console.WriteLine($"[MAIN] Successfully processed video: {videoMetadata}");
    }

    private static void ApplyScript(VideoScript entry, YoutubeVideoMetadata videoMetadata, ExtractedScript script)
    {
        entry.VideoId = videoMetadata.Id;
        entry.Title = videoMetadata.Title;
        entry.VideoUrl = videoMetadata.Url;
        entry.Transcript = script.Text;
        entry.Segments = script.Segments.ToList();
        entry.ExtractionType = script.ExtractionType;
    }

    private async Task<ExtractedScript?> TryGettingVideoScript(YoutubeVideoMetadata videoMetadata)
    {
        // Try downloading subtitles first, if available
        var downloadedSubtitlePath = await YoutubeDownloader.DownloadSubtitles(videoMetadata.Url);
        if (downloadedSubtitlePath != null)
        {
            var extractedSubtitlesScript = await SubtitlesTranscriber.Transcribe(downloadedSubtitlePath);
            File.Delete(downloadedSubtitlePath);
            return extractedSubtitlesScript;
        }

        Console.WriteLine("[MAIN] No subtitles available, falling back to audio transcription...");

        // Fetch audio from YT
        var audioOutputPath = $"output/audio-{videoMetadata.Id}.wav";
        var audioDownloaded = await YoutubeDownloader.DownloadAudio(videoMetadata.Url, audioOutputPath);
        if (!audioDownloaded)
        {
            Console.WriteLine("[MAIN] Failed to download audio, cannot proceed with transcription.");
            return null;
        }

        // Transcribe audio to text using Whisper.NET
        var extractedScript = await AudioTranscriber.Transcribe(audioOutputPath);
        File.Delete(audioOutputPath);
        return extractedScript;
    }
}