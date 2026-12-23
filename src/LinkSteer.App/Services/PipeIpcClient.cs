using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using LinkSteer.Core.Ipc;

namespace LinkSteer.App.Services;

/// <summary>Named-pipe JSON client talking to the privileged LinkSteer.Service.</summary>
public static class PipeIpcClient
{
    public const string PipeName = "LinkSteer.Service.Ipc";
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static async Task<IpcResponse> SendAsync(IpcRequest request, CancellationToken ct = default)
    {
        using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(1500, ct).ConfigureAwait(false);

        byte[] body = JsonSerializer.SerializeToUtf8Bytes(request, JsonOpts);
        if (body.Length > IpcValidator.MaxMessageBytes)
        {
            return new IpcResponse(false, "Request exceeds maximum IPC size.");
        }

        byte[] lenBuf = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(lenBuf, body.Length);
        await client.WriteAsync(lenBuf, ct).ConfigureAwait(false);
        await client.WriteAsync(body, ct).ConfigureAwait(false);
        await client.FlushAsync(ct).ConfigureAwait(false);

        if (!await ReadExactAsync(client, lenBuf, ct).ConfigureAwait(false))
        {
            return new IpcResponse(false, "Service closed connection.");
        }

        int respLen = BinaryPrimitives.ReadInt32LittleEndian(lenBuf);
        if (respLen <= 0 || respLen > IpcValidator.MaxMessageBytes * 4)
        {
            return new IpcResponse(false, "Invalid response size.");
        }

        byte[] respBuf = new byte[respLen];
        if (!await ReadExactAsync(client, respBuf, ct).ConfigureAwait(false))
        {
            return new IpcResponse(false, "Truncated response.");
        }

        return JsonSerializer.Deserialize<IpcResponse>(respBuf, JsonOpts)
               ?? new IpcResponse(false, "Empty response.");
    }

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(offset), ct).ConfigureAwait(false);
            if (n == 0)
            {
                return false;
            }
            offset += n;
        }
        return true;
    }
}
