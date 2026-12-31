using System;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Pickle;

/// <summary>
/// Takes text from Kimchi, the text toolbar from the same family, over a pipe that only this Windows account on this PC can use.
/// What arrives becomes the quoted part of a note. It's never opened or run.
/// </summary>
public sealed class Inbox : IDisposable
{
    private const int Most = 100_000;
    private readonly CancellationTokenSource _stop = new();
    private readonly EventWaitHandle _listens;

    public Inbox(string names, bool test, Func<string, Task<bool>> add)
    {
        _listens = new EventWaitHandle(false, EventResetMode.ManualReset, names + ".Listens"); // so Kimchi knows to offer it
        using var me = WindowsIdentity.GetCurrent();
        var name = $"Pickle.Add{(test ? ".Test" : "")}.{me.User!.Value}";
        _ = Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                try
                {
                    using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await pipe.WaitForConnectionAsync(_stop.Token);
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                    limit.CancelAfter(4000);
                    var text = Read(await Line(pipe, limit.Token));
                    await pipe.WriteAsync(Encoding.UTF8.GetBytes(text is not null && await add(text) ? "y\n" : "n\n"), limit.Token);
                    await pipe.FlushAsync(limit.Token);
                    pipe.WaitForPipeDrain();
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { App.Log(ex); try { await Task.Delay(1000, _stop.Token); } catch (OperationCanceledException) { } }
            }
        });
    }

    private static async Task<string?> Line(Stream from, CancellationToken stop)
    {
        using var all = new MemoryStream();
        var part = new byte[8192];
        while (true)
        {
            var n = await from.ReadAsync(part, stop);
            all.Write(part, 0, n);
            if (all.Length > Most * 6) return null;
            if (n == 0 || part[n - 1] == '\n') return Encoding.UTF8.GetString(all.ToArray());
        }
    }

    public static string? Read(string? line)
    {
        if (line is null) return null;
        try
        {
            using var d = JsonDocument.Parse(line);
            return d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String && t.GetString()!.Trim() is { Length: > 0 and <= Most } s ? s : null;
        }
        catch (JsonException) { return null; }
    }

    public void Dispose() { _stop.Cancel(); _listens.Dispose(); }
}