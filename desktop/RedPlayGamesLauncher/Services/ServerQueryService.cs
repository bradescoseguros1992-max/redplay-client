using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using RedPlayGamesLauncher.Models;

namespace RedPlayGamesLauncher.Services;

public sealed class ServerQueryService
{
    private static readonly IPEndPoint Endpoint = new(IPAddress.Parse("149.56.41.51"), 7770);

    public async Task<ServerStatus> QueryAsync(CancellationToken cancellationToken)
    {
        using var client = new UdpClient(AddressFamily.InterNetwork);
        client.Connect(Endpoint);

        var request = BuildInfoQuery(Endpoint.Address, Endpoint.Port);
        var timer = Stopwatch.StartNew();
        await client.SendAsync(request, cancellationToken).ConfigureAwait(false);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        var response = await client.ReceiveAsync(timeout.Token).ConfigureAwait(false);
        timer.Stop();

        if (!TryParseInfo(response.Buffer, out var players, out var maxPlayers))
            return ServerStatus.Offline("Resposta UDP inválida");

        return new ServerStatus(true, players, maxPlayers, (int)timer.ElapsedMilliseconds, "Servidor online");
    }

    private static byte[] BuildInfoQuery(IPAddress address, int port)
    {
        var bytes = address.GetAddressBytes();
        var request = new byte[11];
        Encoding.ASCII.GetBytes("SAMP").CopyTo(request, 0);
        Array.Copy(bytes, 0, request, 4, 4);
        request[8] = (byte)(port & 0xff);
        request[9] = (byte)((port >> 8) & 0xff);
        request[10] = (byte)'i';
        return request;
    }

    private static bool TryParseInfo(byte[] data, out int players, out int maxPlayers)
    {
        players = 0;
        maxPlayers = 0;
        if (data.Length < 16 ||
            !data.AsSpan(0, 4).SequenceEqual("SAMP"u8) ||
            data[10] != (byte)'i')
            return false;

        players = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(12, 2));
        maxPlayers = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(14, 2));
        return players <= maxPlayers && maxPlayers <= 1000;
    }
}
