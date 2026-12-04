using System;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace KMHPatch.Features.Global
{
    internal enum SocketRead { Text, Closed, Refused, TooLarge }

    // Whole text messages: one larger than the buffer, or split by the sender, arrives over several receives.
    internal static class KmhSocketText
    {
        internal static async Task<(SocketRead Kind, string Text)> NextAsync(WebSocket socket, byte[] buffer, MemoryStream frame,
                                                                           int maxBytes, CancellationToken ct)
        {
            frame.SetLength(0);
            while (true)
            {
                WebSocketReceiveResult got = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
                // PolicyViolation is Global refusing (a session limit), not a drop, so the caller lets its backoff escalate.
                if (got.MessageType == WebSocketMessageType.Close)
                    return (socket.CloseStatus == WebSocketCloseStatus.PolicyViolation ? SocketRead.Refused : SocketRead.Closed, null);
                if (frame.Length + got.Count > maxBytes) return (SocketRead.TooLarge, null);
                frame.Write(buffer, 0, got.Count);
                if (got.EndOfMessage) return (SocketRead.Text, Encoding.UTF8.GetString(frame.GetBuffer(), 0, (int)frame.Length));
            }
        }
    }
}
