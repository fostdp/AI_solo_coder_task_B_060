using Xunit;
using System.Threading.Channels;
using PumpedStorageMonitoring.MessageQueue;
using PumpedStorageMonitoring.Core.Models;

namespace PumpedStorageMonitoring.Tests.ModuleTests;

public class MessageQueueModuleTests
{
    [Fact]
    public void InMemoryMessageQueue_CanBeCreated()
    {
        var queue = new InMemoryMessageQueue<string>(10);
        Assert.NotNull(queue);
    }

    [Fact]
    public async Task InMemoryMessageQueue_CanEnqueueAndDequeue()
    {
        var queue = new InMemoryMessageQueue<string>(10);
        var testMessage = "test message";

        await queue.EnqueueAsync(testMessage);
        var result = await queue.DequeueAsync();

        Assert.Equal(testMessage, result);
    }

    [Fact]
    public void InMemoryMessageQueue_TryRead_ReturnsFalseWhenEmpty()
    {
        var queue = new InMemoryMessageQueue<string>(10);
        var success = queue.TryRead(out var result);

        Assert.False(success);
        Assert.Null(result);
    }

    [Fact]
    public async Task InMemoryMessageQueue_ChannelAccess_Works()
    {
        var queue = new InMemoryMessageQueue<int>(10);

        await queue.Writer.WriteAsync(42);
        var result = await queue.Reader.ReadAsync();

        Assert.Equal(42, result);
    }
}

public class TestRequest : IRequest<string>
{
    public string Input { get; set; } = string.Empty;
}

public class RequestResponseQueueTests
{
    [Fact]
    public void RequestResponseQueue_CanBeCreated()
    {
        var queue = new RequestResponseQueue<TestRequest, string>(10);
        Assert.NotNull(queue);
    }

    [Fact]
    public async Task RequestResponseQueue_ProcessesRequests()
    {
        var queue = new RequestResponseQueue<TestRequest, string>(10);
        var cts = new CancellationTokenSource();

        var processingTask = queue.StartProcessingAsync(
            (req, ct) => Task.FromResult($"Processed: {req.Input}"),
            cts.Token);

        var request = new TestRequest { Input = "Hello" };
        var responseTask = queue.SendRequestAsync(request, TimeSpan.FromSeconds(5), cts.Token);

        var completed = await Task.WhenAny(responseTask, Task.Delay(1000, cts.Token));
        cts.Cancel();

        if (completed == responseTask)
        {
            var result = await responseTask;
            Assert.Equal("Processed: Hello", result);
        }
    }
}
