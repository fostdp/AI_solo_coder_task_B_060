using System.Buffers;
using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;

namespace PumpedStorageMonitoring.Services;

public class ModbusTcpService : IDisposable
{
    private Socket? _socket;
    private readonly IConfiguration _configuration;
    private readonly ILogger<ModbusTcpService> _logger;
    private readonly string _host;
    private readonly int _port;
    private readonly byte _unitIdentifier;
    private readonly object _lock = new();
    private readonly SocketAsyncEventArgsPool _saeaPool;
    private int _transactionId;
    private const int MaxFrameSize = 260;
    private const int MbapHeaderSize = 7;

    public ModbusTcpService(IConfiguration configuration, ILogger<ModbusTcpService> logger)
    {
        _configuration = configuration;
        _logger = logger;
        _host = _configuration["Modbus:Host"] ?? "127.0.0.1";
        _port = int.Parse(_configuration["Modbus:Port"] ?? "502");
        _unitIdentifier = byte.Parse(_configuration["Modbus:UnitIdentifier"] ?? "1");
        _saeaPool = new SocketAsyncEventArgsPool(16, MaxFrameSize + 20);
    }

    public async Task ConnectAsync()
    {
        try
        {
            _socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp)
            {
                NoDelay = true,
                ReceiveBufferSize = 8192,
                SendBufferSize = 8192
            };

            var endpoint = new IPEndPoint(IPAddress.Parse(_host), _port);
            var tcs = new TaskCompletionSource<bool>();

            var saea = _saeaPool.Rent();
            saea.RemoteEndPoint = endpoint;
            saea.UserToken = tcs;

            void OnConnected(object? s, SocketAsyncEventArgs e)
            {
                e.Completed -= OnConnected;
                if (e.SocketError == SocketError.Success)
                {
                    tcs.TrySetResult(true);
                }
                else
                {
                    tcs.TrySetException(new SocketException((int)e.SocketError));
                }
                _saeaPool.Return(e);
            }

            saea.Completed += OnConnected;

            if (!_socket.ConnectAsync(saea))
            {
                saea.Completed -= OnConnected;
                _saeaPool.Return(saea);
                tcs.TrySetResult(true);
            }

            await tcs.Task;
            _logger.LogInformation("Modbus TCP connected to {Host}:{Port}", _host, _port);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to connect to Modbus TCP server");
            throw;
        }
    }

    public async Task<short[]> ReadHoldingRegistersAsync(int startingAddress, int count)
    {
        if (_socket == null || !_socket.Connected)
        {
            throw new InvalidOperationException("Modbus client not connected");
        }

        lock (_lock)
        {
            var transactionId = Interlocked.Increment(ref _transactionId) & 0xFFFF;
            var request = BuildReadHoldingRegistersRequest(transactionId, _unitIdentifier, startingAddress, count);

            var sendSaea = _saeaPool.Rent();
            try
            {
                sendSaea.SetBuffer(request, 0, request.Length);
                var sendTcs = new TaskCompletionSource<bool>();

                void OnSent(object? s, SocketAsyncEventArgs e)
                {
                    e.Completed -= OnSent;
                    if (e.SocketError == SocketError.Success)
                    {
                        sendTcs.TrySetResult(true);
                    }
                    else
                    {
                        sendTcs.TrySetException(new SocketException((int)e.SocketError));
                    }
                }

                sendSaea.Completed += OnSent;

                if (!_socket.SendAsync(sendSaea))
                {
                    sendSaea.Completed -= OnSent;
                    sendTcs.TrySetResult(true);
                }

                sendTcs.Task.Wait();

                if (sendSaea.BytesTransferred != request.Length)
                {
                    throw new IOException("Incomplete send");
                }
            }
            finally
            {
                _saeaPool.Return(sendSaea);
            }

            var responseBuffer = new byte[MaxFrameSize];
            var totalReceived = 0;
            var expectedLength = MbapHeaderSize + 2 + count * 2;

            while (totalReceived < expectedLength)
            {
                var recvSaea = _saeaPool.Rent();
                try
                {
                    recvSaea.SetBuffer(responseBuffer, totalReceived, responseBuffer.Length - totalReceived);
                    var recvTcs = new TaskCompletionSource<int>();

                    void OnReceived(object? s, SocketAsyncEventArgs e)
                    {
                        e.Completed -= OnReceived;
                        if (e.SocketError == SocketError.Success && e.BytesTransferred > 0)
                        {
                            recvTcs.TrySetResult(e.BytesTransferred);
                        }
                        else
                        {
                            recvTcs.TrySetException(new SocketException((int)e.SocketError));
                        }
                    }

                    recvSaea.Completed += OnReceived;

                    if (!_socket.ReceiveAsync(recvSaea))
                    {
                        recvSaea.Completed -= OnReceived;
                        if (recvSaea.BytesTransferred > 0)
                        {
                            totalReceived += recvSaea.BytesTransferred;
                        }
                        else
                        {
                            throw new IOException("Connection closed by remote");
                        }
                    }
                    else
                    {
                        var received = recvTcs.Task.Result;
                        totalReceived += received;
                    }
                }
                finally
                {
                    _saeaPool.Return(recvSaea);
                }
            }

            return ParseReadHoldingRegistersResponse(responseBuffer, totalReceived, transactionId, count);
        }
    }

    public async Task<float[]> ReadFloatRegistersAsync(int startingAddress, int count)
    {
        var registers = await ReadHoldingRegistersAsync(startingAddress, count * 2);
        var floats = new float[count];

        for (int i = 0; i < count; i++)
        {
            var regHigh = registers[i * 2];
            var regLow = registers[i * 2 + 1];
            var bytes = new byte[4];
            bytes[0] = (byte)(regHigh >> 8);
            bytes[1] = (byte)(regHigh & 0xFF);
            bytes[2] = (byte)(regLow >> 8);
            bytes[3] = (byte)(regLow & 0xFF);
            floats[i] = BitConverter.ToSingle(bytes, 0);
        }

        return floats;
    }

    private byte[] BuildReadHoldingRegistersRequest(int transactionId, byte unitId, int startAddr, int quantity)
    {
        var request = new byte[12];
        request[0] = (byte)(transactionId >> 8);
        request[1] = (byte)(transactionId & 0xFF);
        request[2] = 0;
        request[3] = 0;
        request[4] = 0;
        request[5] = 6;
        request[6] = unitId;
        request[7] = 3;
        request[8] = (byte)(startAddr >> 8);
        request[9] = (byte)(startAddr & 0xFF);
        request[10] = (byte)(quantity >> 8);
        request[11] = (byte)(quantity & 0xFF);
        return request;
    }

    private short[] ParseReadHoldingRegistersResponse(byte[] buffer, int length, int expectedTransactionId, int expectedCount)
    {
        if (length < MbapHeaderSize + 3)
        {
            throw new InvalidDataException($"Modbus response too short: {length}");
        }

        var respTransactionId = (buffer[0] << 8) | buffer[1];
        if (respTransactionId != expectedTransactionId)
        {
            throw new InvalidDataException($"Transaction ID mismatch: expected {expectedTransactionId}, got {respTransactionId}");
        }

        var protocolId = (buffer[2] << 8) | buffer[3];
        if (protocolId != 0)
        {
            throw new InvalidDataException($"Invalid protocol ID: {protocolId}");
        }

        var functionCode = buffer[7];
        if (functionCode == 0x83)
        {
            var exceptionCode = buffer[8];
            throw new InvalidDataException($"Modbus exception: function=0x03, exception code={exceptionCode}");
        }

        if (functionCode != 0x03)
        {
            throw new InvalidDataException($"Unexpected function code: {functionCode}");
        }

        var byteCount = buffer[8];
        if (byteCount != expectedCount * 2)
        {
            throw new InvalidDataException($"Byte count mismatch: expected {expectedCount * 2}, got {byteCount}");
        }

        var result = new short[expectedCount];
        for (int i = 0; i < expectedCount; i++)
        {
            result[i] = (short)((buffer[9 + i * 2] << 8) | buffer[9 + i * 2 + 1]);
        }

        return result;
    }

    public void Dispose()
    {
        _socket?.Dispose();
        _saeaPool.Dispose();
    }

    private sealed class SocketAsyncEventArgsPool : IDisposable
    {
        private readonly ConcurrentStack<SocketAsyncEventArgs> _pool;
        private readonly int _bufferSize;

        public SocketAsyncEventArgsPool(int initialCount, int bufferSize)
        {
            _bufferSize = bufferSize;
            _pool = new ConcurrentStack<SocketAsyncEventArgs>();

            for (int i = 0; i < initialCount; i++)
            {
                var saea = CreateSaea();
                _pool.Push(saea);
            }
        }

        public SocketAsyncEventArgs Rent()
        {
            if (!_pool.TryPop(out var saea))
            {
                saea = CreateSaea();
            }
            return saea;
        }

        public void Return(SocketAsyncEventArgs saea)
        {
            saea.SetBuffer(Array.Empty<byte>(), 0, 0);
            _pool.Push(saea);
        }

        private SocketAsyncEventArgs CreateSaea()
        {
            var saea = new SocketAsyncEventArgs();
            var buffer = new byte[_bufferSize];
            saea.SetBuffer(buffer, 0, _bufferSize);
            return saea;
        }

        public void Dispose()
        {
            while (_pool.TryPop(out var saea))
            {
                saea.Dispose();
            }
        }
    }
}
