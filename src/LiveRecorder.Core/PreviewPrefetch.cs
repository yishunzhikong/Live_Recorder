using System.IO.Pipelines;

namespace LiveRecorder.Core;

/// <summary>在播放器读取流的同时，最多向前缓冲有限的媒体数据。</summary>
internal sealed class PreviewPrefetch : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop;
    private readonly Task _fill;

    /// <summary>从源流异步填充缓冲，并在超过上限时等待播放器读取。</summary>
    /// <param name="source">由预览会话持有的媒体数据流。</param>
    /// <param name="token">预览结束时取消预读。</param>
    public PreviewPrefetch(Stream source, CancellationToken token)
    {
        const int capacity = 16 * 1024 * 1024;
        var pipe = new Pipe(new PipeOptions(pauseWriterThreshold: capacity, resumeWriterThreshold: capacity / 2,
            useSynchronizationContext: false));
        Content = pipe.Reader.AsStream();
        _stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        _fill = FillAsync(source, pipe.Writer, _stop.Token);
    }

    /// <summary>获取播放器读取的顺序缓冲流。</summary>
    public Stream Content { get; }

    private static async Task FillAsync(Stream source, PipeWriter writer, CancellationToken token)
    {
        try { await source.CopyToAsync(writer.AsStream(leaveOpen: true), token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (IOException) { /* The producer reports the underlying input failure. */ }
        finally { await writer.CompleteAsync().ConfigureAwait(false); }
    }

    /// <summary>取消预读并释放媒体缓冲区。</summary>
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        try { await _fill.ConfigureAwait(false); }
        finally
        {
            await Content.DisposeAsync().ConfigureAwait(false);
            _stop.Dispose();
        }
    }
}
