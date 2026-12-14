using System.Net.WebSockets;
using System.Text;

namespace SynthNode.Proto.Host;

/// <summary>Receives complete text messages from a WebSocket with a hard size limit.</summary>
public static class WebSocketReceiver
{
    public static async Task RunAsync(WebSocket ws, int maxBytes, Action<string> onText, Action<int, string> onClosed, CancellationToken ct)
    {
        var buffer = new byte[8192];
        using var message = new MemoryStream();
        var closeCode = 1006;
        var closeReason = "connection lost";
        try
        {
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var r = await ws.ReceiveAsync(buffer, ct).ConfigureAwait(false);
                if (r.MessageType == WebSocketMessageType.Close)
                {
                    closeCode = (int?)r.CloseStatus ?? 1005;
                    closeReason = r.CloseStatusDescription ?? "";
                    break;
                }
                message.Write(buffer, 0, r.Count);
                if (message.Length > maxBytes)
                {
                    // Hand an oversized marker to the session so it records the violation and closes.
                    onText(new string('x', maxBytes + 1));
                    closeCode = 1009;
                    closeReason = "message too large";
                    break;
                }
                if (!r.EndOfMessage) continue;
                onText(r.MessageType == WebSocketMessageType.Text
                    ? Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length)
                    : "<binary frame>");
                message.SetLength(0);
            }
        }
        catch (WebSocketException) { }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        finally
        {
            onClosed(closeCode, closeReason);
        }
    }
}
