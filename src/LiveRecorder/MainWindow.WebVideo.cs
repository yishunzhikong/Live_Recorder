using LiveRecorder.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LiveRecorder;

// 管理直播和 yt-dlp 模式切换、网页格式列表以及音频下载。
public sealed partial class MainWindow
{
    private enum AppMode { Live, WebVideo }

    private WebVideoAnalyzer _webAnalyzer;
    private AppMode _mode;
    private bool _loadingCookieFile;
    private bool _updatingWebFormats;
    private int _preferredWebAudioIndex;
    private string? _cookieFileError;

    /// <summary>返回当前启用的 Cookie 来源，关闭时为空。</summary>
    private string? WebCookieSource => WebCookiesCheckBox.IsChecked == true
        ? (WebCookieBrowserBox.SelectedItem as ComboBoxItem)?.Tag as string
        : null;
    // 两个模式分别保留状态区内容，切换时恢复对应的提示。
    private readonly (string Title, string Detail)[] _modeStatus =
    [
        ("就绪", "粘贴媒体链接，或选择要处理的本地文件。"),
        ("就绪", "在左侧输入网页视频链接，分析后可使用右侧预览。")
    ];

    private void Mode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ModeBox.SelectedIndex < 0 || (AppMode)ModeBox.SelectedIndex == _mode)
            return;

        _modeStatus[(int)_mode] = MediaPane.Status;
        _mode = (AppMode)ModeBox.SelectedIndex;
        SourceBox.Visibility = _mode == AppMode.Live ? Visibility.Visible : Visibility.Collapsed;
        WebSettings.Visibility = _mode == AppMode.WebVideo ? Visibility.Visible : Visibility.Collapsed;
        var status = _modeStatus[(int)_mode];
        MediaPane.SetStatus(status.Title, status.Detail, LogLevel.Debug);

        PublishMediaSource();
    }

    /// <summary>将直播输入或 yt-dlp 所选直链发布给右栏。</summary>
    private void PublishMediaSource()
    {
        if (MediaPane is null || SourceBox is null)
            return;
        string idle = _mode == AppMode.Live ? "选择预览链接或打开本地视频。" : "在左侧选择解析出的媒体直链，或打开本地视频。";
        try
        {
            var video = WebVideoFormatBox?.SelectedItem as WebVideoLink;
            var audio = WebAudioFormatBox?.SelectedItem as WebVideoLink;
            WebVideoLink? format = _mode == AppMode.WebVideo ? video ?? audio : null;
            WebVideoTrackPair? pair = _mode == AppMode.WebVideo && video is { VideoOnly: true } && audio is not null
                ? new(video, audio) : null;
            string address = _mode == AppMode.Live ? SourceBox.Text :
                format?.Url ?? throw new ArgumentException("请先在左侧分析网页链接并选择媒体格式。");
            var input = new MediaPanel.Input(MediaService.ParseSource(address), format, pair);
            if (_mode == AppMode.WebVideo)
                WebLinkBox.Text = input.DirectLinks;
            MediaPane.SetSource(input, "", idle);
        }
        catch (ArgumentException ex)
        {
            if (_mode == AppMode.WebVideo)
                WebLinkBox.Text = "";
            MediaPane.SetSource(null, ex.Message, idle);
        }
    }

    private void WebSource_TextChanged(object sender, TextChangedEventArgs e) => ResetWebAnalysis();

    /// <summary>切换 Cookie 来源时读取已保存的文件并清除旧解析结果。</summary>
    private void WebCookieSourceChanged()
    {
        if (WebCookieSource == "file")
        {
            _loadingCookieFile = true;
            try
            {
                WebCookieFileBox.Text = File.ReadAllText(PortableStorage.CookieFile);
                SetCookieFileError(null);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                WebCookieFileBox.Text = "";
                SetCookieFileError(null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                SetCookieFileError("无法读取 config/cookies.txt。请检查程序目录的访问权限。");
            }
            finally { _loadingCookieFile = false; }
        }
        ResetWebAnalysis();
    }

    /// <summary>编辑 Cookie 时保存文本，同时使旧的媒体链接失效。</summary>
    /// <param name="sender">Cookie 编辑框。</param>
    /// <param name="e">文本变更事件。</param>
    private void WebCookieFile_TextChanging(TextBox sender, TextBoxTextChangingEventArgs e)
    {
        if (_loadingCookieFile || WebCookieSource != "file")
            return;
        try
        {
            PortableStorage.SaveCookieFile(sender.Text);
            SetCookieFileError(null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetCookieFileError("无法保存 config/cookies.txt。请检查程序目录的写入权限。");
        }
        ResetWebAnalysis();
    }

    /// <summary>在编辑框下方显示 Cookie 文件错误。</summary>
    /// <param name="message">错误提示。为空时隐藏提示。</param>
    private void SetCookieFileError(string? message)
    {
        _cookieFileError = message;
        WebCookieFileStatus.Text = message ?? "";
        WebCookieFileStatus.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>在网页地址或 Cookie 选项变化后清空旧的解析结果。</summary>
    private void ResetWebAnalysis()
    {
        if (WebAudioFormatBox is null || WebLinkBox is null || MediaPane is null)
            return;
        SetWebFormats([]);
        WebVideoTitle.Text = "";
    }

    private async void AnalyzeWeb_Click(object sender, RoutedEventArgs e) => await MediaPane.RunAsync("分析中", async token =>
    {
        SetWebFormats([]);
        WebVideoTitle.Text = "正在分析网页…";
        MediaPane.SetStatus("分析中", "正在识别网页中的视频格式…", LogLevel.Debug);
        try
        {
            string? cookieSource = WebCookieSource;
            bool useCookieFile = cookieSource == "file";
            if (useCookieFile && (_cookieFileError is not null || string.IsNullOrWhiteSpace(WebCookieFileBox.Text)))
                throw new InvalidOperationException(_cookieFileError ?? "请先粘贴 Netscape 格式的 cookies.txt 内容。");
            WebVideoAnalysis result = await _webAnalyzer.AnalyzeAsync(WebSourceBox.Text, token,
                cookieBrowser: useCookieFile ? null : cookieSource,
                cookieFile: useCookieFile ? PortableStorage.CookieFile : null);
            WebVideoTitle.Text = result.Title;
            SetWebFormats(result.Links);
            string detail = $"找到 {result.Links.Count} 条媒体直链。点击右侧「预览链接」播放所选格式。";
            if (result.YoutubeChallengeFailed)
                detail += " yt-dlp 未能完成 YouTube 播放器校验，部分格式或取流速度可能受限。";
            MediaPane.SetStatus("分析完成", detail, result.YoutubeChallengeFailed ? LogLevel.Warning : LogLevel.Information);
        }
        catch
        {
            WebVideoTitle.Text = "分析网页后可在这里选择并复制媒体直链。";
            throw;
        }
    });

    private void WebFormat_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingWebFormats || MediaPane is null || WebLinkBox is null)
            return;
        if (ReferenceEquals(sender, WebAudioFormatBox) && WebAudioFormatBox.SelectedIndex >= 0)
            _preferredWebAudioIndex = WebAudioFormatBox.SelectedIndex;
        UpdateWebActions(!MediaPane.IsBusy);
        PublishMediaSource();
    }

    /// <summary>按媒体轨道拆分解析结果。有独立音轨时优先选择可配对的视频格式。</summary>
    /// <param name="links">yt-dlp 返回的可用格式列表。</param>
    private void SetWebFormats(IReadOnlyList<WebVideoLink> links)
    {
        WebVideoLink[] video = links.Where(link => !link.AudioOnly).ToArray();
        WebVideoLink[] audio = links.Where(link => link.AudioOnly).ToArray();
        _updatingWebFormats = true;
        try
        {
            WebVideoFormatBox.ItemsSource = video;
            WebAudioFormatBox.ItemsSource = audio;
            _preferredWebAudioIndex = 0;
            int splitVideo = audio.Length > 0 ? Array.FindIndex(video, link => link.VideoOnly) : -1;
            WebVideoFormatBox.SelectedIndex = video.Length == 0 ? -1 : Math.Max(0, splitVideo);
        }
        finally { _updatingWebFormats = false; }
        UpdateWebActions(!MediaPane.IsBusy);
        PublishMediaSource();
    }

    private void UpdateWebActions(bool enabled)
    {
        bool useCookies = WebCookiesCheckBox.IsChecked == true;
        WebCookieBrowserBox.Visibility = useCookies ? Visibility.Visible : Visibility.Collapsed;
        WebCookieBrowserBox.IsEnabled = enabled && useCookies;
        WebCookieFileSettings.Visibility = WebCookieSource == "file" ? Visibility.Visible : Visibility.Collapsed;
        WebCookieFileBox.IsEnabled = enabled;
        bool useEmbeddedAudio = WebVideoFormatBox.SelectedItem is WebVideoLink { VideoOnly: false };
        int audioIndex = !useEmbeddedAudio && WebAudioFormatBox.Items.Count > 0 ? _preferredWebAudioIndex : -1;
        if (WebAudioFormatBox.SelectedIndex != audioIndex)
        {
            _updatingWebFormats = true;
            try { WebAudioFormatBox.SelectedIndex = audioIndex; }
            finally { _updatingWebFormats = false; }
        }
        WebVideoFormatBox.IsEnabled = enabled && WebVideoFormatBox.Items.Count > 0;
        WebAudioFormatBox.IsEnabled = enabled && audioIndex >= 0;
        WebAudioFormatBox.PlaceholderText = useEmbeddedAudio ? "没有可单独选择的音频" : "没有音频格式";
    }

}
