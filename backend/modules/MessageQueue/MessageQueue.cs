using System.Threading.Channels;

namespace PumpedStorageMonitoring.MessageQueue;

public interface IMessageQueue<T>
{
    ChannelWriter<T> Writer { get; }
    ChannelReader<T> Reader { get; }

    Task EnqueueAsync(T message, CancellationToken cancellationToken = default);
    Task<T> DequeueAsync(CancellationToken cancellationToken = default);
    bool TryRead(out T? message);
}

public class InMemoryMessageQueue<T> : IMessageQueue<T>
{
    private readonly Channel<T> _channel;

    public InMemoryMessageQueue(int capacity = 100)
    {
        var options = new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleWriter = false,
            SingleReader = false
        };
        _channel = Channel.CreateBounded<T>(options);
    }

    public ChannelWriter<T> Writer => _channel.Writer;
    public ChannelReader<T> Reader => _channel.Reader;

    public async Task EnqueueAsync(T message, CancellationToken cancellationToken = default)
    {
        await _channel.Writer.WriteAsync(message, cancellationToken);
    }

    public async Task<T> DequeueAsync(CancellationToken cancellationToken = default)
    {
        return await _channel.Reader.ReadAsync(cancellationToken);
    }

    public bool TryRead(out T? message)
    {
        return _channel.Reader.TryRead(out message);
    }
}

public interface IRequestResponseQueue<TRequest, TResponse>
{
    Task<TResponse> SendRequestAsync(TRequest request, TimeSpan? timeout = null, CancellationToken cancellationToken = default);
    Task StartProcessingAsync(Func<TRequest, CancellationToken, Task<TResponse>> processor, CancellationToken cancellationToken = default);
}

public class RequestResponseQueue<TRequest, TResponse> : IRequestResponseQueue<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    private readonly Channel<RequestWrapper<TRequest, TResponse>> _requestChannel;
    private readonly Dictionary<Guid, TaskCompletionSource<TResponse>> _pendingRequests;
    private readonly object _lock = new();
    private bool _isProcessing;

    public RequestResponseQueue(int capacity = 100)
    {
        var options = new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait
        };
        _requestChannel = Channel.CreateBounded<RequestWrapper<TRequest, TResponse>>(options);
        _pendingRequests = new Dictionary<Guid, TaskCompletionSource<TResponse>>();
    }

    public async Task<TResponse> SendRequestAsync(TRequest request, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        var requestId = Guid.NewGuid();
        var tcs = new TaskCompletionSource<TResponse>(TaskCreationOptions.RunContinuationsAsynchronously);

        lock (_lock)
        {
            _pendingRequests[requestId] = tcs;
        }

        var wrapper = new RequestWrapper<TRequest, TResponse>
        {
            RequestId = requestId,
            Request = request,
            Timeout = timeout ?? TimeSpan.FromSeconds(30)
        };

        await _requestChannel.Writer.WriteAsync(wrapper, cancellationToken);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(wrapper.Timeout);

        var completedTask = await Task.WhenAny(tcs.Task, Task.Delay(Timeout.Infinite, cts.Token));

        lock (_lock)
        {
            _pendingRequests.Remove(requestId);
        }

        if (completedTask == tcs.Task)
        {
            return await tcs.Task;
        }

        tcs.TrySetCanceled();
        throw new TimeoutException($"Request {requestId} timed out after {wrapper.Timeout.TotalSeconds}s");
    }

    public async Task StartProcessingAsync(Func<TRequest, CancellationToken, Task<TResponse>> processor, CancellationToken cancellationToken = default)
    {
        if (_isProcessing) return;
        _isProcessing = true;

        try
        {
            while (await _requestChannel.Reader.WaitToReadAsync(cancellationToken))
            {
                if (_requestChannel.Reader.TryRead(out var wrapper))
                {
                    try
                    {
                        var response = await processor(wrapper.Request, cancellationToken);
                        CompleteRequest(wrapper.RequestId, response);
                    }
                    catch (Exception ex)
                    {
                        FailRequest(wrapper.RequestId, ex);
                    }
                }
            }
        }
        finally
        {
            _isProcessing = false;
        }
    }

    private void CompleteRequest(Guid requestId, TResponse response)
    {
        lock (_lock)
        {
            if (_pendingRequests.TryGetValue(requestId, out var tcs))
            {
                tcs.TrySetResult(response);
                _pendingRequests.Remove(requestId);
            }
        }
    }

    private void FailRequest(Guid requestId, Exception ex)
    {
        lock (_lock)
        {
            if (_pendingRequests.TryGetValue(requestId, out var tcs))
            {
                tcs.TrySetException(ex);
                _pendingRequests.Remove(requestId);
            }
        }
    }
}

public interface IRequest<TResponse> { }

public class RequestWrapper<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    public Guid RequestId { get; set; }
    public TRequest Request { get; set; } = default!;
    public TimeSpan Timeout { get; set; }
}
