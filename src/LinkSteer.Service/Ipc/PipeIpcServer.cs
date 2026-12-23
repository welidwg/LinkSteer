using System.Buffers.Binary;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using LinkSteer.Core.Ipc;

namespace LinkSteer.Service.Ipc;

/// <summary>
/// Named-pipe JSON IPC server. Every frame is length-prefixed (max 64 KB) and validated via <see cref="IpcValidator"/>.
/// </summary>
public sealed class PipeIpcServer
{
    public const string PipeName = "LinkSteer.Service.Ipc";
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly Func<IpcRequest, IpcResponse> _handler;

    public PipeIpcServer(Func<IpcRequest, IpcResponse> handler)
    {
        _handler = handler;
    }

    public async Task RunAsync(CancellationToken ct)
    {
        PipeSecurity security = CreatePipeSecurity();
        while (!ct.IsCancellationRequested)
        {
            using NamedPipeServerStream server = NamedPipeServerStreamAcl.Create(
                PipeName,
                PipeDirection.InOut,
                maxNumberOfServerInstances: 4,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous,
                inBufferSize: 4096,
                outBufferSize: 4096,
                security);

            try
            {
                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                await HandleClientAsync(server, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (IOException)
            {
                // Client disconnected mid-frame.
            }
        }
    }

    private async Task HandleClientAsync(NamedPipeServerStream stream, CancellationToken ct)
    {
        byte[] lenBuf = new byte[4];
        if (!await ReadExactAsync(stream, lenBuf, ct).ConfigureAwait(false))
        {
            return;
        }

        int len = BinaryPrimitives.ReadInt32LittleEndian(lenBuf);
        if (len <= 0 || len > IpcValidator.MaxMessageBytes)
        {
            await WriteResponseAsync(stream, new IpcResponse(false, "Frame size out of bounds."), ct).ConfigureAwait(false);
            return;
        }

        byte[] payload = new byte[len];
        if (!await ReadExactAsync(stream, payload, ct).ConfigureAwait(false))
        {
            return;
        }

        IpcRequest? req;
        try
        {
            req = JsonSerializer.Deserialize<IpcRequest>(payload, JsonOpts);
        }
        catch (JsonException)
        {
            await WriteResponseAsync(stream, new IpcResponse(false, "Malformed JSON."), ct).ConfigureAwait(false);
            return;
        }

        if (!IpcValidator.TryValidate(req, out string error))
        {
            await WriteResponseAsync(stream, new IpcResponse(false, error), ct).ConfigureAwait(false);
            return;
        }

        IpcResponse resp = _handler(req!);
        await WriteResponseAsync(stream, resp, ct).ConfigureAwait(false);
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

    private static async Task WriteResponseAsync(Stream stream, IpcResponse response, CancellationToken ct)
    {
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(response, JsonOpts);
        byte[] lenBuf = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(lenBuf, body.Length);
        await stream.WriteAsync(lenBuf, ct).ConfigureAwait(false);
        await stream.WriteAsync(body, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static PipeSecurity CreatePipeSecurity()
    {
        var ps = new PipeSecurity();
        ps.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));
        ps.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));
        using (WindowsIdentity current = WindowsIdentity.GetCurrent())
        {
            if (current.User is not null)
            {
                ps.AddAccessRule(new PipeAccessRule(
                    current.User,
                    PipeAccessRights.FullControl,
                    AccessControlType.Allow));
            }
        }
        ps.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            PipeAccessRights.ReadWrite,
            AccessControlType.Allow));
        return ps;
    }
}
