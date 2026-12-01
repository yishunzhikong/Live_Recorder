using System.Globalization;

namespace LiveRecorder.Core;

/// <summary>同一 yt-dlp 网页中选中的两个独立媒体轨道。</summary>
/// <param name="Video">选中的视频轨道。</param>
/// <param name="Audio">选中的音频轨道。</param>
public sealed record WebVideoTrackPair(WebVideoLink Video, WebVideoLink Audio)
{
    /// <summary>有任一轨道为直播时，整组按直播处理。</summary>
    public bool IsLive => Video.IsLive || Audio.IsLive;

    /// <summary>是否可由 yt-dlp 按两个已选格式使用点播下载流程。</summary>
    public bool CanDownloadVod => !IsLive &&
        !string.IsNullOrWhiteSpace(Video.FormatId) && !string.IsNullOrWhiteSpace(Audio.FormatId);
}

public sealed partial class MediaService
{
    /// <summary>把独立音视频原码封装为可边读边播的管道。</summary>
    /// <param name="tracks">选中的音视频轨道。</param>
    /// <param name="token">用于停止预览的令牌。</param>
    /// <param name="startMilliseconds">点播从媒体时间轴上开始播放的位置。</param>
    /// <returns>播放器读取的 Matroska 流。</returns>
    public PreviewStream OpenWebTrackPreview(WebVideoTrackPair tracks, CancellationToken token, long startMilliseconds = 0)
    {
        var start = ToolProcess.CreateStartInfo(ToolProcess.RequireExecutable(ffmpeg, "FFmpeg"), cacheDirectory);
        string[] position = !tracks.IsLive && startMilliseconds > 0
            ? ["-ss", (startMilliseconds / 1000m).ToString(CultureInfo.InvariantCulture)] : [];
        string[] probe = tracks.IsLive ? [] : ["-analyzeduration", "1000000"];
        // 点播允许先填充起播缓存，再以略高于实时的速度读取，防止管道过快推进 VLC 的播放时钟。
        string[] pacing = tracks.IsLive ? [] : ["-readrate", "1.15", "-readrate_initial_burst", "2"];
        string[] inputOptions = ["-thread_queue_size", "256", .. probe, .. position, .. pacing];
        string[] arguments = ["-hide_banner", "-loglevel", "warning", "-nostdin", .. WebTrackInputs(tracks, inputOptions),
            .. MapWebTracks(tracks), "-c", "copy", "-avoid_negative_ts", "make_zero", "-f", "matroska",
            "-live", "1", "-cluster_time_limit", "500", "-flush_packets", "1", "pipe:1"];
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        return PreviewStream.Start(start, "FFmpeg 无法合并所选音视频供预览。", token, debug);
    }

    /// <summary>下载选中的独立音视频轨道并原码封装为一个 MKV 文件。</summary>
    /// <param name="tracks">选中的音视频轨道。</param>
    /// <param name="directory">成品目录。</param>
    /// <param name="progress">可选的进度接收方。</param>
    /// <param name="token">用于取消下载的令牌。</param>
    /// <param name="analyzer">可用于按格式重新提取并下载点播轨道的 yt-dlp 服务。</param>
    /// <returns>发布后的 MKV 文件路径。</returns>
    public Task<string> DownloadWebTracksAsync(WebVideoTrackPair tracks, string directory, IProgress<MediaProgress>? progress,
        CancellationToken token, WebVideoAnalyzer? analyzer = null)
    {
        if (tracks.CanDownloadVod && analyzer is not null)
            return DownloadVodAsync(tracks, directory, analyzer, progress, token);

        return WriteMediaAsync(NewOutput(directory, "video", ".mkv", tracks.Video.Title), WebTrackInputs(tracks, []),
            ["-c", "copy"], "matroska", progress, token, mapping: MapWebTracks(tracks));
    }

    private async Task<string> DownloadVodAsync(WebVideoTrackPair tracks, string directory, WebVideoAnalyzer analyzer,
        IProgress<MediaProgress>? progress, CancellationToken token)
    {
        DirectoryInfo staging = Directory.CreateDirectory(Path.Combine(cacheDirectory, $"web-video-{Guid.NewGuid():N}"));
        bool preserve = false;
        try
        {
            string file = await analyzer.DownloadVodTracksAsync(tracks, staging.FullName, ffmpeg, progress, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return MediaOutput.Publish(file, directory, OutputName("video", DateTime.Now, tracks.Video.Title), ".mkv");
        }
        catch (MediaPublishException) { preserve = true; throw; }
        finally
        {
            if (!preserve)
            {
                try { staging.Delete(recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { debug?.Write("Download", $"无法清理点播缓存目录 · 错误类型={ex.GetType().Name}。"); }
            }
        }
    }

    /// <summary>将选中的独立音视频原码写入同一组 Matroska 录制分片。</summary>
    /// <param name="tracks">选中的音视频轨道。</param>
    /// <param name="directory">分片目录的父目录。</param>
    /// <param name="options">录制分片和重连选项。</param>
    /// <param name="progress">可选的进度接收方。</param>
    /// <param name="token">用于停止录制的令牌。</param>
    /// <param name="events">可选的断流和恢复事件。</param>
    /// <returns>已经保存的录制分片目录。</returns>
    public Task<RecordingResult> RecordWebTracksAsync(WebVideoTrackPair tracks, string directory, RecordingOptions options,
        IProgress<MediaProgress>? progress, CancellationToken token, IProgress<RecordingEvent>? events = null) =>
        RecordSessionAsync(WebTrackInputs(tracks, tracks.IsLive ? [] : ["-re"]), null, tracks.IsLive, directory, options, progress,
            token, events, null, title: tracks.Video.Title, webTrackMapping: MapWebTracks(tracks));

    private static string[] WebTrackInputs(WebVideoTrackPair tracks, string[] options) =>
        [.. options, .. NetworkInput(ParseSource(tracks.Video.Url), headers: tracks.Video.Headers),
            .. options, .. NetworkInput(ParseSource(tracks.Audio.Url), headers: tracks.Audio.Headers)];

    private static string[] MapWebTracks(WebVideoTrackPair tracks) =>
        ["-map", StreamSpecifier(tracks.Video, 0, "V:0"), "-map", StreamSpecifier(tracks.Audio, 1, "a:0"), "-sn", "-dn"];

    private static string StreamSpecifier(WebVideoLink track, int input, string type) =>
        FormattableString.Invariant($"{input}:{track.ManifestStreamIndex?.ToString(CultureInfo.InvariantCulture) ?? type}");
}
