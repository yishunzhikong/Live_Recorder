using System.Globalization;

namespace LiveRecorder.Core;

/// <summary>同一 yt-dlp 网页中选中的两个独立媒体轨道。</summary>
/// <param name="Video">选中的视频轨道。</param>
/// <param name="Audio">选中的音频轨道。</param>
public sealed record WebVideoTrackPair(WebVideoLink Video, WebVideoLink Audio)
{
    /// <summary>有任一轨道为直播时，整组按直播处理。</summary>
    public bool IsLive => Video.IsLive || Audio.IsLive;
}

public sealed partial class MediaService
{
    /// <summary>用 Matroska 管道把独立音视频原码交给预览播放器。</summary>
    /// <param name="tracks">选中的音视频轨道。</param>
    /// <param name="token">用于停止预览的令牌。</param>
    /// <returns>播放器读取的 Matroska 流。</returns>
    public PreviewStream OpenWebTrackPreview(WebVideoTrackPair tracks, CancellationToken token)
    {
        var start = ToolProcess.CreateStartInfo(ToolProcess.RequireExecutable(ffmpeg, "FFmpeg"), cacheDirectory);
        string[] arguments = ["-hide_banner", "-loglevel", "warning", "-nostdin", .. WebTrackInputs(tracks, pace: !tracks.IsLive),
            .. MapWebTracks(tracks), "-c", "copy", "-f", "matroska", "-cluster_time_limit", "500", "-flush_packets", "1", "pipe:1"];
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        return PreviewStream.Start(start, "FFmpeg 无法合并所选音视频供预览。", token, debug);
    }

    /// <summary>下载选中的独立音视频轨道并原码封装为一个 MKV 文件。</summary>
    /// <param name="tracks">选中的音视频轨道。</param>
    /// <param name="directory">成品目录。</param>
    /// <param name="progress">可选的进度接收方。</param>
    /// <param name="token">用于取消下载的令牌。</param>
    /// <returns>发布后的 MKV 文件路径。</returns>
    public Task<string> DownloadWebTracksAsync(WebVideoTrackPair tracks, string directory, IProgress<MediaProgress>? progress,
        CancellationToken token) =>
        WriteMediaAsync(NewOutput(directory, "video", ".mkv", tracks.Video.Title), WebTrackInputs(tracks, pace: false),
            ["-c", "copy"], "matroska", progress, token, mapping: MapWebTracks(tracks));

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
        RecordSessionAsync(WebTrackInputs(tracks, pace: !tracks.IsLive), null, tracks.IsLive, directory, options, progress,
            token, events, null, title: tracks.Video.Title, webTrackMapping: MapWebTracks(tracks));

    private static string[] WebTrackInputs(WebVideoTrackPair tracks, bool pace)
    {
        string[] rate = pace ? ["-re"] : [];
        return [.. rate, .. NetworkInput(ParseSource(tracks.Video.Url), headers: tracks.Video.Headers),
            .. rate, .. NetworkInput(ParseSource(tracks.Audio.Url), headers: tracks.Audio.Headers)];
    }

    private static string[] MapWebTracks(WebVideoTrackPair tracks) =>
        ["-map", StreamSpecifier(tracks.Video, 0, "V:0"), "-map", StreamSpecifier(tracks.Audio, 1, "a:0"), "-sn", "-dn"];

    private static string StreamSpecifier(WebVideoLink track, int input, string type) =>
        FormattableString.Invariant($"{input}:{track.ManifestStreamIndex?.ToString(CultureInfo.InvariantCulture) ?? type}");
}
