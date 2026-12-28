#if UNITY_WEBGL && !UNITY_EDITOR
using System;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Browser WebSocket adapter for OracleServerClient. JS owns sockets and complete
/// text messages; C# polls on Unity's main thread. No socket access, worker thread,
/// timers or callbacks from JavaScript into managed code are required.
/// </summary>
internal sealed class OracleWebGlSocket : IDisposable
{
    private int handle;
    private byte[] pendingMessage;
    private int pendingOffset;
    private bool disposed;

    // Browser readyState: 0 Connecting, 1 Open, 2 Closing, 3 Closed.
    public WebSocketState State
    {
        get
        {
            if (handle == 0)
                return disposed ? WebSocketState.Closed : WebSocketState.None;
            switch (OracleWsState(handle))
            {
                case 0: return WebSocketState.Connecting;
                case 1: return WebSocketState.Open;
                case 2: return WebSocketState.CloseSent;
                default: return WebSocketState.Closed;
            }
        }
    }

    public async Task ConnectAsync(Uri uri, CancellationToken token, TimeSpan timeout)
    {
        if (disposed) throw new ObjectDisposedException(nameof(OracleWebGlSocket));
        if (handle != 0) throw new InvalidOperationException("Socket has already been opened.");
        token.ThrowIfCancellationRequested();
        handle = OracleWsOpen(uri.AbsoluteUri);
        if (handle <= 0) throw new WebSocketException("Unable to create browser WebSocket.");

        var clock = Stopwatch.StartNew();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (State == WebSocketState.Open) return;
            if (State != WebSocketState.Connecting)
                throw new WebSocketException(WebSocketError.Faulted, ReadError());
            if (clock.Elapsed >= timeout)
                throw new TimeoutException("Browser WebSocket connection timed out.");

            // Continuations return to UnitySynchronizationContext on the next frame.
            await Task.Yield();
        }
    }

    public Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType,
                          bool endOfMessage, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (State != WebSocketState.Open)
            throw new WebSocketException(WebSocketError.InvalidState, ReadError());
        if (messageType != WebSocketMessageType.Text || !endOfMessage || buffer.Array == null)
            throw new NotSupportedException("Oracle WebGL transport expects a complete UTF-8 JSON text message.");

        if (OracleWsSend(handle, buffer.Array, buffer.Offset, buffer.Count) != 1)
            throw new WebSocketException(WebSocketError.Faulted, ReadError());

        return Task.CompletedTask;
    }

    public async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer,
                                                            CancellationToken token)
    {
        if (buffer.Array == null || buffer.Count < 4)
            throw new ArgumentException("Receive buffer must contain at least four bytes.", nameof(buffer));

        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (disposed) throw new ObjectDisposedException(nameof(OracleWebGlSocket));

            if (pendingMessage == null)
            {
                int length = OracleWsNextLength(handle);
                if (length >= 0)
                {
                    pendingMessage = new byte[length];
                    pendingOffset = 0;
                    // A zero-length text frame still has to be dequeued.
                    int copied = OracleWsRead(handle, pendingMessage, length);
                    if (copied != length)
                        throw new WebSocketException("Browser WebSocket message could not be read.");
                }
            }

            if (pendingMessage != null)
            {
                int count = Utf8ChunkLength(pendingMessage, pendingOffset, buffer.Count);
                Buffer.BlockCopy(pendingMessage, pendingOffset, buffer.Array, buffer.Offset, count);
                pendingOffset += count;
                bool complete = pendingOffset == pendingMessage.Length;
                if (complete)
                {
                    pendingMessage = null;
                    pendingOffset = 0;
                }
                return new WebSocketReceiveResult(count, WebSocketMessageType.Text, complete);
            }

            if (State == WebSocketState.Closed || State == WebSocketState.CloseSent)
            {
                int code = OracleWsCloseCode(handle);
                if (code == 0) code = 1006;
                return new WebSocketReceiveResult(0, WebSocketMessageType.Close, true,
                    (WebSocketCloseStatus)code, ReadError());
            }

            await Task.Yield();
        }
    }

    // OracleServerClient decodes each received segment independently. Never split a
    // UTF-8 code point at the segment boundary (e.g. Korean card/player text).
    internal static int Utf8ChunkLength(byte[] message, int offset, int capacity)
    {
        int count = Math.Min(capacity, message.Length - offset);
        if (offset + count < message.Length)
        {
            while (count > 0 && (message[offset + count] & 0xC0) == 0x80)
                count--;
        }
        return count;
    }

    private string ReadError()
    {
        if (handle == 0) return "Browser WebSocket is not available.";
        int length = OracleWsErrorLength(handle);
        if (length <= 0) return "Check the browser Console/Network WebSocket information.";
        var bytes = new byte[length];
        int copied = OracleWsReadError(handle, bytes, length);
        return copied > 0 ? Encoding.UTF8.GetString(bytes, 0, copied) :
            "Check the browser Console/Network WebSocket information.";
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (handle != 0)
        {
            OracleWsRelease(handle);
            handle = 0;
        }
        pendingMessage = null;
    }

    [DllImport("__Internal")] private static extern int OracleWsOpen(string url);
    [DllImport("__Internal")] private static extern int OracleWsState(int id);
    [DllImport("__Internal")] private static extern int OracleWsSend(int id, byte[] bytes, int offset, int length);
    [DllImport("__Internal")] private static extern int OracleWsNextLength(int id);
    [DllImport("__Internal")] private static extern int OracleWsRead(int id, [Out] byte[] buffer, int capacity);
    [DllImport("__Internal")] private static extern int OracleWsCloseCode(int id);
    [DllImport("__Internal")] private static extern int OracleWsErrorLength(int id);
    [DllImport("__Internal")] private static extern int OracleWsReadError(int id, [Out] byte[] buffer, int capacity);
    [DllImport("__Internal")] private static extern void OracleWsRelease(int id);
}
#endif
