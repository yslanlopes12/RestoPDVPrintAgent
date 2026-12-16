using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace Restopdv.PrintAgent.Infrastructure.Printing;

internal sealed class Pos80Capture : IDisposable
{
    internal const int Port = 19100;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();

    internal Pos80Capture(int port = Port)
    {
        _listener = new(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
        _listener.Start(4);
    }

    internal int BoundPort => ((IPEndPoint)_listener.LocalEndpoint).Port;

    internal async Task ReceiveAsync(Func<int, Bitmap?, Task> captured, Action failed)
    {
        var stopping = _stop.Token;
        try
        {
            while (!stopping.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(stopping).ConfigureAwait(false);
                await ReceiveDocumentAsync(client, captured, failed, stopping).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
        catch (SocketException) when (stopping.IsCancellationRequested) { }
        catch (ObjectDisposedException) when (stopping.IsCancellationRequested) { }
    }

    private static async Task ReceiveDocumentAsync(TcpClient client, Func<int, Bitmap?, Task> captured, Action failed, CancellationToken stopping)
    {
        using (client)
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(stopping))
        {
            deadline.CancelAfter(TimeSpan.FromSeconds(30));
            var buffer = new byte[81920];
            using var document = new MemoryStream();
            try
            {
                var stream = client.GetStream();
                int read;
                while ((read = await stream.ReadAsync(buffer, deadline.Token).ConfigureAwait(false)) > 0)
                {
                    if (document.Length + read > 16 * 1024 * 1024) throw new InvalidDataException();
                    document.Write(buffer, 0, read);
                }
                if (document.Length == 0 || stopping.IsCancellationRequested) return;
                var bytes = document.ToArray();
                Bitmap? image;
                try { image = Render(bytes); }
                catch (InvalidDataException) { image = null; }
                await captured(bytes.Length, image).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException)
            {
                if (!stopping.IsCancellationRequested) failed();
            }
        }
    }

    internal static Bitmap? Render(byte[] bytes)
    {
        var bands = new List<(int Offset, int Stride, int Rows, int Y)>();
        var width = 0;
        var height = 0;
        for (var i = 0; i + 2 < bytes.Length;)
        {
            if (bands.Count > 0 && bytes[i] == 0x1b && bytes[i + 1] == 0x4a)
            {
                height += bytes[i + 2];
                i += 3;
                continue;
            }
            if (i + 8 > bytes.Length || bytes[i] != 0x1d || bytes[i + 1] != 0x76 ||
                bytes[i + 2] != 0x30 || bytes[i + 3] is not (0 or 48))
            {
                i++;
                continue;
            }
            var stride = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(i + 4, 2));
            var rows = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(i + 6, 2));
            if (stride is 0 or > 128 || rows == 0) throw new InvalidDataException();
            var end = i + 8 + stride * rows;
            if (end > bytes.Length) throw new InvalidDataException();
            bands.Add((i + 8, stride, rows, height));
            width = Math.Max(width, stride * 8);
            height += rows;
            i = end;
        }
        if (bands.Count == 0) return null;
        if (height > 20_000 || (long)width * height > 8_000_000) throw new InvalidDataException();

        var rowSize = (width * 3 + 3) & ~3;
        var rgb = new byte[rowSize * height];
        Array.Fill(rgb, (byte)255);
        foreach (var (offset, stride, rows, y) in bands)
        {
            for (var row = 0; row < rows; row++)
            for (var x = 0; x < stride * 8; x++)
            {
                if ((bytes[offset + row * stride + (x >> 3)] & (0x80 >> (x & 7))) != 0)
                    Array.Clear(rgb, (y + row) * rowSize + x * 3, 3);
            }
        }
        var image = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        var data = image.LockBits(new Rectangle(0, 0, width, height), System.Drawing.Imaging.ImageLockMode.WriteOnly, image.PixelFormat);
        try
        {
            for (var row = 0; row < height; row++)
                System.Runtime.InteropServices.Marshal.Copy(rgb, row * rowSize, IntPtr.Add(data.Scan0, row * data.Stride), rowSize);
        }
        finally { image.UnlockBits(data); }
        return image;
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        _stop.Dispose();
    }
}
